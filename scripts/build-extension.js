#!/usr/bin/env node
/*
 * Builds the VaultHawk browser extension from extension/ into:
 *   dist/extension/chrome   Chrome, Edge, Brave (Manifest V3 service worker; fixed "key" so the id is always
 *                           mljbcdhgigllhddmnjalngmmiopmopmh, which the VaultHawk app trusts)
 *   dist/extension/firefox  Firefox 128+ (background scripts, add-on id vaulthawk@bytehawk.studio)
 * The version is the app's <Version> from the .csproj, so the extension and app always match.
 * CI zips the folders as VaultHawk-Extension-<version>.zip and VaultHawk-Extension-<version>-firefox.zip.
 * Run: node scripts/build-extension.js
 */
'use strict';
const fs = require('fs');
const path = require('path');

const root = path.resolve(__dirname, '..');
const src = path.join(root, 'extension');
const out = path.join(root, 'dist', 'extension');
const csproj = fs.readFileSync(path.join(root, 'src/VaultHawk.Desktop/VaultHawk.Desktop.csproj'), 'utf8');
const version = (csproj.match(/<Version>([^<]+)<\/Version>/) || [])[1];
if (!/^\d+\.\d+\.\d+$/.test(version || '')) throw new Error('No <Version> in the .csproj');

fs.rmSync(out, { recursive: true, force: true });

function copyTree(from, to) {
  fs.mkdirSync(to, { recursive: true });
  for (const name of fs.readdirSync(from)) {
    const a = path.join(from, name), b = path.join(to, name);
    if (fs.statSync(a).isDirectory()) copyTree(a, b); else fs.copyFileSync(a, b);
  }
}

const manifest = JSON.parse(fs.readFileSync(path.join(src, 'manifest.json'), 'utf8'));
manifest.version = version;

const chrome = path.join(out, 'chrome');
copyTree(src, chrome);
fs.writeFileSync(path.join(chrome, 'manifest.json'), JSON.stringify(manifest, null, 2) + '\n');

const firefox = path.join(out, 'firefox');
copyTree(src, firefox);
const ff = JSON.parse(JSON.stringify(manifest));
delete ff.key;
ff.background = { scripts: ['background.js'] };
ff.browser_specific_settings = { gecko: { id: 'vaulthawk@bytehawk.studio', strict_min_version: '128.0', data_collection_permissions: { required: ['none'] } } };
fs.writeFileSync(path.join(firefox, 'manifest.json'), JSON.stringify(ff, null, 2) + '\n');

console.log(`Built the VaultHawk extension ${version} in dist/extension (chrome, firefox)`);
