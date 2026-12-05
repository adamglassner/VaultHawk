/*
 * VaultHawk toolbar popup: connection status, the logins for this tab (fill, copy username, password or code),
 * search across every login, and the password generator.
 */
'use strict';

const $ = (id) => document.getElementById(id);
const main = $('main');
const native = (payload) => chrome.runtime.sendMessage({ cmd: 'native', payload });
const esc = (s) => String(s == null ? '' : s).replace(/[&<>"']/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
let tabUrl = '';

function toast(text) {
  document.querySelectorAll('.toast').forEach((t) => t.remove());
  const t = Object.assign(document.createElement('div'), { className: 'toast', textContent: text });
  document.body.appendChild(t);
  setTimeout(() => t.remove(), 2200);
}

async function copy(text, what) {
  try {
    await navigator.clipboard.writeText(text);
    toast(`${what} copied.`);
    // Clear it again after 30 seconds if it's still there (only while the popup is open).
    setTimeout(async () => { try { if ((await navigator.clipboard.readText()) === text) await navigator.clipboard.writeText(''); } catch (_) {} }, 30000);
  } catch (_) { toast('Couldn\'t copy.'); }
}

/** An in-popup yes/no question (the browser's confirm() can close the popup). */
function ask(text, yes) {
  return new Promise((resolve) => {
    const box = document.createElement('div');
    box.className = 'card';
    box.style.cssText = 'position:fixed;left:14px;right:14px;top:60px;box-shadow:0 10px 30px rgba(0,0,0,.25);z-index:5';
    box.innerHTML = `<p>${esc(text)}</p><div style="display:flex;gap:8px"><button class="link" data-a="no" style="flex:1">Cancel</button><button class="primary" data-a="yes" style="flex:1">${esc(yes)}</button></div>`;
    box.querySelector('[data-a="no"]').onclick = () => { box.remove(); resolve(false); };
    box.querySelector('[data-a="yes"]').onclick = () => { box.remove(); resolve(true); };
    document.body.appendChild(box);
  });
}

function card(title, text, button, onClick) {
  main.innerHTML = `<div class="card"><h3>${esc(title)}</h3><p>${esc(text)}</p>${button ? `<button class="primary">${esc(button)}</button>` : ''}</div>`;
  if (button) main.querySelector('.primary').onclick = onClick;
}

async function start() {
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  tabUrl = (tab && tab.url) || '';
  const s = await native({ type: 'hello' });
  $('status').textContent = s.error ? '' : s.locked ? 'Locked' : s.sample ? 'Sample vault' : 'Unlocked';
  if (s.error === 'no-host') return card('Install the VaultHawk app', 'The extension works with the VaultHawk app for Windows. Install it from the Bytehawk Studio Launcher and open it once, then try again.');
  if (s.error === 'not-running' || s.error === 'disconnected' || s.error === 'timeout') return card('VaultHawk isn\'t open', 'Open the VaultHawk app to use your logins here.', 'Open VaultHawk', async () => { main.innerHTML = '<div class="empty">Opening VaultHawk…</div>'; await native({ type: 'launch' }); start(); });
  if (s.error) return card('Something went wrong', s.message || s.error);
  if (!s.paired) return card('Connect to VaultHawk', 'Allow this browser to use your vault. VaultHawk will ask you to confirm.', 'Connect', async () => { main.innerHTML = '<div class="empty">Confirm in the VaultHawk app…</div>'; await native({ type: 'pair' }); start(); });
  if (s.locked) return card('VaultHawk is locked', 'Unlock VaultHawk to fill your logins.', 'Unlock VaultHawk', async () => { await native({ type: 'unlock' }); window.close(); });
  showLogins();
}

async function showLogins(query) {
  main.innerHTML = `<input type="search" id="q" placeholder="Search all logins" value="${esc(query || '')}"><div id="list"></div>`;
  const q = $('q');
  q.focus();
  let timer;
  q.oninput = () => { clearTimeout(timer); timer = setTimeout(() => render(q.value.trim()), 150); };
  render(query || '');
}

async function render(query) {
  const list = $('list');
  if (!list) return;
  const host = (() => { try { return new URL(tabUrl).hostname; } catch (_) { return ''; } })();
  let html = '';
  let items = [];
  if (!query) {
    const r = /^https?:/.test(tabUrl) ? await native({ type: 'match', url: tabUrl }) : { items: [] };
    items = (r.items || []).map((i) => Object.assign(i, { matched: true }));
    html += `<div class="label">${host ? 'For ' + esc(host) : 'This page'}</div>`;
    if (!items.length) html += `<div class="empty">No logins for this site. Search above, or sign in and VaultHawk will offer to save it.</div>`;
  } else {
    const r = await native({ type: 'search', query });
    items = r.items || [];
    html += `<div class="label">Results</div>`;
    if (!items.length) html += `<div class="empty">No logins match.</div>`;
  }
  list.innerHTML = html;
  for (const i of items) {
    const el = document.createElement('div');
    el.className = 'item';
    el.innerHTML = `<span class="tile" style="background:${esc(i.color)}">${esc(i.monogram)}</span>
      <div class="info"><div class="t">${esc(i.title)}</div><div class="s">${esc(i.username || i.subtitle)}</div></div>
      <div class="acts">
        <button class="icon" data-a="fill" title="Fill on this page">Fill</button>
        <button class="icon" data-a="user" title="Copy username">👤</button>
        <button class="icon" data-a="pass" title="Copy password">🔑</button>
        ${i.hasTotp ? '<button class="icon" data-a="code" title="Copy one-time code">⏱</button>' : ''}
      </div>`;
    el.querySelector('[data-a="fill"]').onclick = async () => {
      let r = await chrome.runtime.sendMessage({ cmd: 'fillInTab', data: { itemId: i.id, confirmed: false } });
      // Saved for another site: only fill after asking (protects against look-alike phishing sites).
      if (r && r.error === 'wrong-site') {
        if (!(await ask(`${i.title} was saved for a different website than ${host || 'this page'}. Only fill it if you're sure this page is the real site.`, 'Fill anyway'))) return;
        r = await chrome.runtime.sendMessage({ cmd: 'fillInTab', data: { itemId: i.id, confirmed: true } });
      }
      if (r && r.error) toast(r.message || 'Couldn\'t fill this page.'); else window.close();
    };
    const creds = async () => native({ type: 'credentials', itemId: i.id, url: tabUrl, confirmed: true });
    el.querySelector('[data-a="user"]').onclick = async () => { const c = await creds(); if (c.username) copy(c.username, 'Username'); };
    el.querySelector('[data-a="pass"]').onclick = async () => { const c = await creds(); if (c.password) copy(c.password, 'Password'); };
    const code = el.querySelector('[data-a="code"]');
    if (code) code.onclick = async () => { const c = await native({ type: 'totp', itemId: i.id }); if (c.totp) copy(c.totp, 'Code'); };
    list.appendChild(el);
  }
}

$('generate').onclick = async () => {
  const r = await native({ type: 'generate' });
  if (!r.password) return toast(r.message || 'Open and unlock VaultHawk first.');
  main.innerHTML = `<div class="card"><h3>Strong password</h3><div class="gen">${esc(r.password)}</div><button class="primary" id="copyGen">Copy</button><p style="margin:10px 0 0"><button class="link" id="back">Back to logins</button></p></div>`;
  $('copyGen').onclick = () => copy(r.password, 'Password');
  $('back').onclick = () => start();
};
$('openApp').onclick = async () => { await native({ type: 'launch' }); await native({ type: 'unlock' }); window.close(); };

start();
