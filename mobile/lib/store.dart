import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

import 'crypto.dart';
import 'models.dart';

/// Where the data key is kept when fingerprint/face unlock is on (Android Keystore through flutter_secure_storage).
abstract class KeyStore {
  Future<String?> read(String key);
  Future<void> write(String key, String value);
  Future<void> delete(String key);
}

class SecureKeyStore implements KeyStore {
  static const _s = FlutterSecureStorage(aOptions: AndroidOptions(encryptedSharedPreferences: true));
  @override
  Future<String?> read(String key) async {
    try {
      return await _s.read(key: key);
    } catch (_) {
      return null;
    }
  }

  @override
  Future<void> write(String key, String value) => _s.write(key: key, value: value);
  @override
  Future<void> delete(String key) async {
    try {
      await _s.delete(key: key);
    } catch (_) {}
  }
}

class MemoryKeyStore implements KeyStore {
  final _m = <String, String>{};
  @override
  Future<String?> read(String key) async => _m[key];
  @override
  Future<void> write(String key, String value) async => _m[key] = value;
  @override
  Future<void> delete(String key) async => _m.remove(key);
}

/// Settings that aren't secret (kept in settings.json).
class Settings {
  String theme = 'system'; // system, light, dark
  int autoLockMinutes = 5; // 0 = when you leave the app, -1 = never
  int clipboardSeconds = 30; // 0 = never clear
  bool biometrics = false;

  Map<String, dynamic> toJson() => {'theme': theme, 'autoLockMinutes': autoLockMinutes, 'clipboardSeconds': clipboardSeconds, 'biometrics': biometrics};

  void load(Map<String, dynamic> j) {
    theme = '${j['theme'] ?? theme}';
    autoLockMinutes = (j['autoLockMinutes'] as num?)?.toInt() ?? autoLockMinutes;
    clipboardSeconds = (j['clipboardSeconds'] as num?)?.toInt() ?? clipboardSeconds;
    biometrics = j['biometrics'] == true;
  }
}

/// The account this phone is signed in to, and what's needed to open the vault with the account password. Not
/// secret: the wrapped key only opens with the password (saved in account.json).
class Account {
  Account({required this.server, required this.username, required this.kdfSalt, required this.iterations, required this.wrappedKey});
  String server;
  String username;
  String kdfSalt;
  int iterations;
  String wrappedKey;

  Map<String, dynamic> toJson() => {'server': server, 'username': username, 'kdfSalt': kdfSalt, 'iterations': iterations, 'wrappedKey': wrappedKey};

  static Account? fromJson(Object? j) {
    if (j is! Map) return null;
    return Account(
      server: '${j['server']}',
      username: '${j['username']}',
      kdfSalt: '${j['kdfSalt']}',
      iterations: (j['iterations'] as num).toInt(),
      wrappedKey: '${j['wrappedKey']}',
    );
  }
}

/// Where sync is up to for one place (your own vault, or a shared collection).
class PlaceState {
  int lastSeq = 0;
  Map<String, int> known = {};

  Map<String, dynamic> toJson() => {'lastSeq': lastSeq, 'known': known};
  void load(Object? j) {
    if (j is! Map) return;
    lastSeq = (j['lastSeq'] as num?)?.toInt() ?? 0;
    known = {for (final e in (j['known'] as Map? ?? {}).entries) '${e.key}': (e.value as num).toInt()};
  }
}

class ShareState extends PlaceState {
  String name = '', owner = '', role = 'viewer', key = '';
  List<(String, String)> members = [];

  bool get canEdit => role == 'owner' || role == 'manager' || role == 'editor';
  bool get canManage => role == 'owner' || role == 'manager';

  @override
  Map<String, dynamic> toJson() => {
        ...super.toJson(),
        'name': name,
        'owner': owner,
        'role': role,
        'key': key,
        'members': [for (final m in members) {'username': m.$1, 'role': m.$2}],
      };

  @override
  void load(Object? j) {
    super.load(j);
    if (j is! Map) return;
    name = '${j['name'] ?? ''}';
    owner = '${j['owner'] ?? ''}';
    role = '${j['role'] ?? 'viewer'}';
    key = '${j['key'] ?? ''}';
    members = [for (final m in (j['members'] as List? ?? [])) ('${(m as Map)['username']}', '${m['role']}')];
  }
}

/// Everything secret, kept encrypted with the data key in vault.bin: the items, the session token, the sharing key
/// pair and where sync is up to.
class VaultData {
  final items = <String, VaultItem>{};
  String token = '';
  String publicKey = '';
  String privateKey = '';
  final personal = PlaceState();
  final shares = <String, ShareState>{};
  DateTime? lastSync;
  String? lastError;
  bool needsSignIn = false;

  Map<String, dynamic> toJson() => {
        'items': [for (final i in items.values) i.raw],
        'token': token,
        'publicKey': publicKey,
        'privateKey': privateKey,
        'personal': personal.toJson(),
        'shares': {for (final e in shares.entries) e.key: e.value.toJson()},
        'lastSync': lastSync?.toIso8601String(),
        'lastError': lastError,
        'needsSignIn': needsSignIn,
      };

  static VaultData fromJson(Map<String, dynamic> j) {
    final d = VaultData();
    for (final r in (j['items'] as List? ?? [])) {
      final item = VaultItem(Map<String, dynamic>.from(r as Map));
      d.items[item.id] = item;
    }
    d.token = '${j['token'] ?? ''}';
    d.publicKey = '${j['publicKey'] ?? ''}';
    d.privateKey = '${j['privateKey'] ?? ''}';
    d.personal.load(j['personal']);
    for (final e in (j['shares'] as Map? ?? {}).entries) {
      d.shares['${e.key}'] = ShareState()..load(e.value);
    }
    d.lastSync = j['lastSync'] is String ? DateTime.tryParse(j['lastSync'] as String) : null;
    d.lastError = j['lastError'] as String?;
    d.needsSignIn = j['needsSignIn'] == true;
    return d;
  }
}

/// The phone's copy of the vault. [dir] null keeps everything in memory (tests, the sample vault).
class Store {
  Store(this.dir, this.keys);
  Store.memory() : dir = null, keys = MemoryKeyStore();

  final Directory? dir;
  final KeyStore keys;
  final settings = Settings();
  Account? account;
  VaultData? data;
  Uint8List? dataKey;

  static const _cacheAad = 'vh-phone-vault-v1';
  static const biometricKey = 'vaulthawk.dataKey';

  bool get isUnlocked => data != null && dataKey != null;

  File? _file(String name) => dir == null ? null : File('${dir!.path}/$name');

  Future<void> load() async {
    final s = _file('settings.json');
    if (s != null && await s.exists()) {
      try {
        settings.load(Map<String, dynamic>.from(jsonDecode(await s.readAsString()) as Map));
      } catch (_) {}
    }
    final a = _file('account.json');
    if (a != null && await a.exists()) {
      try {
        account = Account.fromJson(jsonDecode(await a.readAsString()));
      } catch (_) {}
    }
  }

  Future<void> saveSettings() async => _write('settings.json', utf8.encode(jsonEncode(settings.toJson())));

  Future<void> saveAccount() async {
    if (account == null) {
      final f = _file('account.json');
      if (f != null && await f.exists()) await f.delete();
    } else {
      await _write('account.json', utf8.encode(jsonEncode(account!.toJson())));
    }
  }

  /// Opens vault.bin with the data key (a fresh, empty vault when there isn't one yet).
  Future<void> openWith(Uint8List key) async {
    final f = _file('vault.bin');
    if (f != null && await f.exists()) {
      final plain = await SyncCrypto.openBytes(key, await f.readAsBytes(), _cacheAad);
      data = VaultData.fromJson(Map<String, dynamic>.from(jsonDecode(utf8.decode(plain)) as Map));
    } else {
      data ??= VaultData();
    }
    dataKey = key;
  }

  Future<void> save() async {
    if (data == null || dataKey == null || dir == null) return;
    final sealed = await SyncCrypto.sealBytes(dataKey!, utf8.encode(jsonEncode(data!.toJson())), _cacheAad);
    await _write('vault.bin', sealed);
  }

  void lock() {
    data = null;
    dataKey = null;
  }

  /// Signing out: everything on the phone goes.
  Future<void> wipe() async {
    lock();
    account = null;
    for (final n in ['vault.bin', 'account.json']) {
      final f = _file(n);
      if (f != null && await f.exists()) await f.delete();
    }
    await keys.delete(biometricKey);
    settings.biometrics = false;
    await saveSettings();
  }

  Future<void> _write(String name, List<int> bytes) async {
    final f = _file(name);
    if (f == null) return;
    await f.parent.create(recursive: true);
    final tmp = File('${f.path}.tmp');
    await tmp.writeAsBytes(bytes, flush: true);
    await tmp.rename(f.path);
  }
}
