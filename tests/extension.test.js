// Tests for the extension's pure helpers. Run: node tests/extension.test.js
'use strict';
const assert = require('assert');
const C = require('../extension/lib/core.js');
let n = 0;
const t = (name, fn) => { fn(); n++; console.log('PASS ', name); };

t('login fields', () => {
  assert.strictEqual(C.classify({ type: 'password', name: 'password' }), 'password');
  assert.strictEqual(C.classify({ type: 'password', name: 'confirmPassword' }), 'new-password');
  assert.strictEqual(C.classify({ type: 'password', autocomplete: 'new-password' }), 'new-password');
  assert.strictEqual(C.classify({ type: 'text', name: 'username' }), 'username');
  assert.strictEqual(C.classify({ type: 'text', id: 'loginEmail' }), 'email');
  assert.strictEqual(C.classify({ type: 'email' }), 'email');
  assert.strictEqual(C.classify({ type: 'text', autocomplete: 'section-x username webauthn' }), 'username');
  assert.strictEqual(C.classify({ type: 'hidden', name: 'username' }), null);
  assert.strictEqual(C.classify({ type: 'search', name: 'q' }), null);
});

t('one-time codes', () => {
  assert.strictEqual(C.classify({ type: 'text', autocomplete: 'one-time-code' }), 'totp');
  assert.strictEqual(C.classify({ type: 'text', name: 'otp', maxLength: 6 }), 'totp');
  assert.strictEqual(C.classify({ type: 'tel', name: 'verification_code', maxLength: 6 }), 'totp');
});

t('cards and addresses', () => {
  assert.strictEqual(C.classify({ type: 'text', name: 'cardNumber' }), 'cc-number');
  assert.strictEqual(C.classify({ type: 'text', name: 'securityCode', maxLength: 4 }), 'cc-csc');
  assert.strictEqual(C.classify({ type: 'text', placeholder: 'MM/YY' }), 'cc-exp');
  assert.strictEqual(C.classify({ type: 'select', name: 'expiryMonth' }), 'cc-exp-month');
  assert.strictEqual(C.classify({ type: 'text', autocomplete: 'billing postal-code' }), 'postal');
  assert.strictEqual(C.classify({ type: 'text', name: 'first_name' }), 'given-name');
  assert.strictEqual(C.group('email', false), 'identity');
  assert.strictEqual(C.group('email', true), 'login');
  assert.strictEqual(C.valueFor('cc-exp', { expMonth: '08', expYear: '2030' }), '08/30');
});

t('sites', () => {
  assert.ok(C.sameSite('login.example.com', 'example.com'));
  assert.ok(C.sameSite('a.example.co.uk', 'b.example.co.uk'));
  assert.ok(!C.sameSite('example.co.uk', 'other.co.uk'));
  assert.ok(!C.sameSite('examp1e.com', 'example.com'));
  assert.ok(!C.sameSite('alice.github.io', 'bob.github.io'));
  assert.ok(C.rpIdAllowed('example.com', 'login.example.com'));
  assert.ok(!C.rpIdAllowed('com', 'example.com'));
  assert.ok(!C.rpIdAllowed('other.com', 'example.com'));
  assert.ok(!C.rpIdAllowed('co.uk', 'example.co.uk'));
});

t('base64url and client data', () => {
  const bytes = new Uint8Array([0, 255, 62, 63, 1, 2, 3]);
  assert.strictEqual(C.b64url(bytes), 'AP8-PwECAw');
  assert.deepStrictEqual([...C.fromB64url('AP8-PwECAw')], [...bytes]);
  assert.strictEqual(C.clientData('webauthn.get', 'abc', 'https://example.com', false), '{"type":"webauthn.get","challenge":"abc","origin":"https://example.com","crossOrigin":false}');
});

console.log(`${n} extension tests passed`);
