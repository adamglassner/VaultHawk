// The phone's encryption must match VaultHawk for Windows and VaultHawk Server exactly. These are the same reference
// vectors the server's tests check (server/test-vectors.json; the box was made with a separate implementation).
import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:vaulthawk/crypto.dart';

void main() {
  final v = jsonDecode(File('../server/test-vectors.json').readAsStringSync()) as Map<String, dynamic>;
  List<int> b(String k) => base64.decode(v[k] as String);

  test('password → auth secret and key-encryption key', () async {
    final c = await SyncCrypto.fromPassword(v['password'] as String, b('kdfSalt'), v['iterations'] as int);
    expect(c.authSecret, b('authSecret'));
    expect(c.keyEncryptionKey, b('kek'));
    expect(await SyncCrypto.seal(c.keyEncryptionKey, b('dataKey'), SyncCrypto.keyAad, nonce: b('wrapNonce')), v['wrappedKey']);
    expect(await SyncCrypto.open(c.keyEncryptionKey, v['wrappedKey'] as String, SyncCrypto.keyAad), b('dataKey'));
  });

  test('records', () async {
    expect(await SyncCrypto.seal(b('dataKey'), utf8.encode(v['record'] as String), SyncCrypto.recordAad('items', 'abc'), nonce: b('recordNonce')), v['recordPayload']);
    expect(utf8.decode(await SyncCrypto.open(b('dataKey'), v['recordPayload'] as String, SyncCrypto.recordAad('items', 'abc'))), v['record']);
    // Bound to its record: another id doesn't open it
    expect(() => SyncCrypto.open(b('dataKey'), v['recordPayload'] as String, SyncCrypto.recordAad('items', 'abd')), throwsA(anything));
  });

  test('recovery keys', () async {
    final r = await SyncCrypto.fromRecoveryKey(b('recoveryKeyBytes'));
    expect(r.authSecret, b('recoveryAuth'));
    expect(r.keyEncryptionKey, b('recoveryKek'));
    expect(SyncCrypto.formatRecoveryKey(b('recoveryKeyBytes')), v['recoveryKeyText']);
    expect(SyncCrypto.parseRecoveryKey((v['recoveryKeyText'] as String).toLowerCase().replaceAll('-', ' ')), b('recoveryKeyBytes'));
  });

  test('box (sealed to a public key) opens the reference and round-trips', () async {
    final box = v['box'] as Map<String, dynamic>;
    final priv = base64.decode(box['privateKey'] as String);
    expect(await Box.open(priv, box['sealed'] as String, box['aad'] as String), base64.decode(box['plaintext'] as String));
    final again = await Box.seal(box['publicKey'] as String, [1, 2, 3], 'x');
    expect(await Box.open(priv, again, 'x'), [1, 2, 3]);
    expect(() => Box.open(priv, again, 'y'), throwsA(anything));

    // A key pair made here works the same way, and its PKCS#8 has the usual shape (.NET imports it)
    final (pub, mine) = Box.newKeyPair();
    expect(base64.decode(pub).length, 91);
    expect(mine.length, 138);
    expect(await Box.open(mine, await Box.seal(pub, utf8.encode('hello'), 'vh-share-key-v1:s1'), 'vh-share-key-v1:s1'), utf8.encode('hello'));
  });

  test('send access secret and base64url', () async {
    final s = v['sendAccess'] as Map<String, dynamic>;
    expect(await SendCrypto.accessSecret(s['password'] as String, s['id'] as String), base64.decode(s['secret'] as String));
    final bytes = List.generate(33, (i) => i * 7 % 256);
    expect(SendCrypto.fromBase64Url(SendCrypto.base64Url(bytes)), bytes);
    expect(SendCrypto.base64Url(bytes).contains(RegExp(r'[+/=]')), isFalse);
  });
}
