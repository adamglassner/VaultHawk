import 'models.dart';

/// Made-up items for trying VaultHawk (and for the screenshots). Nothing here is real.
List<VaultItem> sampleItems() {
  final now = DateTime.now();
  VaultItem make(ItemKind kind, String title, void Function(VaultItem i) fill, {int daysOld = 30, bool favorite = false, String folder = 'Personal'}) {
    final i = VaultItem.create(kind)
      ..title = title
      ..favorite = favorite
      ..folder = folder;
    fill(i);
    i.touch(isNew: true);
    i.raw['Created'] = isoDate(now.subtract(Duration(days: daysOld + 20)));
    i.modified = now.subtract(Duration(days: daysOld));
    return i;
  }

  List<Field> set(VaultItem i, Map<String, String> values) {
    final f = i.fields;
    for (final x in f) {
      if (values.containsKey(x.label)) x.value = values[x.label]!;
    }
    return f;
  }

  return [
    make(ItemKind.login, 'Northwind Mail', (i) {
      i
        ..website = 'https://mail.northwind.example'
        ..username = 'alex.rivera@northwind.example'
        ..password = 't7#Qm2v!Rk9pL@x4Wz'
        ..totpSecret = 'JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP';
    }, daysOld: 2, favorite: true),
    make(ItemKind.login, 'Harborline Bank', (i) {
      i
        ..website = 'https://online.harborline.example'
        ..username = 'arivera'
        ..password = 'Gx8!pVt2#mQz7Lw4Yr'
        ..totpSecret = 'KRUGKIDROVUWG2ZAMJZG653OEBTG66BANJ2W24DT';
    }, daysOld: 9, favorite: true, folder: 'Finance'),
    make(ItemKind.login, 'Streamly', (i) {
      i
        ..website = 'https://streamly.example'
        ..username = 'rivera.family'
        ..password = 'Pinecrest2019!';
      i.raw['PasswordChanged'] = isoDate(now.subtract(const Duration(days: 900)));
    }, daysOld: 40),
    make(ItemKind.login, 'Cedar Hardware', (i) {
      i
        ..website = 'https://cedarhardware.example'
        ..username = 'alex.r'
        ..password = 'Pinecrest2019!';
    }, daysOld: 120, folder: 'Shopping'),
    make(ItemKind.login, 'CodeForge', (i) {
      i
        ..website = 'https://codeforge.example'
        ..username = 'arivera-dev'
        ..password = 'Ember-Quartz-Lantern-Harbor-7';
      i.raw['Passkeys'] = [
        {'CredentialId': 'c2FtcGxl', 'RpId': 'codeforge.example', 'RpName': 'CodeForge', 'UserHandle': 'dXNlcg', 'UserName': 'arivera-dev', 'DisplayName': 'Alex Rivera', 'PrivateKey': '', 'Created': isoDate(now)}
      ];
    }, daysOld: 5, folder: 'Work'),
    make(ItemKind.card, 'Harborline Visa', (i) {
      i.fields = set(i, {'Cardholder': 'Alex Rivera', 'Number': '4111 1111 1111 4821', 'Expires': '08/29', 'Security code': '417', 'PIN': '2468'});
    }, daysOld: 60, folder: 'Finance'),
    make(ItemKind.identity, 'Alex Rivera', (i) {
      i.fields = set(i, {'Full name': 'Alex Rivera', 'Email': 'alex.rivera@northwind.example', 'Phone': '(555) 014-2290', 'Address': '42 Maple Lane, Springfield', 'Birthday': 'March 3'});
    }, daysOld: 200),
    make(ItemKind.note, 'Garage door code', (i) => i.notes = 'Keypad: 7319 then ENTER\nThe spare remote is in the kitchen drawer.', daysOld: 14),
    make(ItemKind.wifi, 'Home Wi-Fi', (i) {
      i.fields = set(i, {'Network name': 'Rivera-Home', 'Password': 'tide-pool-harbor-77'});
    }, daysOld: 300, favorite: true),
    make(ItemKind.sshKey, 'Home server', (i) {
      i.fields = set(i, {'Public key': 'ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIGx3c2FtcGxla2V5 alex@laptop', 'Private key': '-----BEGIN OPENSSH PRIVATE KEY-----\n(sample)\n-----END OPENSSH PRIVATE KEY-----', 'Fingerprint': 'SHA256:3p9Xc…', 'Host': 'nas.local'});
    }, daysOld: 75, folder: 'Work'),
    make(ItemKind.license, 'PhotoStudio Pro', (i) {
      i.fields = set(i, {'License key': 'PSP-48Q2-77LM-0K3D', 'Registered to': 'Alex Rivera', 'Purchased': 'Jan 2026', 'Seats': '2'});
    }, daysOld: 330),
    make(ItemKind.bank, 'Harborline Checking', (i) {
      i.fields = set(i, {'Account holder': 'Alex Rivera', 'Routing number': '011000015', 'Account number': '000123456789', 'Type': 'Checking'});
    }, daysOld: 90, folder: 'Finance'),
  ];
}
