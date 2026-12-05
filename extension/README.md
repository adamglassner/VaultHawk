# VaultHawk browser extension

Fills logins, one-time codes, cards and addresses from the VaultHawk app, offers to save new logins and password changes, suggests strong passwords, and keeps your passkeys in VaultHawk. Chrome, Edge, Brave and Firefox 128+.

It works with the **VaultHawk app for Windows** (0.4.0 or later), which must be installed and opened at least once: the app registers itself as the extension's native-messaging host (`com.bytehawk.vaulthawk`) for your Windows account.

## Install

- **Through the Bytehawk Studio Launcher:** Browser Extensions › VaultHawk › Install, then **Add to browser** (Load unpacked in `chrome://extensions` or `edge://extensions` with Developer mode on).
- **Firefox:** download `VaultHawk-Extension-<version>-firefox.zip` from the release and load it in `about:debugging` › This Firefox › Load Temporary Add-on.

Then click the VaultHawk button in the toolbar, choose **Connect**, and allow it in the VaultHawk app.

## How it's built

| File | What |
|---|---|
| `manifest.json` | Manifest V3. The fixed `key` keeps the extension id `mljbcdhgigllhddmnjalngmmiopmopmh`, which the app trusts. |
| `background.js` | The connection to the app (native messaging) |
| `content.js` | The in-page button and menu, filling, save prompts and the passkey prompt |
| `page.js` | Runs in the page to offer VaultHawk passkeys for `navigator.credentials` |
| `popup.*` | The toolbar popup |
| `lib/core.js` | Field detection, site matching and WebAuthn helpers (tested by `tests/extension.test.js`) |

`node scripts/build-extension.js` builds `dist/extension/chrome` and `dist/extension/firefox` with the app's version.
