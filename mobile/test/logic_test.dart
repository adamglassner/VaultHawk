import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:vaulthawk/crypto.dart';
import 'package:vaulthawk/models.dart';
import 'package:vaulthawk/passwords.dart';
import 'package:vaulthawk/sample.dart';

void main() {
  test('items written by VaultHawk for Windows round-trip without losing anything', () {
    const json = '{"Id":"0f1e","Kind":"Login","Title":"Northwind Mail","Subtitle":"alex","Color":"#2F6BDB","Folder":"Work",'
        '"Collection":"My vault","Favorite":true,"Website":"https://mail.example","Username":"alex","Password":"t7#Qm2v!Rk9pL@x4Wz",'
        '"Passkeys":[{"CredentialId":"abc","RpId":"mail.example","RpName":"Mail","UserHandle":"dQ","UserName":"alex","DisplayName":"Alex","PrivateKey":"MIG","Created":"2026-12-01T10:00:00-05:00"}],'
        '"Fields":[{"Label":"Recovery codes","Value":"1234","Secret":true,"Monospace":true}],"Notes":"hi","Tags":["x"],"PasswordHistory":[],'
        '"Created":"2026-11-30T09:15:42.1234567-05:00","Modified":"2026-12-04T22:47:04.1074601-05:00","LastUsed":"2026-12-04T22:47:04.1074601-05:00","Deleted":null,"SomethingNew":42}';
    final item = VaultItem(Map<String, dynamic>.from(jsonDecode(json) as Map));
    expect(item.kind, ItemKind.login);
    expect(item.passkeyCount, 1);
    expect(item.fields.single.secret, isTrue);
    expect(item.modified.toUtc(), DateTime.utc(2026, 12, 5, 3, 47, 4, 107, 460));
    expect(item.inTrash, isFalse);
    final copy = item.clone()
      ..title = 'Northwind'
      ..touch(previousPassword: 'old-password-1');
    final back = jsonDecode(jsonEncode(copy.raw)) as Map<String, dynamic>;
    expect(back['SomethingNew'], 42);
    expect(back['Passkeys'], hasLength(1));
    expect(back['Tags'], ['x']);
    expect((back['PasswordHistory'] as List).single['Password'], 'old-password-1');
    expect(item.title, 'Northwind Mail', reason: 'clone is deep');
  });

  test('dates are written with the local offset and milliseconds', () {
    final t = DateTime(2026, 12, 15, 14, 7, 3, 123);
    final s = isoDate(t);
    expect(s, startsWith('2026-12-15T14:07:03.123'));
    expect(parseDate(s)!.millisecondsSinceEpoch, t.millisecondsSinceEpoch);
    expect(clockTime(DateTime(2026, 1, 1, 14, 8)), '2:08 PM');
    expect(clockTime(DateTime(2026, 1, 1, 0, 5)), '12:05 AM');
  });

  test('subtitles and colors match Windows', () {
    final card = VaultItem.create(ItemKind.card)..title = 'Visa';
    card.fields = [for (final f in card.fields) f.label == 'Number' ? (f..value = '4111 1111 1111 4821') : f];
    expect(card.makeSubtitle(), '•••• 4821');
    expect(Kinds.colorFor('Northwind Mail'), isIn(Kinds.palette));
    expect(Kinds.colorFor('abc'), Kinds.colorFor('ABC'));
  });

  test('one-time codes (RFC 6238)', () async {
    final key = utf8.encode('12345678901234567890');
    expect(await Totp.code(key, 59), '287082');
    expect(await Totp.code(key, 1111111109), '081804');
    expect(Totp.normalize('otpauth://totp/Mail:alex?secret=jbsw%20y3dp%20ehpk3pxp&issuer=Mail'), 'JBSWY3DPEHPK3PXP');
    expect(() => Totp.normalize('not a key!'), throwsFormatException);
    expect(Base32.decode(Base32.encode(key)), key);
  });

  test('generator and strength', () {
    final o = GeneratorOptions()..length = 24;
    final p = PasswordGenerator.generate(o);
    expect(p.length, 24);
    expect(p, matches(RegExp(r'[A-Z]')));
    expect(p, matches(RegExp(r'[0-9]')));
    expect(Strength.rate(p).score, greaterThanOrEqualTo(3));
    o.mode = GeneratorMode.passphrase;
    expect(PasswordGenerator.generate(o).split('-'), hasLength(5));
    o.mode = GeneratorMode.pin;
    expect(PasswordGenerator.generate(o), matches(RegExp(r'^\d{6}$')));
    expect(Wordlist.words, hasLength(551));
    expect(Strength.rate('password123').score, lessThanOrEqualTo(1));
    expect(Strength.rate('Pinecrest2019!').score, lessThanOrEqualTo(1));
  });

  test('security report on the sample vault', () {
    final r = SecurityReport(sampleItems());
    expect(r.reused, hasLength(2)); // Streamly and Cedar Hardware share a password
    expect(r.weak.map((i) => i.title), contains('Streamly'));
    expect(r.old.map((i) => i.title), contains('Streamly'));
    expect(r.score, inInclusiveRange(1, 99));
    expect(r.issues(r.weak.first), isNotEmpty);
  });
}
