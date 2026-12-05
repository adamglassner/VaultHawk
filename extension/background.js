/*
 * VaultHawk extension background: keeps the connection to the VaultHawk app (native messaging host
 * "com.bytehawk.vaulthawk", which is VaultHawk.exe itself) and passes requests to it for the popup and content scripts.
 * Nothing from the vault is stored here: every login is fetched from the app when it's needed.
 */
'use strict';

const HOST = 'com.bytehawk.vaulthawk';
let port = null;
let seq = 0;
const pending = new Map();
// A login the person just submitted on a page that then navigated away: offered again on the next page.
const pendingSaves = new Map(); // tabId -> { url, username, password, at }

function connect() {
  port = chrome.runtime.connectNative(HOST);
  port.onMessage.addListener((m) => {
    const done = pending.get(m.id);
    if (done) { pending.delete(m.id); done(m); }
  });
  port.onDisconnect.addListener(() => {
    const err = chrome.runtime.lastError;
    const message = (err && err.message) || 'Disconnected from VaultHawk.';
    port = null;
    for (const [, done] of pending) done({ error: /not found|not registered|Specified native/i.test(message) ? 'no-host' : 'disconnected', message });
    pending.clear();
  });
}

/** Sends one request to the VaultHawk app and resolves with its answer ({ error } when something's wrong). */
function native(msg) {
  return new Promise((resolve) => {
    if (!port) {
      try { connect(); } catch (e) { resolve({ error: 'no-host', message: String(e) }); return; }
    }
    const id = ++seq;
    pending.set(id, resolve);
    try { port.postMessage(Object.assign({}, msg, { id })); }
    catch (e) { pending.delete(id); resolve({ error: 'disconnected', message: String(e) }); return; }
    const slow = /^(pair|launch|passkey|unlock)/.test(msg.type);
    setTimeout(() => { if (pending.has(id)) { pending.delete(id); resolve({ error: 'timeout', message: 'VaultHawk didn\'t answer.' }); } }, slow ? 180000 : 15000);
  });
}

chrome.runtime.onMessage.addListener((m, sender, sendResponse) => {
  (async () => {
    switch (m.cmd) {
      case 'native':
        return native(m.payload);
      case 'pendingSave': // from a content script: remember a submitted login for this tab
        if (sender.tab) pendingSaves.set(sender.tab.id, Object.assign({ at: Date.now() }, m.save));
        return { ok: true };
      case 'takePendingSave': {
        if (!sender.tab) return null;
        const s = pendingSaves.get(sender.tab.id);
        pendingSaves.delete(sender.tab.id);
        return s && Date.now() - s.at < 60000 ? s : null;
      }
      case 'fillInTab': { // from the popup
        const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
        if (!tab) return { error: 'no-tab' };
        return chrome.tabs.sendMessage(tab.id, { cmd: 'fill', data: m.data }).catch((e) => ({ error: String(e) }));
      }
      default:
        return { error: 'unknown-command' };
    }
  })().then(sendResponse, (e) => sendResponse({ error: String(e) }));
  return true; // answer asynchronously
});

chrome.tabs.onRemoved.addListener((tabId) => pendingSaves.delete(tabId));

// Keyboard shortcut: fill the most recently used login for this site.
chrome.commands.onCommand.addListener(async (command) => {
  if (command !== 'fill-login') return;
  const [tab] = await chrome.tabs.query({ active: true, currentWindow: true });
  if (tab) chrome.tabs.sendMessage(tab.id, { cmd: 'fillBest' }).catch(() => {});
});

// Right-click menu on text boxes.
function menus() {
  chrome.contextMenus.removeAll(() => {
    chrome.contextMenus.create({ id: 'vh-fill', title: 'Fill login from VaultHawk', contexts: ['editable'] });
    chrome.contextMenus.create({ id: 'vh-generate', title: 'Fill a strong password', contexts: ['editable'] });
  });
}
chrome.runtime.onInstalled.addListener(menus);
chrome.runtime.onStartup.addListener(menus);
chrome.contextMenus.onClicked.addListener((info, tab) => {
  if (!tab) return;
  const cmd = info.menuItemId === 'vh-generate' ? 'fillGenerated' : 'fillBest';
  chrome.tabs.sendMessage(tab.id, { cmd }, { frameId: info.frameId }).catch(() => {});
});
