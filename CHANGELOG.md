# Changelog

## 0.5.1 (2026-12-15)

- VaultHawk for Android is here (see [mobile/](mobile/)): it signs in to the same VaultHawk Server account. Devices & sync no longer says phone apps are coming soon, and shows phones with a phone icon.

## 0.5.0 (2026-12-04)

VaultHawk Server: sync, sharing, Secure Send and emergency access. Needs VaultHawk Server 1.0.0 (install it from Bytehawk Servers in the launcher, or see [server/](server/)).

- **Devices & sync:** sign in to (or create) an account on your own VaultHawk Server and your vault syncs with every PC signed in to it: after you unlock, a few seconds after each change, and every five minutes. Each item is encrypted on your PC with your account's data key before it's sent; the server can't read anything. The newer edit of an item wins; it works offline and catches up later. See and sign out other devices. A recovery key is shown once when you create the account.
- **Sharing & family:** shared collections with view-only, edit or manage access, invites by username, role changes, removing people, leaving, renaming, deleting (items move back to your own vault) and an activity log. Items in a collection are encrypted with its key, which is sealed to each member's public key. Share… in an item's More menu moves it into a collection; view-only items can't be edited or deleted.
- **Secure send:** text or files up to 50 MB, expiring after 1 hour to 30 days or a number of views, with an optional password. The link carries the key after the #, which browsers never send to the server; recipients open it in any browser. List and delete your sends. Secure send… in an item's More menu starts one with the item's details.
- **Emergency access:** add trusted contacts (view-only or take over) with a waiting period of 1 to 90 days. They accept, can request access, and get in when you approve or the wait runs out without you turning it down. Open someone's vault read-only, or set a new password for their account with take-over access.
- The sidebar shows when the vault last synced (or what went wrong).

## 0.4.0 (2026-12-04)

The browser extension and passkeys.

- **VaultHawk browser extension** for Chrome, Edge, Brave and Firefox 128+ (released with the app; the launcher installs it):
  - A VaultHawk button in login, sign-up, one-time-code, card and address fields, with a menu of what fits: the logins saved for this site, one-time codes, a strong password for sign-up forms, your cards and identities.
  - Fills only on the site a login was saved for; filling it anywhere else needs a yes in the popup (look-alike phishing sites don't get your password).
  - Offers to save a login after you sign in, or update it after you change a password (the old one goes into password history).
  - Toolbar popup: the logins for this tab (fill, copy username, password or code), search across all logins, and the generator.
  - Ctrl+Shift+L fills the login for the site; right-click a text box to fill a login or a strong password.
- **Passkeys:** when a site offers a passkey, the extension can save it in VaultHawk (ES256 / P-256, kept in the login, encrypted with the vault) and sign you in with it later. Pick "Use another device" for the browser's own passkeys. The Passkeys page lists them all; remove ones you don't use. Bitwarden exports bring their passkeys along.
- **Connecting:** the browser starts VaultHawk.exe as its native-messaging host (registered for your Windows account only) and it talks to the running app over a pipe only your account can open. The first time each browser connects, VaultHawk asks you to allow it; remove browsers any time in Autofill & browser. Nothing is shared while VaultHawk is locked.

## 0.3.0 (2026-12-04)

Settings, Windows Hello, importing and exporting, breach checks and auto-type.

- **Settings page:** change your master password and key strength (Standard, Strong or Maximum Argon2id), unlock with Windows Hello, lock after 1 minute to 4 hours (or never), lock when Windows locks, on sleep or when minimized, how long copied passwords stay on the clipboard, auto-type keys and sequence, theme, vault file location, and a printable emergency kit.
- **Windows Hello unlock** (face, fingerprint or PIN): the vault key is wrapped with a Windows Hello key kept in the PC's security chip, plus DPAPI. The master password always works too.
- **Import** from Chrome, Edge, Firefox, Bitwarden (JSON and CSV), 1Password (.1pux and CSV), KeePass (XML), KeePassXC, LastPass, Dashlane, any CSV with a header row, and VaultHawk backups. A preview shows what was found, flags items already in your vault and lets you pick what to add; afterwards it offers to delete the unencrypted export file.
- **Export** to an encrypted backup (.vaulthawk, with your master password or its own), JSON or CSV (after re-entering your master password).
- **Breach checks:** Security › Check now compares your passwords with Have I Been Pwned's list of breached passwords. Only the first 5 characters of each password's SHA-1 hash leave your PC. Breached passwords get their own section and count most in the health score.
- **Change password** buttons on the Security page open the site's change-password page and the item's editor with a new generated password.
- **Auto-type:** press Ctrl+Alt+A (or your choice) in any sign-in window and VaultHawk types the matching login; picks from a list when several match. Also from an item's More menu. The Autofill page lets you try the matching.
- **Vault page:** sorting (name, recently used, recently edited, newest) and a folder filter; Move to folder; Open website now opens it.
- **Generator:** remembers its settings; New login starts a login with the generated password.

## 0.2.0 (2026-12-04)

Your own encrypted vault.

- **Real vault:** the first start asks for a master password and creates `%AppData%\VaultHawk\vault.vaulthawk`, encrypted with AES-256-GCM using a key made from your master password with Argon2id (64 MiB, 3 passes). Every save is atomic and keeps the previous version as a `.bak`. The master password and key are never stored.
- **Unlocking:** the lock screen asks for your master password, waits a little longer after repeated wrong tries, and explains that a forgotten password can't be recovered. The sample vault is still there behind "Open the sample vault" (nothing in it is saved).
- **Auto-lock:** after 15 minutes without use, when Windows locks and when the PC sleeps. Locking wipes the key from memory and clears the clipboard.
- **Add and edit items** of every kind in the details pane: kind-specific fields, custom and secret fields, folders, tags, colors, favorites, notes, a password generator and strength meter, and one-time-code setup keys or otpauth:// links. Ctrl+N, Ctrl+E, Ctrl+S, Esc; double-click to edit.
- **Password history:** the last ten passwords of each item, from the item's More menu.
- **Duplicate** items from the More menu.
- **Trash:** deleted items stay 30 days; restore them, delete them for good or empty the Trash.
- **New vault Home:** a brand-new vault shows a "Fill your vault" card.
- Hawkline dialogs (from NoteHawk) for confirmations.
- Self-test: Argon2id against RFC 9106, vault file round trips, wrong passwords, tampered files and edited headers, creating, locking and unlocking from the lock screen, the editor, password history and the Trash.

## 0.1.0 (2026-12-04)

First preview: the VaultHawk shell in Bytehawk's Hawkline style.

- Hawkline sidebar: New item, search, Home, Vault, Generator, Security, Passkeys, Sharing & family, Secure send, Autofill & browser, Import & export, Emergency access, Devices & sync, Trash, vault categories with counts, Lock vault, light/dark mode and Settings.
- Lock screen at start and on Lock vault (Ctrl+L). In this preview any password unlocks the sample vault; Windows Hello is coming soon.
- Vault: categories with live search and the selected item's details: show/hide and copy fields, live one-time codes with a countdown, passkey, strength, reused and old-password badges, notes, tags and dates. Copied secrets clear from the clipboard after 30 seconds and when the vault locks.
- Generator: passwords, passphrases and PINs from the system's cryptographic random number generator, with their strength and this session's history.
- Security: a health score with weak, reused and old passwords and logins without two-step sign-in. Breach checks are coming soon.
- Home: favorites, recently used items, vault health, categories and the roadmap.
- A made-up sample vault with 22 items. Saving, encryption, adding and editing items are coming soon.
