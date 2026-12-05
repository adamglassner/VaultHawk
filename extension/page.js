/*
 * VaultHawk passkeys, page side (runs in the page's own JavaScript world, before the site's scripts).
 * Wraps navigator.credentials.create/get: when a site asks for a passkey, the request goes to the VaultHawk content
 * script, which asks you whether to use VaultHawk. If you say no, VaultHawk is locked or has no passkey for the site,
 * the browser's own passkey prompt runs as usual. Autofill-style ("conditional") requests always go to the browser.
 */
(function () {
  'use strict';
  if (!window.navigator || !navigator.credentials || !window.PublicKeyCredential || window.__vaulthawkPasskeys) return;
  window.__vaulthawkPasskeys = true;

  const originalCreate = navigator.credentials.create.bind(navigator.credentials);
  const originalGet = navigator.credentials.get.bind(navigator.credentials);
  const waiting = new Map();
  let seq = 0;

  function b64url(buf) {
    if (buf == null) return null;
    const u8 = buf instanceof ArrayBuffer ? new Uint8Array(buf) : new Uint8Array(buf.buffer, buf.byteOffset, buf.byteLength);
    let s = '';
    for (let i = 0; i < u8.length; i++) s += String.fromCharCode(u8[i]);
    return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  }

  function buf(str) {
    const s = String(str).replace(/-/g, '+').replace(/_/g, '/');
    const bin = atob(s + '==='.slice((s.length + 3) % 4));
    const u8 = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) u8[i] = bin.charCodeAt(i);
    return u8.buffer;
  }

  document.addEventListener('vaulthawk-webauthn-response', (e) => {
    let msg;
    try { msg = JSON.parse(e.detail); } catch (_) { return; }
    const w = waiting.get(msg.id);
    if (w) { waiting.delete(msg.id); w(msg); }
  });

  const acked = new Set();
  document.addEventListener('vaulthawk-webauthn-ack', (e) => acked.add(String(e.detail)));

  function ask(kind, request) {
    return new Promise((resolve) => {
      const id = 'vh' + (++seq) + '-' + Math.random().toString(36).slice(2);
      waiting.set(id, resolve);
      document.dispatchEvent(new CustomEvent('vaulthawk-webauthn-request', { detail: JSON.stringify({ id, kind, request }) }));
      // No VaultHawk content script in this frame (sandboxed frames, some file pages): use the browser's prompt.
      setTimeout(() => {
        if (waiting.has(id) && !acked.has(id)) { waiting.delete(id); resolve({ id, fallback: true }); }
      }, 600);
    });
  }

  function credential(rawIdB64, response, kind) {
    const cred = {
      id: rawIdB64,
      rawId: buf(rawIdB64),
      type: 'public-key',
      authenticatorAttachment: 'platform',
      response,
      getClientExtensionResults() { return kind === 'create' ? { credProps: { rk: true } } : {}; },
      toJSON() {
        const r = {};
        for (const k of Object.keys(response)) if (response[k] instanceof ArrayBuffer) r[k] = b64url(response[k]);
        if (kind === 'create') { r.transports = ['internal', 'hybrid']; r.publicKeyAlgorithm = -7; }
        return { id: rawIdB64, rawId: rawIdB64, type: 'public-key', authenticatorAttachment: 'platform', response: r, clientExtensionResults: this.getClientExtensionResults() };
      },
    };
    try { Object.setPrototypeOf(cred, PublicKeyCredential.prototype); } catch (_) {}
    return cred;
  }

  navigator.credentials.create = async function (options) {
    const pk = options && options.publicKey;
    if (!pk || !(pk.pubKeyCredParams || []).some((p) => p.alg === -7)) return originalCreate(options);
    const request = {
      rp: { id: (pk.rp && pk.rp.id) || location.hostname, name: (pk.rp && pk.rp.name) || location.hostname },
      user: { id: b64url(pk.user.id), name: pk.user.name || '', displayName: pk.user.displayName || '' },
      challenge: b64url(pk.challenge),
      exclude: (pk.excludeCredentials || []).map((c) => b64url(c.id)),
      origin: location.origin,
      crossOrigin: window.top !== window,
    };
    const r = await ask('create', request);
    if (r.fallback) return originalCreate(options);
    if (r.error) throw new DOMException(r.message || 'The passkey couldn\'t be saved.', r.error === 'excluded' ? 'InvalidStateError' : 'NotAllowedError');
    const res = r.result;
    const response = {
      clientDataJSON: buf(res.clientDataJSON),
      attestationObject: buf(res.attestationObject),
      getTransports() { return ['internal', 'hybrid']; },
      getAuthenticatorData() { return buf(res.authenticatorData); },
      getPublicKey() { return buf(res.publicKey); },
      getPublicKeyAlgorithm() { return -7; },
    };
    try { if (window.AuthenticatorAttestationResponse) Object.setPrototypeOf(response, AuthenticatorAttestationResponse.prototype); } catch (_) {}
    return credential(res.credentialId, response, 'create');
  };

  navigator.credentials.get = async function (options) {
    const pk = options && options.publicKey;
    if (!pk || options.mediation === 'conditional') return originalGet(options);
    const request = {
      rpId: pk.rpId || location.hostname,
      challenge: b64url(pk.challenge),
      allow: (pk.allowCredentials || []).map((c) => b64url(c.id)),
      origin: location.origin,
      crossOrigin: window.top !== window,
    };
    const r = await ask('get', request);
    if (r.fallback) return originalGet(options);
    if (r.error) throw new DOMException(r.message || 'Signing in with the passkey didn\'t work.', 'NotAllowedError');
    const res = r.result;
    const response = {
      clientDataJSON: buf(res.clientDataJSON),
      authenticatorData: buf(res.authenticatorData),
      signature: buf(res.signature),
      userHandle: res.userHandle ? buf(res.userHandle) : null,
    };
    try { if (window.AuthenticatorAssertionResponse) Object.setPrototypeOf(response, AuthenticatorAssertionResponse.prototype); } catch (_) {}
    return credential(res.credentialId, response, 'get');
  };
})();
