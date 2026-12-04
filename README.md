<p align="center"><img src="assets/vaulthawk-256.png" width="128" alt="VaultHawk icon"></p>

# VaultHawk

A free password manager for Windows from **Bytehawk Studio**, part of the Hawk suite. It keeps logins, payment cards, identities, secure notes, SSH keys, Wi-Fi networks, software licenses and bank accounts in one vault locked by your master password, generates strong passwords, shows one-time codes and checks your passwords for problems. It uses Bytehawk's Hawkline look (the same left sidebar as GuardHawk, LedgerHawk, NoteHawk and the other Hawk apps).

> **Preview (0.1.0): this is the shell.** It opens a made-up sample vault, kept in memory only. **Any master password unlocks it, and nothing is encrypted or saved yet**, so don't put real passwords in it. Saving your own vault, encryption, autofill, passkeys, sharing and sync are marked **coming soon**.

## What works in the shell

- **Lock screen:** VaultHawk starts locked; Lock vault in the sidebar (or Ctrl+L) locks it again and clears anything it copied.
- **Vault:** every item in a category (All items, Favorites, Logins, Payment cards, Identities, Secure notes, SSH keys, Wi-Fi networks, Software licenses, Bank accounts) with live search, and the selected item's details: show/hide secrets, copy any field, live one-time codes with a countdown, passkey and strength badges, notes, tags and dates. Up/Down moves through the list.
- **Copying:** passwords, codes and other secrets clear from the clipboard after 30 seconds (unless you've copied something else since).
- **Favorites:** star and unstar items (for this session).
- **Generator:** passwords (8–64 characters, choose the character sets, avoid look-alikes), passphrases (3–10 words, separator, capitals, a number) and PINs, from Windows' cryptographic random number generator, with their real strength and a list of what you generated this session.
- **Security:** a health score and the items behind it: weak passwords, reused passwords, passwords over a year old and logins without two-step sign-in.
- **Home:** favorites, recently used items, vault health, what's in each category and what's coming.
- A "coming soon" page for every planned section, listing what it will do.
- Light and dark mode.

### Shortcuts

| Key | Does |
|---|---|
| Ctrl+F | Search the vault |
| Ctrl+Shift+U | Copy the selected item's username |
| Ctrl+Shift+C | Copy its password |
| Ctrl+Shift+O | Copy its one-time code |
| Ctrl+G | Generator |
| Ctrl+L | Lock |
| Ctrl+, | Settings |

## Sample vault

22 items for a made-up person, Alex Rivera: 12 logins (two with passkeys, three with one-time codes), two payment cards (the standard test card numbers), an identity, two secure notes, an SSH key, two Wi-Fi networks, a software license and a bank account. Some passwords are deliberately weak, reused or old so the Security page has something to show. Every person, business, number and password is invented.

## Planned

- An encrypted vault file: AES-256-GCM, with the key from your master password through Argon2id
- Adding, editing, folders, password history and the Trash
- Unlock with Windows Hello; auto-lock on idle, sleep and when Windows locks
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
| `src/VaultHawk.Desktop/Services/Vault.cs` | The open vault, one-time codes (RFC 6238), the self-clearing clipboard and the security report |
| `src/VaultHawk.Desktop/Views` | Lock screen, Home, Vault, Generator, Security and "coming soon" pages |
| `src/VaultHawk.Desktop/Services` | Also settings, theme, self-test and screenshots (used by CI) |
| `installer/VaultHawk.iss` | Inno Setup installer |
| `tools/` | Icon, icon-font and installer-image generators |

## Releasing

Change `<Version>` in `src/VaultHawk.Desktop/VaultHawk.Desktop.csproj` and push to `main`. GitHub Actions builds the app, runs the self-test and the installer test, takes screenshots, and publishes GitHub Release `v<version>` with the Setup .exe and a portable zip. The Bytehawk Studio Launcher installs and updates VaultHawk from that release.

© 2026 Bytehawk Studio
