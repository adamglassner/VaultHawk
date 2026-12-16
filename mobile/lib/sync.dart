import 'dart:async';
import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import 'api.dart';
import 'crypto.dart';
import 'models.dart';
import 'store.dart';

/// What signing in gives back: the account, the opened data key, a vault with the session and key pair, and the
/// recovery key to show once when the account is new.
class SignInResult {
  SignInResult(this.account, this.dataKey, this.data, this.recoveryKey);
  final Account account;
  final Uint8List dataKey;
  final VaultData data;
  final String? recoveryKey;
}

class Accounts {
  static String? normalizeUsername(String name) {
    final n = name.trim().toLowerCase();
    if (n.length < 3 || n.length > 32) return null;
    return RegExp(r'^[a-z0-9._-]+$').hasMatch(n) ? n : null;
  }

  static String? checkPassword(String p) => p.length < 10 ? 'Use at least 10 characters for the account password.' : null;

  static Map<String, dynamic> device(String appVersion, String name) => {'name': name, 'platform': 'Android', 'appVersion': appVersion};

  /// Signs in or creates an account, and makes sure it has a key pair for sharing.
  static Future<SignInResult> signIn(String server, String username, String password,
      {bool create = false, String? invite, required String appVersion, String deviceName = 'Android phone', int iterations = SyncCrypto.defaultIterations, http.Client? client}) async {
    final api = Api(server, client: client);
    try {
      final info = await api.info();
      if ((info['protocolVersion'] as num?)?.toInt() != Api.protocolVersion) {
        throw ApiException(null, 'version', 'That server runs a different version of VaultHawk Server. Update both to the latest.');
      }
      Map<String, dynamic> session;
      Uint8List dataKey;
      String? recoveryText;
      if (create) {
        final name = normalizeUsername(username) ?? (throw ApiException(null, 'bad_username', 'Usernames are 3 to 32 characters: letters, numbers, dots, dashes and underscores.'));
        final bad = checkPassword(password);
        if (bad != null) throw ApiException(null, 'weak_password', bad);
        final salt = SyncCrypto.randomBytes(16);
        final creds = await SyncCrypto.fromPassword(password, salt, iterations);
        dataKey = SyncCrypto.randomBytes(32);
        final (recoveryBytes, text) = SyncCrypto.newRecoveryKey();
        recoveryText = text;
        final recovery = await SyncCrypto.fromRecoveryKey(recoveryBytes);
        session = await api.register({
          'username': name,
          'inviteCode': (invite ?? '').trim().isEmpty ? null : invite!.trim(),
          'authSecret': base64.encode(creds.authSecret),
          'kdfSalt': base64.encode(salt),
          'iterations': iterations,
          'wrappedKey': await SyncCrypto.seal(creds.keyEncryptionKey, dataKey, SyncCrypto.keyAad),
          'recoveryAuthSecret': base64.encode(recovery.authSecret),
          'recoveryWrappedKey': await SyncCrypto.seal(recovery.keyEncryptionKey, dataKey, SyncCrypto.keyAad),
          'device': device(appVersion, deviceName),
        });
      } else {
        final pre = await api.prelogin(username.trim());
        final creds = await SyncCrypto.fromPassword(password, base64.decode('${pre['kdfSalt']}'), (pre['iterations'] as num).toInt());
        session = await api.login({'username': username.trim(), 'authSecret': base64.encode(creds.authSecret), 'device': device(appVersion, deviceName)});
        try {
          dataKey = await SyncCrypto.open(creds.keyEncryptionKey, '${session['wrappedKey']}', SyncCrypto.keyAad);
        } catch (_) {
          throw ApiException(null, 'bad_key', "Signed in, but your data key couldn't be opened. Try signing in again.");
        }
      }
      return await _finish(api, session, dataKey, recoveryText);
    } finally {
      api.close();
    }
  }

  /// Forgot the account password: the recovery key opens the data key, and a new password is set.
  static Future<SignInResult> recover(String server, String username, String recoveryKey, String newPassword,
      {required String appVersion, String deviceName = 'Android phone', int iterations = SyncCrypto.defaultIterations, http.Client? client}) async {
    final bytes = SyncCrypto.parseRecoveryKey(recoveryKey) ??
        (throw ApiException(null, 'bad_recovery', "That isn't a recovery key. It looks like ABCD-EFGH-… (32 letters and numbers)."));
    final bad = checkPassword(newPassword);
    if (bad != null) throw ApiException(null, 'weak_password', bad);
    final api = Api(server, client: client);
    try {
      final recovery = await SyncCrypto.fromRecoveryKey(bytes);
      final start = await api.recoveryStart(username.trim(), base64.encode(recovery.authSecret));
      Uint8List dataKey;
      try {
        dataKey = await SyncCrypto.open(recovery.keyEncryptionKey, '${start['recoveryWrappedKey']}', SyncCrypto.keyAad);
      } catch (_) {
        throw ApiException(null, 'bad_recovery', "That recovery key doesn't open this account's data.");
      }
      final salt = SyncCrypto.randomBytes(16);
      final creds = await SyncCrypto.fromPassword(newPassword, salt, iterations);
      final session = await api.recoveryFinish({
        'username': username.trim(),
        'recoveryAuthSecret': base64.encode(recovery.authSecret),
        'newAuthSecret': base64.encode(creds.authSecret),
        'kdfSalt': base64.encode(salt),
        'iterations': iterations,
        'wrappedKey': await SyncCrypto.seal(creds.keyEncryptionKey, dataKey, SyncCrypto.keyAad),
        'device': device(appVersion, deviceName),
      });
      return await _finish(api, session, dataKey, null);
    } finally {
      api.close();
    }
  }

  static Future<SignInResult> _finish(Api api, Map<String, dynamic> session, Uint8List dataKey, String? recovery) async {
    api.token = '${session['token']}';
    final data = VaultData()..token = api.token!;
    final keys = await api.keys();
    if (keys['publicKey'] == null || keys['wrappedPrivateKey'] == null) {
      final (pub, priv) = Box.newKeyPair();
      await api.setKeys(pub, await SyncCrypto.seal(dataKey, priv, Box.privateKeyAad));
      data.publicKey = pub;
      data.privateKey = base64.encode(priv);
    } else {
      data.publicKey = '${keys['publicKey']}';
      data.privateKey = base64.encode(await SyncCrypto.open(dataKey, '${keys['wrappedPrivateKey']}', Box.privateKeyAad));
    }
    final account = Account(
      server: api.base.toString(),
      username: '${session['username']}',
      kdfSalt: '${session['kdfSalt']}',
      iterations: (session['iterations'] as num).toInt(),
      wrappedKey: '${session['wrappedKey']}',
    );
    return SignInResult(account, dataKey, data, recovery);
  }
}

class SendRow {
  SendRow(this.raw, this.name);
  final Map<String, dynamic> raw;
  final String name;
  String get id => '${raw['id']}';
  String get kind => '${raw['kind']}';
  int get views => (raw['views'] as num?)?.toInt() ?? 0;
  int? get maxViews => (raw['maxViews'] as num?)?.toInt();
  bool get expired => raw['expired'] == true;
  bool get hasPassword => raw['hasPassword'] == true;
  DateTime get expiresAt => apiDate(raw['expiresAt']) ?? DateTime.now();
  DateTime get createdAt => apiDate(raw['createdAt']) ?? DateTime.now();
}

class _Place {
  _Place(this.shareId, this.key, this.state, this.canEdit);
  final String? shareId;
  final List<int> key;
  final PlaceState state;
  final bool canEdit;
  String aad(String id) => shareId == null ? SyncCrypto.recordAad('items', id) : Box.shareRecordAad(shareId!, id);
}

/// Keeps the phone's vault in sync with VaultHawk Server, the same way VaultHawk for Windows does: the newer edit
/// of an item wins, shared collections sync with their own key, and nothing leaves the phone unencrypted.
class SyncEngine {
  SyncEngine(this.store, {required this.appVersion, this.httpClient, this.onChanged});

  final Store store;
  final String appVersion;
  final http.Client Function()? httpClient;
  void Function()? onChanged;

  Completer<String?>? _current;
  bool _again = false;
  bool get isSyncing => _current != null;

  bool get signedIn => store.account != null && store.isUnlocked;
  VaultData get data => store.data!;
  List<int> get dataKey => store.dataKey!;

  Api api() => Api(store.account!.server, client: httpClient?.call(), token: data.token);

  static int ms(DateTime t) => t.millisecondsSinceEpoch;

  /// Syncs (or joins the sync that's running, which then goes round once more). Returns an error, or null.
  Future<String?> syncNow() {
    if (!signedIn) return Future.value(null);
    if (_current != null) {
      _again = true;
      return _current!.future;
    }
    final c = _current = Completer<String?>();
    onChanged?.call();
    _loop().then(c.complete);
    return c.future;
  }

  Future<String?> _loop() async {
    final d = data;
    String? error;
    final client = api();
    try {
      do {
        _again = false;
        await _place(client, _Place(null, dataKey, d.personal, true));
        await _shares(client);
        await _confirmEmergency(client);
        d.lastSync = DateTime.now();
        d.lastError = null;
        d.needsSignIn = false;
      } while (_again && store.isUnlocked && identical(store.data, d));
    } on ApiException catch (e) {
      error = e.isAuthProblem ? 'This phone was signed out of VaultHawk Server. Sign in again in Settings › Account.' : e.message;
      if (e.isAuthProblem) d.needsSignIn = true;
      d.lastError = error;
    } catch (e) {
      error = d.lastError = "Something on the server couldn't be read with your keys ($e).";
    } finally {
      client.close();
      _current = null;
      if (store.isUnlocked && identical(store.data, d)) await store.save();
      onChanged?.call();
    }
    return error;
  }

  Future<void> _place(Api client, _Place place) async {
    while (true) {
      final r = place.shareId == null ? await client.changes(place.state.lastSeq) : await client.shareChanges(place.shareId!, place.state.lastSeq);
      for (final ch in (r['changes'] as List)) {
        final c = Map<String, dynamic>.from(ch as Map);
        if (c['collection'] == 'items') await _apply(place, c);
        place.state.lastSeq = max(place.state.lastSeq, (c['seq'] as num).toInt());
      }
      if (r['more'] != true) {
        place.state.lastSeq = max(place.state.lastSeq, (r['latest'] as num).toInt());
        break;
      }
    }
    await _push(client, place);
  }

  Future<void> _apply(_Place place, Map<String, dynamic> ch) async {
    final id = '${ch['id']}';
    final modified = (ch['modified'] as num).toInt();
    final local = data.items[id];
    final here = local != null && local.shareId == place.shareId;
    final changedHere = here && place.state.known[id] != local.modifiedMs;
    if (ch['deleted'] == true) {
      if (here && (!changedHere || modified >= local.modifiedMs)) data.items.remove(id);
      place.state.known.remove(id);
      return;
    }
    if (local != null && !here && local.modifiedMs > modified) return; // moved elsewhere more recently
    if (changedHere && local.modifiedMs > modified) return; // our edit is newer: it goes up next
    final json = utf8.decode(await SyncCrypto.open(place.key, '${ch['payload']}', place.aad(id)));
    final item = VaultItem(Map<String, dynamic>.from(jsonDecode(json) as Map));
    if (item.id != id) return;
    item.shareId = place.shareId;
    item.collection = place.shareId == null ? 'My vault' : (data.shares[place.shareId]?.name ?? 'Shared');
    data.items[id] = item;
    place.state.known[id] = item.modifiedMs;
  }

  Future<void> _push(Api client, _Place place) async {
    if (!place.canEdit) return;
    final items = data.items.values.where((i) => i.shareId == place.shareId).toList();
    final ids = items.map((i) => i.id).toSet();
    final changes = <Map<String, dynamic>>[];
    for (final i in items) {
      if (place.state.known[i.id] == i.modifiedMs) continue;
      final copy = i.clone()..shareId = null;
      changes.add({
        'collection': 'items',
        'id': i.id,
        'modified': i.modifiedMs,
        'deleted': false,
        'payload': await SyncCrypto.seal(place.key, utf8.encode(jsonEncode(copy.raw)), place.aad(i.id)),
      });
    }
    final now = ms(DateTime.now());
    for (final gone in place.state.known.keys.where((id) => !ids.contains(id)).toList()) {
      changes.add({'collection': 'items', 'id': gone, 'modified': max(now, place.state.known[gone]! + 1), 'deleted': true, 'payload': null});
    }
    for (var at = 0; at < changes.length; at += Api.maxPushBatch) {
      final batch = changes.sublist(at, min(at + Api.maxPushBatch, changes.length));
      final r = place.shareId == null ? await client.push(batch) : await client.sharePush(place.shareId!, batch);
      for (final res in (r['results'] as List)) {
        final m = Map<String, dynamic>.from(res as Map);
        final sent = batch.firstWhere((b) => b['id'] == m['id']);
        if (m['status'] == 'ok') {
          if (sent['deleted'] == true) {
            place.state.known.remove(m['id']);
          } else {
            place.state.known['${m['id']}'] = sent['modified'] as int;
          }
        } else if (m['status'] == 'stale') {
          place.state.lastSeq = min(place.state.lastSeq, (m['seq'] as num).toInt() - 1);
        }
      }
    }
  }

  Future<void> _shares(Api client) async {
    final shares = await client.shares();
    final current = shares.map((s) => '${s['id']}').toSet();
    for (final gone in data.shares.keys.where((id) => !current.contains(id)).toList()) {
      data.items.removeWhere((_, i) => i.shareId == gone);
      data.shares.remove(gone);
    }
    for (final s in shares) {
      final id = '${s['id']}';
      var st = data.shares[id];
      if (st == null) {
        st = ShareState()..key = base64.encode(await Box.open(base64.decode(data.privateKey), '${s['wrappedKey']}', Box.shareKeyAad(id)));
        data.shares[id] = st;
      }
      st
        ..name = '${s['name']}'
        ..owner = '${s['owner']}'
        ..role = '${s['role']}'
        ..members = [for (final m in (s['members'] as List? ?? [])) ('${(m as Map)['username']}', '${m['role']}')];
      await _place(client, _Place(id, base64.decode(st.key), st, st.canEdit));
      for (final i in data.items.values.where((i) => i.shareId == id)) {
        i.collection = st.name;
      }
    }
  }

  Future<void> _confirmEmergency(Api client) async {
    final list = await client.emergency();
    for (final g in (list['trusted'] as List? ?? [])) {
      final m = Map<String, dynamic>.from(g as Map);
      if (m['status'] == 'accepted' && m['granteePublicKey'] != null) {
        await client.confirmEmergency('${m['id']}', await Box.seal('${m['granteePublicKey']}', dataKey, Box.emergencyAad('${m['id']}')));
      }
    }
  }

  /// Runs [work] with a client, then syncs.
  Future<T> _with<T>(Future<T> Function(Api) work, {bool sync = true}) async {
    final client = api();
    try {
      return await work(client);
    } finally {
      client.close();
      if (sync) await syncNow();
    }
  }

  // ----- Shared collections -----

  Future<void> createShare(String name) => _with((c) async {
        final key = SyncCrypto.randomBytes(32);
        final id = SyncCrypto.randomBytes(10).map((b) => b.toRadixString(16).padLeft(2, '0')).join();
        await c.createShare(id, name.trim(), await Box.seal(data.publicKey, key, Box.shareKeyAad(id)));
        data.shares[id] = ShareState()
          ..name = name.trim()
          ..owner = store.account!.username
          ..role = 'owner'
          ..key = base64.encode(key)
          ..members = [(store.account!.username, 'owner')];
      });

  Future<void> invite(String shareId, String username, String role) => _with((c) async {
        final their = await c.userKey(username.trim().toLowerCase());
        final key = base64.decode(data.shares[shareId]!.key);
        await c.addMember(shareId, '${their['username']}', role, await Box.seal('${their['publicKey']}', key, Box.shareKeyAad(shareId)));
      });

  Future<void> changeRole(String shareId, String username, String role) => _with((c) => c.changeRole(shareId, username, role));
  Future<void> removeMember(String shareId, String username) => _with((c) => c.removeMember(shareId, username));
  Future<void> leaveShare(String shareId) => _with((c) => c.removeMember(shareId, store.account!.username));
  Future<void> renameShare(String shareId, String name) => _with((c) => c.renameShare(shareId, name.trim()));
  Future<List<Map<String, dynamic>>> shareActivity(String shareId) => _with((c) => c.shareActivity(shareId), sync: false);

  /// Deleting a collection you own: its items move back into your own vault.
  Future<void> deleteShare(String shareId) => _with((c) async {
        await c.deleteShare(shareId);
        for (final i in data.items.values.where((i) => i.shareId == shareId).toList()) {
          final copy = i.clone()
            ..shareId = null
            ..collection = 'My vault'
            ..modified = later(i.modified);
          data.items[copy.id] = copy;
        }
        data.shares.remove(shareId);
      });

  /// An edit time newer than both now and [previous] (so it wins over a delete stamped just after it).
  static DateTime later(DateTime previous) {
    final now = DateTime.now();
    final after = previous.add(const Duration(milliseconds: 5));
    return now.isAfter(after) ? now : after;
  }

  // ----- Devices -----

  Future<Map<String, dynamic>> accountInfo() => _with((c) => c.account(), sync: false);
  Future<void> signOutDevice(String id) => _with((c) => c.signOutDevice(id), sync: false);

  // ----- Secure Send -----

  Future<List<SendRow>> sends() => _with((c) async {
        final list = await c.sends();
        return [
          for (final s in list)
            SendRow(s, await () async {
              try {
                return utf8.decode(await SyncCrypto.open(dataKey, '${s['name']}', SendCrypto.nameAad));
              } catch (_) {
                return '(name unavailable)';
              }
            }())
        ];
      }, sync: false);

  /// Makes a send and returns its link (the key is only in the part after #).
  Future<String> createSend({required String name, String? text, String? fileName, Uint8List? fileBytes, required Duration lasts, int? maxViews, String? password}) =>
      _with((c) async {
        if (fileBytes != null && fileBytes.length > Api.maxFileBytes) throw ApiException(null, 'too_large', 'Files can be up to 50 MB.');
        final key = SyncCrypto.randomBytes(32);
        final id = SendCrypto.base64Url(SyncCrypto.randomBytes(16));
        final kind = fileBytes != null ? 'file' : 'text';
        final payload = kind == 'text' ? {'title': name, 'text': text ?? ''} : {'title': name, 'fileName': fileName ?? 'file', 'mime': 'application/octet-stream'};
        final access = (password ?? '').isEmpty ? null : base64.encode(await SendCrypto.accessSecret(password!, id));
        await c.createSend({
          'id': id,
          'name': await SyncCrypto.seal(dataKey, utf8.encode(name), SendCrypto.nameAad),
          'kind': kind,
          'payload': await SyncCrypto.seal(key, utf8.encode(jsonEncode(payload)), SendCrypto.payloadAad(id)),
          'expiresAt': DateTime.now().toUtc().add(lasts).toIso8601String(),
          'maxViews': maxViews,
          'accessSecret': access,
          'fileSize': fileBytes?.length ?? 0,
        });
        if (fileBytes != null) await c.uploadSendFile(id, await SyncCrypto.sealBytes(key, fileBytes, SendCrypto.fileAad(id)));
        final server = store.account!.server;
        return '${server.endsWith('/') ? server.substring(0, server.length - 1) : server}/send/$id#${SendCrypto.base64Url(key)}';
      }, sync: false);

  Future<void> deleteSend(String id) => _with((c) => c.deleteSend(id), sync: false);

  // ----- Emergency access -----

  Future<Map<String, dynamic>> emergency() => _with((c) => c.emergency(), sync: false);
  Future<void> inviteEmergency(String username, String access, int waitDays) =>
      _with((c) => c.inviteEmergency(username.trim().toLowerCase(), access, waitDays));
  Future<void> emergencyAction(String id, String action) =>
      _with((c) => action == 'remove' ? c.removeEmergency(id) : c.emergencyAction(id, action));

  /// Someone's vault, opened with emergency access: their items, read-only.
  Future<(String, List<VaultItem>)> openEmergencyVault(String id) => _with((c) async {
        final r = await c.emergencyVault(id);
        final key = await Box.open(base64.decode(data.privateKey), '${r['wrappedKey']}', Box.emergencyAad(id));
        final items = <VaultItem>[];
        for (final ch in (r['changes'] as List)) {
          final m = Map<String, dynamic>.from(ch as Map);
          if (m['collection'] != 'items' || m['payload'] == null) continue;
          final item = VaultItem(Map<String, dynamic>.from(
              jsonDecode(utf8.decode(await SyncCrypto.open(key, '${m['payload']}', SyncCrypto.recordAad('items', '${m['id']}')))) as Map));
          if (!item.inTrash) items.add(item);
        }
        items.sort((a, b) => a.title.toLowerCase().compareTo(b.title.toLowerCase()));
        return ('${r['grantor']}', items);
      }, sync: false);

  /// Take-over access: a new password for their VaultHawk Server account.
  Future<void> takeover(String id, String newPassword) => _with((c) async {
        final bad = Accounts.checkPassword(newPassword);
        if (bad != null) throw ApiException(null, 'weak_password', bad);
        final r = await c.emergencyVault(id);
        final key = await Box.open(base64.decode(data.privateKey), '${r['wrappedKey']}', Box.emergencyAad(id));
        final salt = SyncCrypto.randomBytes(16);
        final creds = await SyncCrypto.fromPassword(newPassword, salt, SyncCrypto.defaultIterations);
        await c.takeover(id, {
          'newAuthSecret': base64.encode(creds.authSecret),
          'kdfSalt': base64.encode(salt),
          'iterations': SyncCrypto.defaultIterations,
          'wrappedKey': await SyncCrypto.seal(creds.keyEncryptionKey, key, SyncCrypto.keyAad),
        });
      }, sync: false);
}
