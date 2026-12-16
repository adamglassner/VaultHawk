import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:local_auth/local_auth.dart';

import 'api.dart';
import 'crypto.dart';
import 'models.dart';
import 'sample.dart';
import 'store.dart';
import 'sync.dart';

enum Phase { welcome, locked, unlocked }

/// Fingerprint or face unlock (local_auth).
class Biometrics {
  static final _auth = LocalAuthentication();
  static bool Function()? fakeAvailable; // tests

  static Future<String?> available() async {
    if (fakeAvailable != null) return fakeAvailable!() ? 'Fingerprint' : null;
    try {
      if (!await _auth.isDeviceSupported() || !await _auth.canCheckBiometrics) return null;
      final types = await _auth.getAvailableBiometrics();
      if (types.isEmpty) return null;
      if (types.contains(BiometricType.face) && !types.contains(BiometricType.fingerprint)) return 'Face unlock';
      if (types.contains(BiometricType.fingerprint) && !types.contains(BiometricType.face)) return 'Fingerprint';
      return 'Fingerprint or face';
    } catch (_) {
      return null;
    }
  }

  static Future<bool> verify(String reason) async {
    try {
      return await _auth.authenticate(localizedReason: reason, biometricOnly: true, persistAcrossBackgrounding: true);
    } catch (_) {
      return false;
    }
  }
}

/// The whole app's state: which screen (welcome, locked, unlocked), the vault, sync and auto-lock.
class AppState extends ChangeNotifier with WidgetsBindingObserver {
  AppState(this.store, {required this.appVersion, SyncEngine? sync}) {
    this.sync = sync ?? SyncEngine(store, appVersion: appVersion);
    this.sync.onChanged = notifyListeners;
  }

  final Store store;
  final String appVersion;
  late final SyncEngine sync;
  bool sample = false;
  String? biometricName;
  DateTime? _leftAt;
  Timer? _soon, _every;

  Phase get phase => store.isUnlocked ? Phase.unlocked : (store.account != null ? Phase.locked : Phase.welcome);
  Settings get settings => store.settings;
  VaultData? get data => store.data;
  bool get signedIn => store.account != null && !sample;

  ThemeMode get themeMode => switch (settings.theme) { 'light' => ThemeMode.light, 'dark' => ThemeMode.dark, _ => ThemeMode.system };

  Future<void> start() async {
    await store.load();
    biometricName = await Biometrics.available();
    if (biometricName == null && settings.biometrics) {
      settings.biometrics = false;
      await store.saveSettings();
    }
    notifyListeners();
  }

  // ----- Items -----

  List<VaultItem> get items {
    final list = (data?.items.values ?? const <VaultItem>[]).where((i) => !i.inTrash).toList();
    list.sort((a, b) => a.title.toLowerCase().compareTo(b.title.toLowerCase()));
    return list;
  }

  List<VaultItem> get trash {
    final list = (data?.items.values ?? const <VaultItem>[]).where((i) => i.inTrash).toList();
    list.sort((a, b) => b.deleted!.compareTo(a.deleted!));
    return list;
  }

  VaultItem? find(String id) => data?.items[id];

  /// Can this item be changed here? (Not in a collection you can only view.)
  bool canEdit(VaultItem item) => item.shareId == null || (data?.shares[item.shareId]?.canEdit ?? true);

  ShareState? share(String? id) => id == null ? null : data?.shares[id];

  Future<void> upsert(VaultItem item) async {
    data!.items[item.id] = item;
    await _changed();
  }

  Future<void> toggleFavorite(VaultItem item) async {
    item
      ..favorite = !item.favorite
      ..modified = DateTime.now();
    await _changed();
  }

  Future<void> moveToTrash(VaultItem item) async {
    item
      ..deleted = DateTime.now()
      ..modified = DateTime.now();
    await _changed();
  }

  Future<void> restore(VaultItem item) async {
    item
      ..deleted = null
      ..modified = DateTime.now();
    await _changed();
  }

  Future<void> deleteForever(VaultItem item) async {
    data!.items.remove(item.id);
    await _changed();
  }

  Future<void> emptyTrash() async {
    data!.items.removeWhere((_, i) => i.inTrash);
    await _changed();
  }

  /// Moves an item into a shared collection, or back into your own vault (null).
  Future<void> moveToShare(VaultItem item, String? shareId) async {
    final copy = item.clone()
      ..shareId = shareId
      ..collection = share(shareId)?.name ?? 'My vault'
      ..modified = SyncEngine.later(item.modified);
    await upsert(copy);
  }

  Future<void> _changed() async {
    notifyListeners();
    if (sample) return;
    await store.save();
    if (signedIn) {
      _soon?.cancel();
      _soon = Timer(const Duration(seconds: 3), () => sync.syncNow());
    }
  }

  // ----- Signing in and unlocking -----

  /// Signing in (or creating an account, or using a recovery key) leaves the vault unlocked.
  Future<void> signedInWith(SignInResult r) async {
    sample = false;
    await store.wipe();
    store.account = r.account;
    await store.saveAccount();
    store.data = r.data;
    store.dataKey = r.dataKey;
    await store.save();
    await _afterUnlock();
  }

  /// The account password opens the wrapped data key saved on the phone (no server needed).
  Future<String?> unlockWithPassword(String password) async {
    final a = store.account;
    if (a == null) return 'Sign in first.';
    try {
      final creds = await SyncCrypto.fromPassword(password, base64.decode(a.kdfSalt), a.iterations);
      final key = await SyncCrypto.open(creds.keyEncryptionKey, a.wrappedKey, SyncCrypto.keyAad);
      await store.openWith(key);
    } catch (_) {
      return "That password isn't right.";
    }
    await _afterUnlock();
    return null;
  }

  Future<String?> unlockWithBiometrics() async {
    if (!settings.biometrics) return null;
    if (!await Biometrics.verify('Unlock VaultHawk')) return null;
    final saved = await store.keys.read(Store.biometricKey);
    if (saved == null) return 'Fingerprint unlock was turned off. Use your account password.';
    try {
      await store.openWith(Uint8List.fromList(base64.decode(saved)));
    } catch (_) {
      return "Your vault couldn't be opened. Use your account password.";
    }
    await _afterUnlock();
    return null;
  }

  Future<void> setBiometrics(bool on) async {
    if (on) {
      if (!await Biometrics.verify('Turn on fingerprint unlock')) return;
      await store.keys.write(Store.biometricKey, base64.encode(store.dataKey!));
    } else {
      await store.keys.delete(Store.biometricKey);
    }
    settings.biometrics = on;
    await store.saveSettings();
    notifyListeners();
  }

  Future<void> _afterUnlock() async {
    notifyListeners();
    _every?.cancel();
    _every = Timer.periodic(const Duration(minutes: 5), (_) => sync.syncNow());
    unawaited(sync.syncNow());
  }

  void openSample() {
    sample = true;
    store.data = VaultData();
    for (final i in sampleItems()) {
      store.data!.items[i.id] = i;
    }
    store.dataKey = Uint8List(32);
    notifyListeners();
  }

  void lock() {
    _soon?.cancel();
    _every?.cancel();
    if (sample) {
      sample = false;
      store.lock();
    } else if (store.isUnlocked) {
      store.lock();
    }
    Clipboard.setData(const ClipboardData(text: ''));
    notifyListeners();
  }

  /// Signs this phone out: tells the server (when it can) and removes the vault from the phone.
  Future<void> signOut() async {
    if (store.isUnlocked && store.account != null) {
      try {
        final c = Api(store.account!.server, token: store.data!.token);
        await c.logout().timeout(const Duration(seconds: 8));
        c.close();
      } catch (_) {}
    }
    _soon?.cancel();
    _every?.cancel();
    await store.wipe();
    notifyListeners();
  }

  Future<void> saveSettings() async {
    await store.saveSettings();
    notifyListeners();
  }

  // ----- Auto-lock -----

  @override
  void didChangeAppLifecycleState(AppLifecycleState s) {
    if (s == AppLifecycleState.paused || s == AppLifecycleState.hidden) {
      _leftAt ??= DateTime.now();
      if (settings.autoLockMinutes == 0 && phase == Phase.unlocked) lock();
    } else if (s == AppLifecycleState.resumed) {
      final left = _leftAt;
      _leftAt = null;
      if (left != null && phase == Phase.unlocked && settings.autoLockMinutes > 0 && DateTime.now().difference(left).inMinutes >= settings.autoLockMinutes) {
        lock();
      } else if (phase == Phase.unlocked && signedIn) {
        unawaited(sync.syncNow());
      }
    }
  }

  // ----- Clipboard -----

  Timer? _clear;

  /// Copies; secrets are cleared from the clipboard again after the time in Settings.
  Future<void> copy(String text, {bool secret = false}) async {
    await Clipboard.setData(ClipboardData(text: text));
    _clear?.cancel();
    if (secret && settings.clipboardSeconds > 0) {
      _clear = Timer(Duration(seconds: settings.clipboardSeconds), () async {
        final now = await Clipboard.getData('text/plain');
        if (now?.text == text) await Clipboard.setData(const ClipboardData(text: ''));
      });
    }
  }
}
