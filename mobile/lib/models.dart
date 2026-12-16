import 'dart:math';

import 'package:flutter/material.dart';

/// The kinds of item, the same as VaultHawk for Windows (stored as "Login", "Card"… in the item JSON).
enum ItemKind { login, card, identity, note, sshKey, wifi, license, bank }

class KindInfo {
  const KindInfo(this.kind, this.json, this.name, this.plural, this.icon);
  final ItemKind kind;
  final String json;
  final String name;
  final String plural;
  final IconData icon;
}

class Kinds {
  static const all = [
    KindInfo(ItemKind.login, 'Login', 'Login', 'Logins', Icons.language_rounded),
    KindInfo(ItemKind.card, 'Card', 'Payment card', 'Payment cards', Icons.credit_card_rounded),
    KindInfo(ItemKind.identity, 'Identity', 'Identity', 'Identities', Icons.badge_outlined),
    KindInfo(ItemKind.note, 'Note', 'Secure note', 'Secure notes', Icons.sticky_note_2_outlined),
    KindInfo(ItemKind.sshKey, 'SshKey', 'SSH key', 'SSH keys', Icons.terminal_rounded),
    KindInfo(ItemKind.wifi, 'Wifi', 'Wi-Fi network', 'Wi-Fi networks', Icons.wifi_rounded),
    KindInfo(ItemKind.license, 'License', 'Software license', 'Software licenses', Icons.receipt_long_outlined),
    KindInfo(ItemKind.bank, 'Bank', 'Bank account', 'Bank accounts', Icons.account_balance_outlined),
  ];

  static KindInfo of(ItemKind k) => all.firstWhere((i) => i.kind == k);
  static ItemKind parse(Object? json) => all.firstWhere((i) => i.json == json, orElse: () => all.first).kind;

  /// The fields a new item starts with (logins keep username, password, website and code on the item itself).
  static List<Field> template(ItemKind kind) => switch (kind) {
        ItemKind.card => [
            Field('Cardholder', ''),
            Field('Number', '', secret: true, monospace: true),
            Field('Expires', ''),
            Field('Security code', '', secret: true, monospace: true),
            Field('PIN', '', secret: true, monospace: true),
          ],
        ItemKind.identity => [Field('Full name', ''), Field('Email', ''), Field('Phone', ''), Field('Address', ''), Field('Birthday', '')],
        ItemKind.sshKey => [
            Field('Public key', '', monospace: true),
            Field('Private key', '', secret: true, monospace: true),
            Field('Fingerprint', '', monospace: true),
            Field('Host', ''),
          ],
        ItemKind.wifi => [Field('Network name', ''), Field('Password', '', secret: true, monospace: true), Field('Security', 'WPA3 Personal')],
        ItemKind.license => [Field('License key', '', secret: true, monospace: true), Field('Registered to', ''), Field('Purchased', ''), Field('Seats', '')],
        ItemKind.bank => [
            Field('Account holder', ''),
            Field('Routing number', '', monospace: true),
            Field('Account number', '', secret: true, monospace: true),
            Field('Type', 'Checking'),
          ],
        _ => [],
      };

  static const palette = ['#0B7C86', '#2F6BDB', '#1A7F52', '#8A3FD1', '#D2561F', '#C23B3B', '#E3A21A', '#24292F', '#6D4AA8', '#5B6770'];

  /// Same as Windows: the same title always gets the same tile color.
  static String colorFor(String title) {
    var h = 17;
    for (final c in title.toLowerCase().codeUnits) {
      h = (h * 31 + c) & 0xFFFFFFFF;
    }
    return palette[h % palette.length];
  }
}

class Field {
  Field(this.label, this.value, {this.secret = false, this.monospace = false});
  String label;
  String value;
  bool secret;
  bool monospace;

  bool get multiline => value.contains('\n') || label == 'Private key' || label == 'Public key' || label == 'Codes';

  factory Field.fromJson(Map<String, dynamic> j) =>
      Field('${j['Label'] ?? ''}', '${j['Value'] ?? ''}', secret: j['Secret'] == true, monospace: j['Monospace'] == true);

  Map<String, dynamic> toJson() => {'Label': label, 'Value': value, 'Secret': secret, 'Monospace': monospace};

  Field copy() => Field(label, value, secret: secret, monospace: monospace);
}

/// One vault item. Kept as the JSON the Windows app writes (PascalCase), so anything this app doesn't show yet —
/// passkeys, tags, newer fields — goes back to the server untouched.
class VaultItem {
  VaultItem(this.raw);

  factory VaultItem.create(ItemKind kind) {
    final now = DateTime.now();
    final id = List.generate(16, (_) => Random.secure().nextInt(256).toRadixString(16).padLeft(2, '0')).join();
    return VaultItem({
      'Id': id,
      'Kind': Kinds.of(kind).json,
      'Title': '',
      'Subtitle': '',
      'Color': '#0B7C86',
      'Folder': 'Personal',
      'Collection': 'My vault',
      'Favorite': false,
      'Passkeys': <dynamic>[],
      'Fields': [for (final f in Kinds.template(kind)) f.toJson()],
      'Notes': '',
      'Tags': <dynamic>[],
      'PasswordHistory': <dynamic>[],
      'Created': isoDate(now),
      'Modified': isoDate(now),
      'LastUsed': isoDate(now),
    });
  }

  final Map<String, dynamic> raw;

  String get id => '${raw['Id']}';
  ItemKind get kind => Kinds.parse(raw['Kind']);
  KindInfo get kindInfo => Kinds.of(kind);

  String get title => _s('Title');
  set title(String v) => raw['Title'] = v;
  String get subtitle => _s('Subtitle');
  String get color => _s('Color').isEmpty ? '#0B7C86' : _s('Color');
  String get folder => _s('Folder');
  set folder(String v) => raw['Folder'] = v;
  String get collection => _s('Collection').isEmpty ? 'My vault' : _s('Collection');
  set collection(String v) => raw['Collection'] = v;
  String? get shareId => raw['ShareId'] as String?;
  set shareId(String? v) => v == null ? raw.remove('ShareId') : raw['ShareId'] = v;
  bool get favorite => raw['Favorite'] == true;
  set favorite(bool v) => raw['Favorite'] = v;

  String? get website => _n('Website');
  set website(String? v) => _set('Website', v);
  String? get username => _n('Username');
  set username(String? v) => _set('Username', v);
  String? get password => _n('Password');
  set password(String? v) => _set('Password', v);
  String? get totpSecret => _n('TotpSecret');
  set totpSecret(String? v) => _set('TotpSecret', v);
  String get notes => _s('Notes');
  set notes(String v) => raw['Notes'] = v;

  List<Field> get fields => [for (final f in (raw['Fields'] as List? ?? const [])) Field.fromJson(Map<String, dynamic>.from(f as Map))];
  set fields(List<Field> v) => raw['Fields'] = [for (final f in v) f.toJson()];

  int get passkeyCount => (raw['Passkeys'] as List? ?? const []).length;
  List<Map<String, dynamic>> get passwordHistory =>
      [for (final h in (raw['PasswordHistory'] as List? ?? const [])) Map<String, dynamic>.from(h as Map)];

  DateTime get created => parseDate(raw['Created']) ?? DateTime.now();
  DateTime get modified => parseDate(raw['Modified']) ?? DateTime.fromMillisecondsSinceEpoch(0);
  set modified(DateTime v) => raw['Modified'] = isoDate(v);
  DateTime? get passwordChanged => parseDate(raw['PasswordChanged']);
  DateTime? get deleted => parseDate(raw['Deleted']);
  set deleted(DateTime? v) => v == null ? raw['Deleted'] = null : raw['Deleted'] = isoDate(v);
  bool get inTrash => deleted != null;

  int get modifiedMs => modified.millisecondsSinceEpoch;

  /// A login's password or a Wi-Fi passphrase (what the security checks look at).
  String? get secret {
    final p = password;
    if (p != null && p.isNotEmpty) return p;
    for (final f in fields) {
      if (f.label == 'Password' && f.value.isNotEmpty) return f.value;
    }
    return null;
  }

  String get monogram {
    final words = title.split(RegExp(r'[ .\-]')).where((w) => w.isNotEmpty).toList();
    if (words.isEmpty) return '?';
    return (words.length == 1 ? words[0][0] : words[0][0] + words[1][0]).toUpperCase();
  }

  String field(String label) => fields.where((f) => f.label == label).map((f) => f.value.trim()).firstOrNull ?? '';

  /// The line under the title, worked out the same way as on Windows.
  String makeSubtitle() {
    String last4(String s) {
      final d = s.replaceAll(RegExp(r'\D'), '');
      return d.length >= 4 ? '•••• ${d.substring(d.length - 4)}' : '';
    }

    var sub = switch (kind) {
      ItemKind.login => username ?? '',
      ItemKind.card => last4(field('Number')),
      ItemKind.identity => field('Email').isNotEmpty ? field('Email') : field('Full name'),
      ItemKind.note => notes.split('\n').first.trim(),
      ItemKind.sshKey => field('Host'),
      ItemKind.wifi => field('Network name'),
      ItemKind.license => field('Registered to'),
      ItemKind.bank => last4(field('Account number')).isNotEmpty ? '${field('Type')} ${last4(field('Account number'))}'.trim() : field('Type'),
    };
    if (sub.length > 60) sub = '${sub.substring(0, 60)}…';
    return sub.isNotEmpty ? sub : kindInfo.name;
  }

  /// Call after editing: subtitle, color for new items, modified time and password history.
  void touch({String? previousPassword, bool isNew = false}) {
    raw['Subtitle'] = makeSubtitle();
    if (isNew || _s('Color').isEmpty) raw['Color'] = Kinds.colorFor(title);
    final now = DateTime.now();
    if (previousPassword != null && previousPassword.isNotEmpty && previousPassword != (password ?? '')) {
      final history = passwordHistory..insert(0, {'Password': previousPassword, 'Replaced': isoDate(now)});
      raw['PasswordHistory'] = history.take(10).toList();
      raw['PasswordChanged'] = isoDate(now);
    }
    modified = now;
  }

  bool matches(String query) {
    final q = query.trim().toLowerCase();
    if (q.isEmpty) return true;
    bool has(String? s) => s != null && s.toLowerCase().contains(q);
    return has(title) || has(subtitle) || has(website) || has(username) || has(folder) || has(notes) || fields.any((f) => !f.secret && has(f.value));
  }

  VaultItem clone() => VaultItem(deepCopy(raw) as Map<String, dynamic>);

  String _s(String k) => raw[k] == null ? '' : '${raw[k]}';
  String? _n(String k) => raw[k] as String?;
  void _set(String k, String? v) => (v == null || v.isEmpty) ? raw[k] = null : raw[k] = v;
}

Object? deepCopy(Object? v) {
  if (v is Map) return <String, dynamic>{for (final e in v.entries) '${e.key}': deepCopy(e.value)};
  if (v is List) return [for (final x in v) deepCopy(x)];
  return v;
}

/// ISO 8601 with the local offset and milliseconds, like .NET writes local times: 2026-12-15T14:07:00.123-05:00
String isoDate(DateTime d) {
  final l = d.toLocal();
  final o = l.timeZoneOffset;
  String two(int n) => n.toString().padLeft(2, '0');
  final sign = o.isNegative ? '-' : '+';
  final oh = two(o.inMinutes.abs() ~/ 60), om = two(o.inMinutes.abs() % 60);
  return '${l.year.toString().padLeft(4, '0')}-${two(l.month)}-${two(l.day)}T${two(l.hour)}:${two(l.minute)}:${two(l.second)}.'
      '${l.millisecond.toString().padLeft(3, '0')}$sign$oh:$om';
}

DateTime? parseDate(Object? v) {
  if (v is! String || v.isEmpty) return null;
  // .NET writes up to 7 fractional digits; Dart reads up to 6.
  final fixed = v.replaceFirstMapped(RegExp(r'(\.\d{6})\d+'), (m) => m[1]!);
  return DateTime.tryParse(fixed)?.toLocal();
}

Color hexColor(String hex) {
  final h = hex.replaceAll('#', '');
  return Color(int.tryParse(h.length == 6 ? 'FF$h' : h, radix: 16) ?? 0xFF0B7C86);
}

/// "Today", "3 days ago", "Mar 2024"
String ago(DateTime t) {
  final today = DateTime.now();
  final days = DateTime(today.year, today.month, today.day).difference(DateTime(t.year, t.month, t.day)).inDays;
  if (days < 1) return 'Today';
  if (days < 2) return 'Yesterday';
  if (days < 7) return '$days days ago';
  if (days < 30) return '${days ~/ 7} week${days ~/ 7 == 1 ? '' : 's'} ago';
  if (days < 365) return '${days ~/ 30} month${days ~/ 30 == 1 ? '' : 's'} ago';
  return '${_months[t.month - 1]} ${t.year}';
}

const _months = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'];

/// "Dec 15, 2026 at 2:07 PM"
String fullDate(DateTime t) {
  final h = t.hour % 12 == 0 ? 12 : t.hour % 12;
  return '${_months[t.month - 1]} ${t.day}, ${t.year} at $h:${t.minute.toString().padLeft(2, '0')} ${t.hour < 12 ? 'AM' : 'PM'}';
}

/// "2:07 PM"
String clockTime(DateTime t) {
  final h = t.hour % 12 == 0 ? 12 : t.hour % 12;
  return '$h:${t.minute.toString().padLeft(2, '0')} ${t.hour < 12 ? 'AM' : 'PM'}';
}
