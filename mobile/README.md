# VaultHawk for Android

Your VaultHawk vault on your phone. Flutter, Android 7+ (API 24). Made by Bytehawk Studio.

VaultHawk for Android signs in to your own [VaultHawk Server](../server/README.md) with the same account as
VaultHawk for Windows (Devices & sync), and keeps a copy of your vault on the phone so it works offline.

| Screen | What it does |
| --- | --- |
| **Vault** | Every item, with search, Favorites, a filter for each kind (logins, cards, identities, notes, SSH keys, Wi-Fi, licenses, bank accounts) and each shared collection. Copy a password straight from the list. Pull down to sync. |
| **Item** | Copy any field, show or hide secrets, live one-time codes with a countdown, open the website, notes, password history. Favorite, edit, Share… (move into a shared collection), Secure send…, Move to Trash. Items in a view-only collection can be copied but not changed. |
| **New / Edit** | All eight kinds with the same fields as Windows, custom fields (hidden or not), a password generator and strength meter, one-time code setup keys or otpauth:// links, notes and folders. |
| **Generator** | Passwords, passphrases (the same 551-word list) and PINs, with how long they'd take to crack. Copy, or save as a new item. |
| **Security** | A score, and weak, reused, old and breached passwords (Have I Been Pwned, k-anonymity: only 5 characters of a hash are sent), and logins without two-step sign-in. |
| **Sharing & family** | Shared collections: create, invite by username with view / edit / manage access, change access, remove people, rename, leave, delete (items move back to your vault), activity. |
| **Secure send** | Links for text or files (up to 50 MB) that expire after 1 hour to 30 days or a number of views, with an optional password. The link is copied to paste into a message. |
| **Emergency access** | Trusted contacts (view only or take over, 1–90 day wait): invite, approve or turn down requests; accept, request, open someone's vault read-only, take over. |
| **Account & devices** | Sync status, Sync now, the devices signed in to your account (sign one out), sign this phone out. |
| **Settings** | Auto-lock (when you leave the app, after 1–60 minutes, or never), fingerprint/face unlock, how soon copied passwords are cleared, theme. |

There's also a sample vault (from the welcome screen) to look around without an account.

## Security

- Signing in derives your account keys on the phone (PBKDF2-SHA256, 600,000 rounds); the server only ever sees the
  auth secret and sealed data. Everything uses the same formats as Windows ([`lib/crypto.dart`](lib/crypto.dart)):
  AES-256-GCM records, ECDH P-256 boxes for sharing and emergency access, PBKDF2 for send passwords.
- The vault on the phone (`vault.bin` in the app's private storage) is encrypted with your account's data key. Your
  account password opens it; with fingerprint unlock on, the data key is also kept in the Android Keystore.
- The window is marked secure (no screenshots, screen recordings or recent-apps previews), backups are off, copied
  passwords and codes are cleared from the clipboard, and the vault locks when you leave the app for the time you
  choose.

## Tests

- `test/crypto_test.dart` checks the encryption against [`server/test-vectors.json`](../server/test-vectors.json)
  (the same vectors the server tests check; the sharing box was made with a separate implementation).
- `test/logic_test.dart`: items from Windows round-trip without losing fields, dates, one-time codes (RFC 6238),
  the generator, strength and the Security report.
- `test/sync_test.dart`: with `VH_TEST_SERVER` set (CI starts a VaultHawk Server), two phones for one person and a
  second person go through syncing both ways, an item written the Windows way, shared collections with roles,
  Secure Send and emergency access.
- `test/screenshots_test.dart` renders every main screen in light and dark (CI publishes them to the
  `screenshots-android` branch) and walks through the sample vault.

## Build

CI ([`.github/workflows/android.yml`](../.github/workflows/android.yml)) creates the Android project with
`flutter create`, applies [`tool/patch_native.py`](tool/patch_native.py), runs the tests, builds the APK, checks it
starts on an emulator, and on main publishes release `android-v<version>` (never marked latest, so the Bytehawk
Studio Launcher keeps installing the Windows app). To release, change `version:` in `pubspec.yaml` and push to main.

Locally: `flutter create --platforms=android --org com.bytehawkstudio --project-name vaulthawk . && cp -r android-res/. android/app/src/main/res/ && python3 tool/patch_native.py android && flutter run`.
