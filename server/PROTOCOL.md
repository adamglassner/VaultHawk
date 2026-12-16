# VaultHawk sync protocol (version 1)

How VaultHawk talks to VaultHawk Server. The reference code is [`VaultHawk.Sync`](VaultHawk.Sync) (C#, used by the
server and the Windows app). [`test-vectors.json`](test-vectors.json) has fixed inputs and outputs it's tested against,
that VaultHawk for Android ([`mobile/lib/crypto.dart`](../mobile/lib/crypto.dart)) is tested against as well.

## Encryption

Everything a device sends about your vault is sealed on the device. The server only sees usernames, record ids,
collection names, timestamps, sizes, and who shares with whom.

| Step | How |
| --- | --- |
| Password → secrets | PBKDF2-HMAC-SHA256(password, random 16-byte salt, iterations; default 600,000, server accepts 100,000–10,000,000) → 64 bytes. The first 32 are the **auth secret** (sent to the server, which stores a salted hash of it). The last 32 are the **key-encryption key** (never leaves the device). |
| Data key | 32 random bytes made when the account is created. Stored on the server only wrapped: `Seal(KEK, dataKey, "vh-key-v1")`. |
| Seal | AES-256-GCM with a random 12-byte nonce and the given associated data. Written as `"v1." + base64(nonce ‖ ciphertext ‖ 16-byte tag)`. |
| Records | `Seal(dataKey, UTF-8 JSON, "vh-rec-v1:{collection}:{id}")`, so a sealed record can't be moved to another id. |
| Files | The same, as raw bytes (`nonce ‖ ciphertext ‖ tag`), with `"vh-file-v1:{name}"`. |
| Recovery key | 20 random bytes, shown as base32 in groups of four (`GIZT-INJW-…`). HKDF-SHA256 (empty salt) gives a recovery auth secret (info `vh-recovery-auth`) and a recovery KEK (info `vh-recovery-kek`). The server stores a hash of the first and the data key sealed with the second. |

| Key pair | Each account has one ECDH P-256 key pair for sharing and emergency access. The public key (SPKI, base64) is stored as is; the private key (PKCS#8) is stored as `Seal(dataKey, privateKey, "vh-priv-v1")`. |
| Box (seal to a public key) | A one-time P-256 key pair; ECDH with the recipient's public key; HKDF-SHA256(secret, salt = one-time public key, info `"vh-box-v1:" + aad`) → 32 bytes; then AES-256-GCM with the aad. Written as `"b1." + base64(length (2 bytes, big-endian) ‖ one-time public key ‖ nonce ‖ ciphertext ‖ tag)`. |
| Shared collections | A random 32-byte collection key, boxed to each member's public key with `"vh-share-key-v1:{shareId}"`. Items in it: `Seal(collectionKey, JSON, "vh-share-rec-v1:{shareId}:{id}")`. |
| Emergency access | When the trusted person has accepted, the vault owner's device boxes the data key to them with `"vh-emergency-v1:{grantId}"`. The server only hands it over once access is granted. |
| Secure send | A random 32-byte key that only lives in the link's `#fragment` (browsers don't send it to the server). Contents: `Seal(key, JSON, "vh-send-v1:{id}")`, a file: `SealBytes(key, bytes, "vh-send-file-v1:{id}")`. The name shown in your list is sealed with your data key (`"vh-send-name"`). A send password is checked with PBKDF2-SHA256(password, `"vh-send-access:{id}"`, 100,000) → 32 bytes, which the server stores hashed. |

Changing the password re-wraps the same data key, so nothing has to be encrypted again. Using the recovery key
sets a new password the same way.

## API

JSON over HTTP(S), camelCase, under `/api/v1`. Errors are `{"error": "<code>", "message": "<sentence a person can read>"}`
with a 4xx/5xx status. Signed-in calls send `Authorization: Bearer <token>`; a token belongs to one device and lasts
180 days from its last use. `401` means the device was signed out (password changed, recovery used, or the admin
signed it out). `503` with `paused` means the admin stopped syncing; devices keep their changes and try later.

| Call | Body → answer |
| --- | --- |
| `GET /info` | → `name, version, openSignup, syncing, protocolVersion` |
| `POST /auth/prelogin` | `username` → `kdfSalt, iterations` (unknown usernames get a stable made-up salt) |
| `POST /auth/register` | `username, inviteCode?, authSecret, kdfSalt, iterations, wrappedKey, recoveryAuthSecret, recoveryWrappedKey, device` → session |
| `POST /auth/login` | `username, authSecret, device` → session |
| `POST /auth/recover/start` | `username, recoveryAuthSecret` → `recoveryWrappedKey` |
| `POST /auth/recover/finish` | `username, recoveryAuthSecret, newAuthSecret, kdfSalt, iterations, wrappedKey, device` → session (other devices are signed out) |
| `POST /auth/password` | `currentAuthSecret, newAuthSecret, kdfSalt, iterations, wrappedKey` (other devices are signed out) |
| `POST /auth/logout` | signs this device out |
| `GET /account` | → `username, createdAt, records, fileBytes, devices[id, name, platform, appVersion, lastSeen, isThisDevice]` |
| `DELETE /account/devices/{id}` | signs that device out |
| `GET /sync/changes?since=N` | → `changes[collection, id, seq, modified, deleted, payload?], latest, more` (up to 1,000, oldest first) |
| `POST /sync/push` | `changes[collection, id, modified, deleted, payload?]` (up to 500) → `results[collection, id, status, seq], latest` |
| `PUT /files/{name}` | sealed bytes (up to 50 MB) |
| `GET`/`HEAD /files/{name}` | → sealed bytes, or 404 |
| `DELETE /files/{name}` | |
| `GET`/`PUT /account/keys` | → / `publicKey, wrappedPrivateKey` |
| `GET /users/{username}/key` | → `username, publicKey` (to share with someone) |
| `GET /shares` | → collections you're in: `id, name, owner, role, wrappedKey, seq, members[username, role, addedAt]` |
| `POST /shares` | `id, name, wrappedKey` (your own copy of the key) |
| `PATCH`/`DELETE /shares/{id}` | rename (owner or manager) / delete (owner) |
| `POST /shares/{id}/members` | `username, role, wrappedKey` (boxed to them) |
| `PATCH`/`DELETE /shares/{id}/members/{username}` | `role` / remove (members can remove themselves to leave) |
| `GET /shares/{id}/changes?since=N`, `POST /shares/{id}/push` | like `/sync/…`, for the collection (push needs `editor` or above) |
| `GET /shares/{id}/activity` | → `at, username, detail` (joins, leaves, role changes, how many items changed) |
| `GET`/`POST /sends`, `PUT /sends/{id}/file`, `DELETE /sends/{id}` | your sends: `id, name, kind (text/file), payload, expiresAt, maxViews?, accessSecret?, fileSize` |
| `POST /public/sends/{id}` | no sign-in: `accessSecret?` → `kind, payload, fileSize, expiresAt, viewsLeft` (counts a view) |
| `POST /public/sends/{id}/file` | no sign-in: `accessSecret?` → sealed file bytes |
| `GET /emergency` | → `trusted` (people you picked), `trustedBy` (people who picked you): `id, grantor, grantee, access (view/takeover), waitDays, status, requestedAt, availableAt, available, granteePublicKey` |
| `POST /emergency` | `grantee, access, waitDays` (1–90) |
| `POST /emergency/{id}/accept`, `/request` | the trusted person |
| `POST /emergency/{id}/confirm` | the owner's device: `wrappedKey` (data key boxed to the trusted person) |
| `POST /emergency/{id}/approve`, `/reject` | the owner (reject also ends granted access) |
| `GET /emergency/{id}/vault` | the trusted person, once available: → `grantor, wrappedKey, changes` |
| `POST /emergency/{id}/takeover` | the trusted person with `takeover` access: `newAuthSecret, kdfSalt, iterations, wrappedKey` (signs the owner's devices out) |

Status of an emergency grant: `invited → accepted → confirmed → requested → approved`. A request is granted by itself
once `waitDays` have passed without a reject. `GET /send/{id}` (outside `/api`) is the page a recipient opens; it
decrypts in the browser.

A session is `token, username, wrappedKey, kdfSalt, iterations, latestSeq`. `device` is `name, platform, appVersion`.
Ten failed sign-ins (or recoveries) for a name or address in 15 minutes lock it for 15 minutes.

## Syncing

- Each account has a counter. Every accepted change gets the next number (`seq`); records keep their latest.
- `modified` is the record's last edit time in Unix milliseconds, set by the device that made the edit.
- **Push.** A change is accepted unless the server's copy has a later `modified`; then it's `stale` and the result
  carries the server copy's `seq`. A device that gets `stale` lowers its "last seen" number below that `seq` so its
  next pull fetches the newer copy.
- **Pull.** Devices ask for everything after the last `seq` they saw, page by page while `more` is true, and
  apply each record unless they've changed it since and their edit is newer (it is sent next time).
- **Deletes** are pushed with `deleted: true` and no payload, stamped later than the last version the device had,
  and kept on the server so devices that were away still see them.
- A device remembers, for each record, the edit time the server last had. A record whose edit time differs, or that
  has disappeared, is a local change to send. Records arriving from the server are recorded the same way, so they
  aren't sent back.

### Collections

| Collection | What |
| --- | --- |
| `items` | One vault item each (logins, cards, notes, identities…; `VaultItem` as in the vault file, PascalCase JSON: `Id`, `Kind`, `Title`… Clients keep fields they don't know about). Items in the Trash are sent with `deleted` set inside the item; deleting forever sends a delete. Shared collections use the same collection name inside the share. |
| `settings` | Reserved for settings shared between devices (not used yet). |

Collection names are lowercase letters, digits and dashes (up to 40 characters); ids and file names are letters,
digits, `.`, `-`, `_` and `/` (up to 200, no `..`). Clients ignore collections they don't know, so newer versions can add more.
