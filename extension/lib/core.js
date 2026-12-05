/*
 * VaultHawk extension core: pure helpers shared by the content script and the tests (no DOM, no browser APIs).
 *   - classify(field)     what a form field is for (username, password, new password, one-time code, card, address…)
 *   - b64url / fromB64url base64url for WebAuthn
 *   - clientData(...)     the WebAuthn clientDataJSON a browser would make
 *   - sameSite(a, b)      do two hosts belong to the same site (example.com and login.example.com)
 */
(function (root) {
  'use strict';

  const RX = {
    totp: /\b(otp|totp|one[-_ ]?time|2fa|mfa|verification[-_ ]?code|auth(entication)?[-_ ]?code|passcode|token)\b/i,
    username: /\b(user(name)?|login|log[-_ ]?in|e-?mail|account|userid|user[-_ ]?id|identifier|member)\b/i,
    newPassword: /\b(new|confirm|repeat|retype|verify|again|create|choose|set)[-_ ]?(pass(word)?|pwd)|pass(word)?[-_ ]?(new|confirm|again|repeat|2)\b/i,
    ccNumber: /\b(card[-_ ]?(number|no|num)|cc[-_ ]?(number|num|no)|cardnumber|ccnumber|credit[-_ ]?card)\b/i,
    ccName: /\b(card[-_ ]?holder|name[-_ ]?on[-_ ]?card|cc[-_ ]?name|holder[-_ ]?name)\b/i,
    ccExp: /\b(exp(iry|iration)?[-_ ]?(date)?|valid[-_ ]?thru|mm[-_ /]?yy)\b/i,
    ccMonth: /\b(exp(iry|iration)?[-_ ]?(month|mm)|cc[-_ ]?month|card[-_ ]?month)\b/i,
    ccYear: /\b(exp(iry|iration)?[-_ ]?(year|yy|yyyy)|cc[-_ ]?year|card[-_ ]?year)\b/i,
    ccCsc: /\b(cvv2?|cvc2?|csc|cid|security[-_ ]?code|card[-_ ]?code|verification[-_ ]?(number|value))\b/i,
    givenName: /\b(first[-_ ]?name|given[-_ ]?name|fname|forename)\b/i,
    familyName: /\b(last[-_ ]?name|family[-_ ]?name|surname|lname)\b/i,
    fullName: /\b(full[-_ ]?name|your[-_ ]?name|^name$)\b/i,
    phone: /\b(phone|mobile|tel(ephone)?|cell)\b/i,
    street: /\b(street|address[-_ ]?(line)?[-_ ]?1?|addr1|address)\b/i,
    city: /\b(city|town|locality)\b/i,
    region: /\b(state|province|region|county)\b/i,
    postal: /\b(zip|postal|post[-_ ]?code|postcode)\b/i,
  };

  /** What a field is for. `f` is { type, autocomplete, name, id, placeholder, label, maxLength }. Returns a string or null. */
  function classify(f) {
    const type = (f.type || 'text').toLowerCase();
    if (['hidden', 'submit', 'button', 'checkbox', 'radio', 'file', 'image', 'reset', 'range', 'color', 'date', 'search'].includes(type)) return null;
    const ac = (f.autocomplete || '').toLowerCase().split(/\s+/).filter((t) => !/^section-|^(shipping|billing|home|work|mobile|fax|pager|webauthn)$/.test(t)).pop() || '';
    const known = {
      'username': 'username', 'email': 'email', 'current-password': 'password', 'new-password': 'new-password', 'one-time-code': 'totp',
      'cc-number': 'cc-number', 'cc-name': 'cc-name', 'cc-exp': 'cc-exp', 'cc-exp-month': 'cc-exp-month', 'cc-exp-year': 'cc-exp-year', 'cc-csc': 'cc-csc',
      'name': 'name', 'given-name': 'given-name', 'family-name': 'family-name', 'tel': 'tel', 'tel-national': 'tel',
      'street-address': 'street', 'address-line1': 'street', 'address-level2': 'city', 'address-level1': 'region', 'postal-code': 'postal',
    };
    if (known[ac]) {
      // An email field on a login form is the username.
      return known[ac];
    }
    const text = [f.name, f.id, f.placeholder, f.label].filter(Boolean).join(' ').replace(/([a-z])([A-Z])/g, '$1 $2');
    if (type === 'password') return RX.newPassword.test(text) ? 'new-password' : 'password';
    if (type === 'email') return 'email';
    if (type === 'tel' && !RX.totp.test(text)) return 'tel';
    if (RX.totp.test(text) && (!f.maxLength || f.maxLength <= 10 || f.maxLength === -1)) return 'totp';
    if (RX.ccNumber.test(text)) return 'cc-number';
    if (RX.ccCsc.test(text)) return 'cc-csc';
    if (RX.ccName.test(text)) return 'cc-name';
    if (RX.ccMonth.test(text)) return 'cc-exp-month';
    if (RX.ccYear.test(text)) return 'cc-exp-year';
    if (RX.ccExp.test(text)) return 'cc-exp';
    if (RX.username.test(text)) return /e-?mail/i.test(text) ? 'email' : 'username';
    if (RX.givenName.test(text)) return 'given-name';
    if (RX.familyName.test(text)) return 'family-name';
    if (RX.fullName.test(text)) return 'name';
    if (RX.postal.test(text)) return 'postal';
    if (RX.city.test(text)) return 'city';
    if (RX.region.test(text)) return 'region';
    if (RX.street.test(text)) return 'street';
    if (RX.phone.test(text)) return 'tel';
    return null;
  }

  const LOGIN = ['username', 'email', 'password'];
  const CARD = ['cc-number', 'cc-name', 'cc-exp', 'cc-exp-month', 'cc-exp-year', 'cc-csc'];
  const IDENTITY = ['name', 'given-name', 'family-name', 'tel', 'street', 'city', 'region', 'postal'];

  /** Which menu a field gets: 'login', 'new-password', 'totp', 'card', 'identity' or null. `hasPassword` = the form has a password field. */
  function group(kind, hasPassword) {
    if (!kind) return null;
    if (kind === 'new-password') return 'new-password';
    if (kind === 'totp') return 'totp';
    if (kind === 'password') return 'login';
    if (kind === 'username') return 'login';
    if (kind === 'email') return hasPassword ? 'login' : 'identity';
    if (CARD.includes(kind)) return 'card';
    if (IDENTITY.includes(kind)) return 'identity';
    return null;
  }

  /** The value to put in a field for a card or identity. */
  function valueFor(kind, data) {
    switch (kind) {
      case 'cc-number': return data.number;
      case 'cc-name': return data.name;
      case 'cc-exp': return data.expMonth && data.expYear ? `${data.expMonth}/${String(data.expYear).slice(-2)}` : '';
      case 'cc-exp-month': return data.expMonth;
      case 'cc-exp-year': return data.expYear;
      case 'cc-csc': return data.code;
      case 'name': return data.name;
      case 'given-name': return data.given;
      case 'family-name': return data.family;
      case 'email': return data.email;
      case 'tel': return data.phone;
      case 'street': return data.street || data.address;
      case 'city': return data.city;
      case 'region': return data.region;
      case 'postal': return data.postal;
      default: return undefined;
    }
  }

  // ----- base64url -----

  function b64url(bytes) {
    const u8 = bytes instanceof Uint8Array ? bytes : new Uint8Array(bytes instanceof ArrayBuffer ? bytes : bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength));
    let s = '';
    for (let i = 0; i < u8.length; i++) s += String.fromCharCode(u8[i]);
    return btoa(s).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
  }

  function fromB64url(str) {
    const s = String(str).replace(/-/g, '+').replace(/_/g, '/');
    const bin = atob(s + '==='.slice((s.length + 3) % 4));
    const u8 = new Uint8Array(bin.length);
    for (let i = 0; i < bin.length; i++) u8[i] = bin.charCodeAt(i);
    return u8;
  }

  function utf8(str) { return new TextEncoder().encode(str); }

  /** clientDataJSON exactly as browsers write it (key order matters to some servers). */
  function clientData(type, challengeB64url, origin, crossOrigin) {
    return JSON.stringify({ type, challenge: challengeB64url, origin, crossOrigin: !!crossOrigin });
  }

  // ----- sites -----

  const TWO_PART = new Set(['co.uk', 'org.uk', 'ac.uk', 'gov.uk', 'com.au', 'net.au', 'org.au', 'co.nz', 'co.jp', 'ne.jp', 'co.kr', 'com.br', 'com.mx', 'com.cn', 'com.hk', 'com.tw',
    'co.in', 'co.za', 'com.sg', 'com.tr', 'co.il', 'github.io', 'gitlab.io', 'pages.dev', 'netlify.app', 'vercel.app', 'herokuapp.com', 'azurewebsites.net', 'blogspot.com']);

  function registrable(host) {
    host = String(host || '').toLowerCase().replace(/\.$/, '');
    if (/^\d+\.\d+\.\d+\.\d+$/.test(host) || host.includes(':')) return null;
    const p = host.split('.');
    if (p.length < 2) return null;
    const last2 = p.slice(-2).join('.');
    if (TWO_PART.has(last2)) return p.length >= 3 ? p.slice(-3).join('.') : null;
    return last2;
  }

  function sameSite(a, b) {
    a = String(a || '').toLowerCase(); b = String(b || '').toLowerCase();
    if (!a || !b) return false;
    if (a === b) return true;
    const r = registrable(a);
    return r !== null && r === registrable(b);
  }

  /** Is rpId the page's host or a parent domain of it (not a bare public suffix)? */
  function rpIdAllowed(rpId, host) {
    rpId = String(rpId || '').toLowerCase(); host = String(host || '').toLowerCase();
    if (!rpId) return false;
    if (host !== rpId && !host.endsWith('.' + rpId)) return false;
    return registrable(rpId) !== null || rpId === 'localhost';
  }

  const api = { classify, group, valueFor, b64url, fromB64url, utf8, clientData, registrable, sameSite, rpIdAllowed, LOGIN, CARD, IDENTITY };
  if (typeof module === 'object' && module.exports) module.exports = api;
  else root.VHCore = api;
})(typeof globalThis !== 'undefined' ? globalThis : this);
