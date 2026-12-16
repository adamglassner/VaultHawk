// Sync against a real VaultHawk Server (CI starts one and sets VH_TEST_SERVER and VH_TEST_ADMIN_PASSWORD).
// Two phones for one person, plus a second person, exercise everything the app does with the server.
import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:vaulthawk/api.dart';
import 'package:vaulthawk/crypto.dart';
import 'package:vaulthawk/models.dart';
import 'package:vaulthawk/store.dart';
import 'package:vaulthawk/sync.dart';

void main() {
  final server = Platform.environment['VH_TEST_SERVER'];
  final skip = server == null || server.isEmpty ? 'VH_TEST_SERVER not set' : null;
  final suffix = Random().nextInt(1 << 30).toRadixString(36);
  final alice = 'phalice$suffix', bob = 'phbob$suffix';
  const pw = 'phone-test-password-1';
  late SyncEngine a1, a2, b1;

  Future<SyncEngine> signIn(String user, {bool create = false}) async {
    final r = await Accounts.signIn(server!, user, pw, create: create, appVersion: 'test', iterations: 100000);
    final store = Store.memory()
      ..account = r.account
      ..data = r.data
      ..dataKey = r.dataKey;
    return SyncEngine(store, appVersion: 'test');
  }

  Future<void> ok(SyncEngine e) async => expect(await e.syncNow(), isNull);
  Iterable<VaultItem> items(SyncEngine e) => e.store.data!.items.values;
  VaultItem? named(SyncEngine e, String title) => items(e).where((i) => i.title == title).firstOrNull;
  void edit(SyncEngine e, VaultItem item, void Function(VaultItem) change) {
    final copy = item.clone();
    change(copy);
    copy.modified = SyncEngine.later(item.modified);
    e.store.data!.items[copy.id] = copy;
  }

  setUpAll(() async {
    if (skip != null) return;
    // Open sign-up on the test server (admin panel API, cookie sign-in).
    final base = Api.normalizeUrl(server!);
    final login = await http.post(base.resolve('admin/api/login'),
        headers: {'Content-Type': 'application/json', 'X-VaultHawk': 'admin'},
        body: jsonEncode({'username': Platform.environment['VH_TEST_ADMIN_USER'] ?? 'admin', 'password': Platform.environment['VH_TEST_ADMIN_PASSWORD']}));
    expect(login.statusCode, 200, reason: login.body);
    final cookie = login.headers['set-cookie']!.split(';').first;
    final put = await http.put(base.resolve('admin/api/settings'),
        headers: {'Content-Type': 'application/json', 'X-VaultHawk': 'admin', 'Cookie': cookie}, body: jsonEncode({'openSignup': true}));
    expect(put.statusCode, 200, reason: put.body);
  });

  test('create an account, sync both ways between two phones', () async {
    a1 = await signIn(alice, create: true);
    expect(a1.store.data!.publicKey, isNotEmpty);
    final mail = VaultItem.create(ItemKind.login)
      ..title = 'Northwind Mail'
      ..username = 'alex'
      ..password = 'Up-And-Down-42!'
      ..touch(isNew: true);
    final note = VaultItem.create(ItemKind.note)
      ..title = 'Garage code'
      ..notes = '7319'
      ..touch(isNew: true);
    a1.store.data!.items[mail.id] = mail;
    a1.store.data!.items[note.id] = note;
    await ok(a1);

    a2 = await signIn(alice);
    expect(a2.store.data!.privateKey, a1.store.data!.privateKey, reason: 'the same key pair on every device');
    await ok(a2);
    expect(named(a2, 'Northwind Mail')!.password, 'Up-And-Down-42!');

    edit(a2, named(a2, 'Northwind Mail')!, (i) => i.password = 'Changed-On-Phone-2!');
    a2.store.data!.items.remove(named(a2, 'Garage code')!.id);
    await ok(a2);
    await ok(a1);
    expect(named(a1, 'Northwind Mail')!.password, 'Changed-On-Phone-2!');
    expect(named(a1, 'Garage code'), isNull);
  }, skip: skip, timeout: const Timeout(Duration(minutes: 3)));

  test('items from VaultHawk for Windows (PascalCase, .NET dates) come through', () async {
    final client = Api(server!, token: a1.store.data!.token);
    final now = DateTime.now().millisecondsSinceEpoch;
    const id = 'desktop0001';
    final record = '{"Id":"$id","Kind":"Wifi","Title":"Home Wi-Fi","Subtitle":"Rivera-Home","Color":"#1A7F52","Folder":"Personal","Collection":"My vault",'
        '"Favorite":false,"Passkeys":[],"Fields":[{"Label":"Network name","Value":"Rivera-Home","Secret":false,"Monospace":false},'
        '{"Label":"Password","Value":"tide-pool-77","Secret":true,"Monospace":true}],"Notes":"","Tags":[],"PasswordHistory":[],'
        '"Created":"2026-12-01T10:00:00.1234567-05:00","Modified":"${isoDate(DateTime.fromMillisecondsSinceEpoch(now))}","LastUsed":"2026-12-01T10:00:00-05:00"}';
    await client.push([
      {'collection': 'items', 'id': id, 'modified': now, 'deleted': false, 'payload': await SyncCrypto.seal(a1.dataKey, utf8.encode(record), SyncCrypto.recordAad('items', id))}
    ]);
    client.close();
    await ok(a2);
    final wifi = a2.store.data!.items[id]!;
    expect(wifi.kind, ItemKind.wifi);
    expect(wifi.secret, 'tide-pool-77');
    expect(wifi.modifiedMs, now);
  }, skip: skip);

  test('shared collections: invite, edit both ways, view-only, delete', () async {
    b1 = await signIn(bob, create: true);
    await a1.createShare('Family');
    final shareId = a1.store.data!.shares.keys.single;
    await a1.invite(shareId, bob, 'editor');
    final mail = named(a1, 'Northwind Mail')!;
    edit(a1, mail, (i) => i
      ..shareId = shareId
      ..collection = 'Family');
    await ok(a1);

    await ok(b1);
    final shared = named(b1, 'Northwind Mail')!;
    expect(shared.shareId, shareId);
    expect(shared.collection, 'Family');
    expect(b1.store.data!.shares[shareId]!.role, 'editor');

    edit(b1, shared, (i) => i.password = 'Bob-Changed-It-9!');
    await ok(b1);
    await ok(a1);
    expect(named(a1, 'Northwind Mail')!.password, 'Bob-Changed-It-9!');
    await ok(a2);
    expect(named(a2, 'Northwind Mail')!.shareId, shareId, reason: "alice's other phone sees it in the collection too");

    await a1.changeRole(shareId, bob, 'viewer');
    await ok(b1);
    expect(b1.store.data!.shares[shareId]!.canEdit, isFalse);

    await a1.deleteShare(shareId);
    expect(named(a1, 'Northwind Mail')!.shareId, isNull);
    await ok(b1);
    expect(named(b1, 'Northwind Mail'), isNull, reason: 'bob loses the items');
    await ok(a2);
    expect(named(a2, 'Northwind Mail')!.shareId, isNull, reason: 'back in the personal vault on every device');
  }, skip: skip, timeout: const Timeout(Duration(minutes: 3)));

  test('secure send: a password-protected text send opens like the web page opens it', () async {
    final link = await a1.createSend(name: 'Wi-Fi for guests', text: 'tide-pool-77', lasts: const Duration(days: 1), maxViews: 2, password: 'open-sesame');
    final uri = Uri.parse(link);
    final id = uri.pathSegments.last;
    final key = SendCrypto.fromBase64Url(uri.fragment);
    final anon = Api(server!);
    await expectLater(anon.openSend(id, null), throwsA(isA<ApiException>()));
    final opened = await anon.openSend(id, base64.encode(await SendCrypto.accessSecret('open-sesame', id)));
    anon.close();
    final payload = jsonDecode(utf8.decode(await SyncCrypto.open(key, '${opened['payload']}', SendCrypto.payloadAad(id))));
    expect(payload['text'], 'tide-pool-77');
    final list = await a1.sends();
    expect(list.single.name, 'Wi-Fi for guests');
    expect(list.single.views, 1);
    await a1.deleteSend(id);
    expect(await a1.sends(), isEmpty);
  }, skip: skip);

  test('emergency access: invite, accept, confirm, request, approve, open', () async {
    await a1.inviteEmergency(bob, 'view', 7);
    final g = ((await b1.emergency())['trustedBy'] as List).single as Map;
    await b1.emergencyAction('${g['id']}', 'accept');
    await ok(a1); // alice's phone seals her data key to bob
    expect(((await b1.emergency())['trustedBy'] as List).single['status'], 'confirmed');
    await b1.emergencyAction('${g['id']}', 'request');
    await a1.emergencyAction('${g['id']}', 'approve');
    final (grantor, theirs) = await b1.openEmergencyVault('${g['id']}');
    expect(grantor, alice);
    expect(theirs.map((i) => i.title), containsAll(['Northwind Mail', 'Home Wi-Fi']));
  }, skip: skip, timeout: const Timeout(Duration(minutes: 2)));
}
