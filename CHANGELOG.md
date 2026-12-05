# Changelog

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
