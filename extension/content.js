/*
 * VaultHawk content script: the small VaultHawk button and menu in login, sign-up, one-time-code, card and address
 * fields; filling; "Save to VaultHawk?" after you sign in or change a password; and the passkey prompt.
 * Logins come from the VaultHawk app one at a time, only for this page's site, only while VaultHawk is unlocked.
 */
(function () {
  'use strict';
  if (window.__vaulthawkContent) return;
  window.__vaulthawkContent = true;
  const C = globalThis.VHCore;

  const native = (payload) => chrome.runtime.sendMessage({ cmd: 'native', payload }).catch((e) => ({ error: 'disconnected', message: String(e) }));
  const pageUrl = () => location.href;

  // ===== UI (in a closed shadow root so the page's CSS can't touch it) =====

  const host = document.createElement('vaulthawk-ui');
  host.style.cssText = 'all: initial; position: absolute; top: 0; left: 0; width: 0; height: 0; z-index: 2147483647;';
  const shadow = host.attachShadow({ mode: 'closed' });
  shadow.innerHTML = `<style>
    :host { all: initial; }
    * { box-sizing: border-box; font-family: "Segoe UI", system-ui, sans-serif; }
    .btn { position: fixed; width: 22px; height: 22px; border: 0; border-radius: 6px; padding: 0; cursor: pointer; background: transparent;
           display: none; align-items: center; justify-content: center; z-index: 2147483647; }
    .btn img { width: 18px; height: 18px; }
    .btn:hover { background: rgba(11,124,134,.12); }
    .menu { position: fixed; display: none; min-width: 260px; max-width: 360px; background: #fff; color: #0F2529; border: 1px solid #D8E6E8;
            border-radius: 12px; box-shadow: 0 12px 32px rgba(0,0,0,.18); padding: 6px; z-index: 2147483647; font-size: 13.5px; }
    .head { display: flex; align-items: center; gap: 8px; padding: 6px 8px 8px; color: #56707A; font-size: 12px; font-weight: 600; letter-spacing: .3px; }
    .head img { width: 16px; height: 16px; }
    .row { display: flex; align-items: center; gap: 10px; width: 100%; padding: 8px; border: 0; background: transparent; border-radius: 8px; cursor: pointer; text-align: left; color: inherit; font-size: 13.5px; }
    .row:hover, .row:focus { background: #EAF3F4; outline: none; }
    .tile { width: 28px; height: 28px; border-radius: 8px; color: #fff; display: flex; align-items: center; justify-content: center; font-weight: 700; font-size: 12px; flex: none; }
    .t { font-weight: 600; } .s { color: #56707A; font-size: 12px; }
    .muted { color: #56707A; padding: 8px; font-size: 12.5px; line-height: 1.45; }
    .banner, .modal { position: fixed; top: 16px; right: 16px; width: 360px; background: #fff; color: #0F2529; border-radius: 14px; border: 1px solid #D8E6E8;
            box-shadow: 0 16px 40px rgba(0,0,0,.22); padding: 16px 18px; z-index: 2147483647; font-size: 13.5px; line-height: 1.45; }
    .modal { top: 50%; left: 50%; right: auto; transform: translate(-50%, -50%); width: 400px; }
    .scrim { position: fixed; inset: 0; background: rgba(0,0,0,.35); z-index: 2147483646; }
    .title { display: flex; align-items: center; gap: 10px; font-weight: 700; font-size: 15px; margin-bottom: 6px; }
    .title img { width: 24px; height: 24px; }
    .actions { display: flex; gap: 8px; justify-content: flex-end; margin-top: 14px; flex-wrap: wrap; }
    .primary, .ghost { border-radius: 9px; padding: 8px 14px; font-size: 13.5px; font-weight: 600; cursor: pointer; border: 1px solid transparent; }
    .primary { background: #0B7C86; color: #fff; } .primary:hover { background: #096a73; }
    .ghost { background: transparent; color: #0F2529; border-color: #D8E6E8; } .ghost:hover { background: #EAF3F4; }
    @media (prefers-color-scheme: dark) {
      .menu, .banner, .modal { background: #152022; color: #E9F3F4; border-color: #2A3B3F; }
      .row:hover, .row:focus, .ghost:hover { background: #1B282B; }
      .head, .s, .muted { color: #9DB6BB; } .ghost { color: #E9F3F4; border-color: #2A3B3F; }
      .primary { background: #3CC4CC; color: #04272B; }
    }
  </style>
  <button class="btn" title="VaultHawk"><img alt=""></button>
  <div class="menu" role="menu"></div>`;
  const icon = chrome.runtime.getURL('icons/icon32.png');
  const btn = shadow.querySelector('.btn');
  const menu = shadow.querySelector('.menu');
  btn.querySelector('img').src = icon;
  let attached = false;
  function attach() { if (!attached && document.documentElement) { document.documentElement.appendChild(host); attached = true; } }

  const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));

  // ===== Fields =====

  function labelOf(el) {
    const parts = [];
    if (el.getAttribute('aria-label')) parts.push(el.getAttribute('aria-label'));
    const by = el.getAttribute('aria-labelledby');
    if (by) by.split(/\s+/).forEach((id) => { const l = document.getElementById(id); if (l) parts.push(l.textContent); });
    if (el.id) { const l = document.querySelector(`label[for="${CSS.escape(el.id)}"]`); if (l) parts.push(l.textContent); }
    const wrap = el.closest('label');
    if (wrap) parts.push(wrap.textContent);
    return parts.join(' ').trim().slice(0, 120);
  }

  function kindOf(el) {
    if (!(el instanceof HTMLInputElement || el instanceof HTMLSelectElement) || el.disabled || el.readOnly) return null;
    return C.classify({
      type: el instanceof HTMLSelectElement ? 'select' : el.type, autocomplete: el.getAttribute('autocomplete'), name: el.name, id: el.id,
      placeholder: el.getAttribute('placeholder'), label: labelOf(el), maxLength: el.maxLength,
    });
  }

  const visible = (el) => !!(el.offsetWidth || el.offsetHeight || el.getClientRects().length) && getComputedStyle(el).visibility !== 'hidden';

  /** The form (or form-like area) around a field. */
  function scopeOf(el) {
    if (el.form) return el.form;
    let p = el.parentElement;
    for (let i = 0; p && i < 6; i++, p = p.parentElement) {
      if (p.querySelectorAll('input').length >= 2) return p;
    }
    return document;
  }

  function fieldsIn(scope) {
    return [...scope.querySelectorAll('input, select')].filter((el) => visible(el)).map((el) => ({ el, kind: kindOf(el) })).filter((f) => f.kind);
  }

  function setValue(el, value) {
    if (value == null) return;
    if (el instanceof HTMLSelectElement) {
      const v = String(value);
      const opt = [...el.options].find((o) => o.value === v || o.textContent.trim() === v || o.value === String(parseInt(v, 10)) || o.value.slice(-2) === v.slice(-2) && v.length === 4);
      if (opt) { el.value = opt.value; el.dispatchEvent(new Event('change', { bubbles: true })); }
      return;
    }
    el.focus();
    const proto = el instanceof HTMLTextAreaElement ? HTMLTextAreaElement.prototype : HTMLInputElement.prototype;
    Object.getOwnPropertyDescriptor(proto, 'value').set.call(el, value);
    el.dispatchEvent(new Event('input', { bubbles: true }));
    el.dispatchEvent(new Event('change', { bubbles: true }));
  }

  // ===== The button and menu =====

  let current = null; // { el, kind, group }

  function place() {
    if (!current || !document.contains(current.el) || !visible(current.el)) { hideAll(); return; }
    const r = current.el.getBoundingClientRect();
    btn.style.display = 'flex';
    btn.style.top = `${r.top + (r.height - 22) / 2}px`;
    btn.style.left = `${r.right - 28}px`;
    if (menu.style.display === 'block') {
      menu.style.top = `${Math.min(r.bottom + 4, innerHeight - menu.offsetHeight - 8)}px`;
      menu.style.left = `${Math.max(8, Math.min(r.left, innerWidth - menu.offsetWidth - 8))}px`;
    }
  }

  function hideMenu() { menu.style.display = 'none'; }
  function hideAll() { hideMenu(); btn.style.display = 'none'; current = null; }

  document.addEventListener('focusin', (e) => {
    const el = e.target;
    const kind = kindOf(el);
    if (!kind) return;
    const scope = scopeOf(el);
    const hasPassword = !!scope.querySelector('input[type="password"]');
    const group = C.group(kind, hasPassword);
    if (!group) return;
    attach();
    current = { el, kind, group };
    place();
    if (group === 'login' || group === 'new-password' || group === 'totp') openMenu(true);
  }, true);

  document.addEventListener('focusout', () => {
    setTimeout(() => { if (!shadow.activeElement && current && document.activeElement !== current.el) hideAll(); }, 200);
  }, true);
  addEventListener('scroll', place, true);
  addEventListener('resize', place);
  btn.addEventListener('mousedown', (e) => e.preventDefault());
  btn.addEventListener('click', () => { if (menu.style.display === 'block') hideMenu(); else openMenu(false); });
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') hideMenu(); }, true);

  function row(tile, title, sub, onClick) {
    const b = document.createElement('button');
    b.className = 'row';
    b.innerHTML = `${tile}<span><div class="t">${esc(title)}</div>${sub ? `<div class="s">${esc(sub)}</div>` : ''}</span>`;
    b.addEventListener('mousedown', (e) => e.preventDefault());
    b.addEventListener('click', () => { hideMenu(); onClick(); });
    return b;
  }
  const tile = (item) => `<span class="tile" style="background:${esc(item.color || '#0B7C86')}">${esc(item.monogram || '?')}</span>`;
  const glyph = (text) => `<span class="tile" style="background:#0B7C86">${text}</span>`;

  function show(contents) {
    menu.innerHTML = `<div class="head"><img src="${icon}" alt="">VAULTHAWK</div>`;
    contents.forEach((c) => menu.appendChild(typeof c === 'string' ? Object.assign(document.createElement('div'), { className: 'muted', textContent: c }) : c));
    menu.style.display = 'block';
    place();
  }

  /** Rows for when VaultHawk isn't ready (not running, not connected, locked). Returns null when it is ready. */
  async function notReady() {
    const s = await native({ type: 'hello' });
    if (s.error === 'no-host') return ['Install the VaultHawk app and open it once to use the extension.'];
    if (s.error === 'not-running' || s.error === 'disconnected' || s.error === 'timeout')
      return [row(glyph('▶'), 'Open VaultHawk', 'The app isn\'t running', async () => { await native({ type: 'launch' }); })];
    if (s.error) return [s.message || s.error];
    if (!s.paired) return [row(glyph('🔗'), 'Connect to VaultHawk', 'Allow this browser in the VaultHawk app', async () => { await native({ type: 'pair' }); })];
    if (s.locked) return [row(glyph('🔒'), 'Unlock VaultHawk', 'Then click here again', async () => { await native({ type: 'unlock' }); })];
    return null;
  }

  async function openMenu(auto) {
    if (!current) return;
    const { group } = current;
    const wait = await notReady();
    if (wait) { if (!auto) show(wait); return; }
    if (group === 'login' || group === 'totp') {
      const r = await native({ type: 'match', url: pageUrl() });
      const items = (r.items || []).filter((i) => group !== 'totp' || i.hasTotp);
      if (items.length === 0) { if (!auto) show([group === 'totp' ? 'No one-time codes saved for this site.' : 'No logins saved for this site yet. Sign in and VaultHawk will offer to save it.']); return; }
      show(items.map((i) => row(tile(i), i.title, group === 'totp' ? 'Fill one-time code' : i.username || i.subtitle, () => group === 'totp' ? fillTotp(i.id) : fillLogin(i.id))));
    } else if (group === 'new-password') {
      show([row(glyph('★'), 'Use a strong password', 'Made by VaultHawk; offered to save after you sign up', () => fillGenerated())]);
    } else if (group === 'card') {
      const r = await native({ type: 'cards' });
      const items = r.items || [];
      show(items.length ? items.map((i) => row(tile(i), i.title, i.subtitle, () => fillCard(i.id))) : ['No payment cards in VaultHawk yet.']);
    } else if (group === 'identity') {
      const r = await native({ type: 'identities' });
      const items = r.items || [];
      show(items.length ? items.map((i) => row(tile(i), i.title, i.subtitle, () => fillIdentity(i.id))) : ['No identities in VaultHawk yet.']);
    }
  }

  // ===== Filling =====

  function loginFieldsNear(el) {
    const scope = el ? scopeOf(el) : (document.querySelector('form input[type="password"]') || {}).form || document;
    const fields = fieldsIn(scope);
    const password = fields.find((f) => f.kind === 'password') || fields.find((f) => f.kind === 'new-password');
    const pwIndex = password ? fields.indexOf(password) : fields.length;
    const user = fields.slice(0, pwIndex).reverse().find((f) => f.kind === 'username' || f.kind === 'email') || fields.find((f) => f.kind === 'username' || f.kind === 'email');
    const totp = fields.find((f) => f.kind === 'totp');
    return { user: user && user.el, password: password && password.el, totp: totp && totp.el };
  }

  async function fillLogin(itemId, confirmed) {
    const r = await native({ type: 'credentials', itemId, url: pageUrl(), confirmed: !!confirmed });
    if (r.error) return r;
    const f = loginFieldsNear(current && current.el);
    if (f.user && r.username) setValue(f.user, r.username);
    if (f.password && r.password) setValue(f.password, r.password);
    if (!f.password && f.totp && r.totp) setValue(f.totp, r.totp);
    if (f.user) rememberUsername(r.username);
    return { ok: true };
  }

  async function fillTotp(itemId) {
    const r = await native({ type: 'totp', itemId });
    if (r.totp && current) setValue(current.el, r.totp);
  }

  async function fillGenerated() {
    const r = await native({ type: 'generate' });
    if (!r.password) return;
    const scope = current ? scopeOf(current.el) : document;
    const targets = fieldsIn(scope).filter((f) => f.kind === 'new-password');
    (targets.length ? targets.map((t) => t.el) : current ? [current.el] : []).forEach((el) => setValue(el, r.password));
  }

  async function fillCard(itemId) {
    const d = await native({ type: 'card', itemId });
    if (d.error) return;
    const scope = current ? scopeOf(current.el) : document;
    fieldsIn(scope).filter((f) => C.CARD.includes(f.kind)).forEach((f) => setValue(f.el, C.valueFor(f.kind, d)));
  }

  async function fillIdentity(itemId) {
    const d = await native({ type: 'identity', itemId });
    if (d.error) return;
    const scope = current ? scopeOf(current.el) : document;
    fieldsIn(scope).filter((f) => C.IDENTITY.includes(f.kind) || f.kind === 'email').forEach((f) => { if (!f.el.value) setValue(f.el, C.valueFor(f.kind, d)); });
  }

  /** Shortcut / right-click: fill the most recently used login for this site. */
  async function fillBest() {
    const wait = await notReady();
    if (wait) { attach(); current = current || { el: document.activeElement, kind: null, group: 'login' }; if (current.el instanceof HTMLElement) show(wait); return; }
    const r = await native({ type: 'match', url: pageUrl() });
    if (r.items && r.items.length) await fillLogin(r.items[0].id);
  }

  chrome.runtime.onMessage.addListener((m, _sender, sendResponse) => {
    if (window.top !== window && m.cmd === 'fill') return; // the popup fills the top page
    (async () => {
      if (m.cmd === 'fillBest') { await fillBest(); return { ok: true }; }
      if (m.cmd === 'fillGenerated') { current = { el: document.activeElement, kind: 'new-password', group: 'new-password' }; await fillGenerated(); return { ok: true }; }
      if (m.cmd === 'fill') return fillLogin(m.data.itemId, m.data.confirmed);
      return null;
    })().then(sendResponse);
    return true;
  });

  // ===== Save after signing in =====

  // Multi-step sign-ins ask for the username on one page and the password on the next.
  function rememberUsername(u) { try { if (u) sessionStorage.setItem('vaulthawk-user', u); } catch (_) {} }
  function rememberedUsername() { try { return sessionStorage.getItem('vaulthawk-user') || ''; } catch (_) { return ''; } }

  let lastOffered = '';

  function captureFrom(el) {
    const scope = scopeOf(el);
    const fields = fieldsIn(scope);
    const pw = fields.filter((f) => (f.kind === 'new-password' || f.kind === 'password') && f.el.value);
    const user = fields.find((f) => (f.kind === 'username' || f.kind === 'email') && f.el.value);
    if (user) rememberUsername(user.el.value);
    if (!pw.length) return null;
    // On a change-password form, the new password is the last one typed.
    const password = (pw.filter((f) => f.kind === 'new-password').pop() || pw[0]).el.value;
    return { url: pageUrl(), username: user ? user.el.value : rememberedUsername(), password };
  }

  async function offer(save) {
    const key = save.url.split('/')[2] + '|' + save.username + '|' + save.password.length;
    if (key === lastOffered) return;
    const r = await native(Object.assign({ type: 'checkSave' }, save));
    if (r.error || (r.status !== 'new' && r.status !== 'changed')) return;
    lastOffered = key;
    banner(save, r.status);
  }

  function onSubmitLike(el) {
    const save = captureFrom(el);
    if (!save) return;
    chrome.runtime.sendMessage({ cmd: 'pendingSave', save }).catch(() => {});
    offer(save);
  }

  document.addEventListener('submit', (e) => onSubmitLike(e.target), true);
  document.addEventListener('click', (e) => {
    const b = e.target instanceof Element && e.target.closest('button, input[type="submit"], [role="button"]');
    if (!b || host.contains(b)) return;
    const text = (b.textContent || b.value || b.getAttribute('aria-label') || '').toLowerCase();
    const looksLikeSubmit = b.type === 'submit' || /(sign|log)\s?(in|on|up)|register|create account|continue|next|save|update|change password|submit/.test(text);
    if (looksLikeSubmit) onSubmitLike(b);
  }, true);
  document.addEventListener('keydown', (e) => {
    if (e.key === 'Enter' && e.target instanceof HTMLInputElement && e.target.type === 'password') onSubmitLike(e.target);
  }, true);

  function banner(save, status) {
    attach();
    shadow.querySelectorAll('.banner').forEach((b) => b.remove());
    const site = save.url.split('/')[2] || '';
    const b = document.createElement('div');
    b.className = 'banner';
    b.innerHTML = `<div class="title"><img src="${icon}" alt="">${status === 'changed' ? 'Update password in VaultHawk?' : 'Save login to VaultHawk?'}</div>
      <div>${esc(site)}${save.username ? ' · ' + esc(save.username) : ''}</div>
      <div class="actions"><button class="ghost" data-a="no">Not now</button><button class="primary" data-a="yes">${status === 'changed' ? 'Update' : 'Save'}</button></div>`;
    b.querySelector('[data-a="no"]').onclick = () => b.remove();
    b.querySelector('[data-a="yes"]').onclick = async () => {
      const r = await native(Object.assign({ type: 'save', title: document.title.split(/[|\-–—]/)[0].trim().slice(0, 60) }, save));
      b.innerHTML = `<div class="title"><img src="${icon}" alt="">${r.error ? esc(r.message || 'Couldn\'t save it.') : r.result === 'updated' ? 'Password updated in VaultHawk.' : 'Saved to VaultHawk.'}</div>`;
      setTimeout(() => b.remove(), 2500);
    };
    shadow.appendChild(b);
    setTimeout(() => b.remove(), 60000);
  }

  // A login submitted on the previous page (which then navigated here).
  if (window.top === window) {
    chrome.runtime.sendMessage({ cmd: 'takePendingSave' }).then((s) => { if (s && C.sameSite(new URL(s.url).hostname, location.hostname)) offer(s); }).catch(() => {});
  }

  // ===== Passkeys (the page script asks; this decides with you) =====

  function respond(id, msg) {
    document.dispatchEvent(new CustomEvent('vaulthawk-webauthn-response', { detail: JSON.stringify(Object.assign({ id }, msg)) }));
  }

  function modal(title, body, buttons) {
    attach();
    return new Promise((resolve) => {
      const scrim = document.createElement('div');
      scrim.className = 'scrim';
      const m = document.createElement('div');
      m.className = 'modal';
      m.innerHTML = `<div class="title"><img src="${icon}" alt="">${esc(title)}</div><div class="body"></div><div class="actions"></div>`;
      const bodyEl = m.querySelector('.body');
      (Array.isArray(body) ? body : [body]).forEach((x) => bodyEl.appendChild(typeof x === 'string' ? Object.assign(document.createElement('div'), { textContent: x }) : x));
      const close = (v) => { scrim.remove(); m.remove(); resolve(v); };
      buttons.forEach(([label, value, primary]) => {
        const b = document.createElement('button');
        b.className = primary ? 'primary' : 'ghost';
        b.textContent = label;
        b.onclick = () => close(value);
        m.querySelector('.actions').appendChild(b);
      });
      m._choose = close;
      scrim.onclick = () => close('fallback');
      shadow.appendChild(scrim);
      shadow.appendChild(m);
      const first = m.querySelector('.primary, .row');
      if (first) first.focus();
    });
  }

  async function ready() {
    let s = await native({ type: 'hello' });
    if (s.error || !s.paired) return false;
    if (s.locked) {
      const choice = await modal('Unlock VaultHawk to use your passkey', 'VaultHawk is locked. Unlock it, then come back here.', [['Use another device', 'fallback'], ['Unlock VaultHawk', 'unlock', true]]);
      if (choice !== 'unlock') return false;
      await native({ type: 'unlock' });
      for (let i = 0; i < 120; i++) {
        await new Promise((r) => setTimeout(r, 1000));
        s = await native({ type: 'hello' });
        if (!s.locked) return true;
      }
      return false;
    }
    return true;
  }

  document.addEventListener('vaulthawk-webauthn-request', async (e) => {
    let msg;
    try { msg = JSON.parse(e.detail); } catch (_) { return; }
    document.dispatchEvent(new CustomEvent('vaulthawk-webauthn-ack', { detail: msg.id }));
    const req = msg.request;
    const origin = location.origin;
    try {
      if (msg.kind === 'create') {
        if (!C.rpIdAllowed(req.rp.id, location.hostname) || !(await ready())) return respond(msg.id, { fallback: true });
        const choice = await modal('Save a passkey in VaultHawk?',
          [`${req.rp.name || req.rp.id} wants to make a passkey for ${req.user.name || 'your account'}.`, 'VaultHawk keeps it in your encrypted vault, on all your devices with VaultHawk.'],
          [['Use another device', 'fallback'], ['Save in VaultHawk', 'save', true]]);
        if (choice !== 'save') return respond(msg.id, { fallback: true });
        const r = await native({ type: 'passkeyCreate', rpId: req.rp.id, rpName: req.rp.name, userId: req.user.id, userName: req.user.name, displayName: req.user.displayName, exclude: req.exclude, origin });
        if (r.error) return respond(msg.id, { error: r.error, message: r.message });
        const clientDataJSON = C.b64url(C.utf8(C.clientData('webauthn.create', req.challenge, origin, req.crossOrigin)));
        return respond(msg.id, { result: Object.assign({ clientDataJSON }, r) });
      }
      if (msg.kind === 'get') {
        if (!C.rpIdAllowed(req.rpId, location.hostname)) return respond(msg.id, { fallback: true });
        const s = await native({ type: 'hello' });
        if (s.error || !s.paired) return respond(msg.id, { fallback: true });
        if (s.locked && !(await ready())) return respond(msg.id, { fallback: true });
        const list = await native({ type: 'passkeyList', rpId: req.rpId, allow: req.allow, origin });
        const passkeys = list.passkeys || [];
        if (!passkeys.length) return respond(msg.id, { fallback: true });
        const rows = passkeys.map((p) => {
          const b = row(glyph('🔑'), p.userName || p.title, p.title, () => {});
          b.onclick = () => b.closest('.modal')._choose(p.credentialId);
          return b;
        });
        const chosen = await modal(`Sign in to ${req.rpId}`, ['Use a passkey from VaultHawk:', ...rows], [['Use another device', 'fallback']]);
        if (!chosen || chosen === 'fallback') return respond(msg.id, { fallback: true });
        const clientDataJSON = C.b64url(C.utf8(C.clientData('webauthn.get', req.challenge, origin, req.crossOrigin)));
        const r = await native({ type: 'passkeyGet', credentialId: chosen, rpId: req.rpId, clientDataJSON, origin });
        if (r.error) return respond(msg.id, { error: r.error, message: r.message });
        return respond(msg.id, { result: Object.assign({ clientDataJSON }, r) });
      }
      respond(msg.id, { fallback: true });
    } catch (err) {
      respond(msg.id, { fallback: true });
    }
  });
})();
