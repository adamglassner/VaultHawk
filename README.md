<p align="center"><img src="assets/vaulthawk-256.png" width="128" alt="VaultHawk icon"></p>

# VaultHawk

A free password manager for Windows from **Bytehawk Studio**, part of the Hawk suite. It keeps logins, payment cards, identities, secure notes, SSH keys, Wi-Fi networks, software licenses and bank accounts in one vault locked by your master password, generates strong passwords, shows one-time codes and checks your passwords for problems. It uses Bytehawk's Hawkline look (the same left sidebar as GuardHawk, LedgerHawk, NoteHawk and the other Hawk apps).

> **Preview (0.2.0).** Your vault is real now: it's saved on your PC, encrypted with AES-256-GCM and a key made from your master password with Argon2id. You can add, edit and delete items. Autofill, passkeys, importing, sharing and sync are still marked **coming soon**. It's an early preview, so keep a copy of your important passwords somewhere else too for now.

## What works

- **Your vault:** the first time, VaultHawk asks you to pick a master password (at least 10 characters, and not easy to guess) and creates an encrypted vault. After that it opens locked and asks for that password. A few wrong passwords in a row make you wait a little longer between tries.
- **Locking:** Lock vault (Ctrl+L) forgets the key and every item. VaultHawk also locks itself after 15 minutes without use, when Windows locks, and when the PC sleeps.
- **Adding and editing:** New item (Ctrl+N) for logins, payment cards, identities, secure notes, SSH keys, Wi-Fi networks, software licenses and bank accounts. Each kind starts with the right fields; add your own, make any field secret, pick a folder, tags and a color, and generate a password right in the editor. Edit with the Edit button, Ctrl+E or a double-click. Save with Ctrl+S.
- **One-time codes:** paste the setup key or otpauth:// link a site gives you, and VaultHawk shows the live six-digit code.
- **Password history:** changing a password keeps the last ten old ones on the item.
- **Trash:** deleted items stay for 30 days and can be restored or deleted for good.
- **Vault page:** every item in a category with live search, and the selected item's details: show/hide secrets, copy any field, live codes with a countdown, strength, reused and old-password badges, notes, tags and dates. Up/Down moves through the list.
- **Copying:** passwords, codes and other secrets clear from the clipboard after 30 seconds, and when the vault locks.
- **Generator:** passwords, passphrases and PINs from Windows' cryptographic random number generator, with their real strength.
- **Security:** a health score with weak, reused and old passwords and logins without two-step sign-in.
- **Home:** favorites, recently used items, vault health and what's in each category; a brand-new vault shows where to start.
- **Sample vault:** "Open the sample vault" on the lock screen opens a made-up vault to try things out. Nothing in it is saved.
- Light and dark mode.

### Shortcuts

| Key | Does |
|---|---|
| Ctrl+N | New item |
| Ctrl+E | Edit the selected item |
| Ctrl+S / Esc | Save / cancel in the editor |
| Ctrl+F | Search the vault |
| Ctrl+Shift+U | Copy the selected item's username |
| Ctrl+Shift+C | Copy its password |
| Ctrl+Shift+O | Copy its one-time code |
| Ctrl+G | Generator |
| Ctrl+L | Lock |
| Ctrl+, | Settings |

## How your vault is protected

- **File:** `%AppData%\VaultHawk\vault.vaulthawk`. The previous version is kept next to it as `vault.vaulthawk.bak`.
- **Key:** your master password goes through **Argon2id** (64 MiB of memory, 3 passes, 4 lanes, a random 16-byte salt) to make a 256-bit key. That takes about a second, which makes guessing passwords very slow. The self-test checks the Argon2id code against the official RFC 9106 test vector.
- **Encryption:** the whole vault is encrypted with **AES-256-GCM** with a fresh random nonce on every save. GCM also detects any change to the file. The header's settings are bound in too, so editing them makes the file fail to open instead of quietly weakening it.
- **Saving:** every change is written to a temporary file first and then swapped in, so a crash can't leave half a vault.
- **Never stored:** your master password and the key are never written to disk or sent anywhere. Locking wipes the key from memory.
- **No recovery:** if you forget your master password, nobody (including Bytehawk Studio) can open your vault. That's the point, but it means you need to remember it.

## Sample vault

The sample vault (opened from the lock screen) has 22 items for a made-up person, Alex Rivera: 12 logins (two with passkeys, three with one-time codes), two payment cards (the standard test card numbers), an identity, two secure notes, an SSH key, two Wi-Fi networks, a software license and a bank account. Some passwords are deliberately weak, reused or old so the Security page has something to show. Every person, business, number and password is invented.

## Planned

- Change your master password, unlock with Windows Hello, adjustable auto-lock and clipboard timing
- Browser extension for Chrome, Edge and Firefox (through the Bytehawk Studio Launcher) to fill logins, cards and one-time codes
- Passkeys
- Breach checks that never send your passwords (k-anonymity)
- Import from browsers, Bitwarden, 1Password, KeePass, LastPass, Dashlane and CSV; export to an encrypted backup, CSV or JSON
- Shared Family collections, secure send and emergency access
- VaultHawk Server (self-hosted, end-to-end encrypted) for sync, plus Android and iOS apps

## Run it

- **Installer:** `VaultHawk-<version>-Setup.exe` from Releases (or through the Bytehawk Studio Launcher).
- **From source:** install the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), then double-click `run.bat`.
- **Build the exe, zip and installer:** `.\build.ps1` (needs Inno Setup 6: `winget install JRSoftware.InnoSetup`).

## Project layout

| Path | What |
|---|---|
| `src/VaultHawk.Desktop` | WPF (.NET 8) app |
| `src/VaultHawk.Desktop/Models` | Vault items and kinds, the sample vault, sidebar sections, icon names |
| `src/VaultHawk.Desktop/Services/Passwords.cs` | Password generator, word list and strength meter |
| `src/VaultHawk.Desktop/Services/VaultFile.cs` | The encrypted vault file (Argon2id + AES-256-GCM) |
| `src/VaultHawk.Desktop/Services/Vault.cs` | The open vault (create, unlock, save, lock, Trash), one-time codes (RFC 6238), the self-clearing clipboard and the security report |
| `src/VaultHawk.Desktop/Views` | Lock screen, Home, Vault and the item editor, Generator, Security, Trash, dialogs and "coming soon" pages |
| `src/VaultHawk.Desktop/Services` | Also settings, theme, self-test and screenshots (used by CI) |
| `installer/VaultHawk.iss` | Inno Setup installer |
| `tools/` | Icon, icon-font and installer-image generators |

## Releasing

Change `<Version>` in `src/VaultHawk.Desktop/VaultHawk.Desktop.csproj` and push to `main`. GitHub Actions builds the app, runs the self-test and the installer test, takes screenshots, and publishes GitHub Release `v<version>` with the Setup .exe and a portable zip. The Bytehawk Studio Launcher installs and updates VaultHawk from that release.

© 2026 Bytehawk Studio
