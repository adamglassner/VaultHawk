import 'dart:convert';
import 'dart:math';
import 'dart:typed_data';

import 'package:cryptography/cryptography.dart';
import 'package:http/http.dart' as http;

import 'crypto.dart';
import 'models.dart';

/// How strong a password is: 0 (very weak) to 4 (very strong). The same estimate as VaultHawk for Windows.
class Strength {
  const Strength(this.score, this.bits, this.label, this.crackTime);
  final int score;
  final double bits;
  final String label;
  final String crackTime;

  static const _common = [
    'password', '123456', '12345678', 'qwerty', 'letmein', 'welcome', 'admin', 'iloveyou', 'monkey', 'dragon',
    'sunshine', 'princess', 'football', 'baseball', 'master', 'shadow', 'abc123', 'trustno1', 'login', 'passw0rd',
    'summer', 'winter', 'spring', 'autumn', 'flower', 'secret', 'guest', 'hello', 'freedom', 'starwars',
  ];
  static const _runs = ['0123456789', 'abcdefghijklmnopqrstuvwxyz', 'qwertyuiop', 'asdfghjkl', 'zxcvbnm'];

  static double _log2(num x) => log(x) / ln2;

  static Strength rate(String? password) {
    if (password == null || password.isEmpty) return const Strength(0, 0, 'Empty', 'instantly');
    final p = password;
    final lower = p.toLowerCase();
    var pool = 0;
    if (RegExp(r'[a-z]').hasMatch(p)) pool += 26;
    if (RegExp(r'[A-Z]').hasMatch(p)) pool += 26;
    if (RegExp(r'[0-9]').hasMatch(p)) pool += 10;
    if (RegExp(r'[^A-Za-z0-9]').hasMatch(p)) pool += 33;
    var bits = p.length * _log2(max(pool, 2));

    final words = lower.split(RegExp(r'[- _.!#]')).where((w) => w.isNotEmpty).toList();
    final dict = words.where(Wordlist.contains).length;
    if (dict >= 3) bits = min(bits, dict * _log2(Wordlist.words.length) + (words.length - dict) * 10 + 6);
    if (p.length < 16 && words.any((w) => w.length >= 4 && Wordlist.contains(w.replaceAll(RegExp(r'\d+$'), '')))) bits = min(bits, 45.0);
    if (_common.any(lower.contains)) bits = min(bits, 18 + (p.length - 8) * 2.0);
    if (RegExp(r'(19|20)\d\d').hasMatch(p)) bits -= 8;
    if (RegExp(r'(.)\1\1').hasMatch(p)) bits -= 8;
    for (final run in _runs) {
      for (var i = 0; i + 4 <= run.length; i++) {
        if (lower.contains(run.substring(i, i + 4))) {
          bits -= 10;
          break;
        }
      }
    }
    if (RegExp(r'^[A-Z]?[a-z]{3,}[#!@$%&*-]?[A-Za-z]*\d{1,4}[!@#$%&*]?$').hasMatch(p)) bits = min(bits, 34.0);
    if (p.length < 8) bits = min(bits, p.length * 3.5);
    bits = max(bits, 0.0);
    final score = bits < 28 ? 0 : bits < 40 ? 1 : bits < 60 ? 2 : bits < 80 ? 3 : 4;
    const labels = ['Very weak', 'Weak', 'Fair', 'Strong', 'Very strong'];
    return Strength(score, bits, labels[score], crackTimeFor(bits));
  }

  /// Time to try half the guesses at ten billion guesses a second.
  static String crackTimeFor(double bits) {
    final seconds = pow(2, bits - 1) / 1e10;
    if (seconds < 1) return 'instantly';
    if (seconds < 60) return '${seconds.round()} seconds';
    if (seconds < 3600) return '${(seconds / 60).round()} minutes';
    if (seconds < 86400) return '${(seconds / 3600).round()} hours';
    if (seconds < 86400 * 365) return '${(seconds / 86400).round()} days';
    final years = seconds / (86400 * 365.25);
    if (years < 1000) return '${years.round()} years';
    if (years < 1e6) return '${(years / 1000).round()} thousand years';
    if (years < 1e9) return '${(years / 1e6).round()} million years';
    return 'centuries upon centuries';
  }
}

enum GeneratorMode { password, passphrase, pin }

class GeneratorOptions {
  GeneratorMode mode = GeneratorMode.password;
  int length = 20;
  bool upper = true, lower = true, digits = true, symbols = true, avoidAmbiguous = false;
  int words = 5;
  String separator = '-';
  bool capitalize = true, includeNumber = true;
  int pinLength = 6;
}

class PasswordGenerator {
  static const upperSet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ';
  static const lowerSet = 'abcdefghijklmnopqrstuvwxyz';
  static const digitSet = '0123456789';
  static const symbolSet = '!@#\$%^&*-_+=?';
  static const _ambiguous = 'Il1O0o';
  static final _r = Random.secure();

  static String _filter(String set, bool avoid) => avoid ? set.split('').where((c) => !_ambiguous.contains(c)).join() : set;

  static String generate(GeneratorOptions o) => switch (o.mode) {
        GeneratorMode.passphrase => passphrase(o),
        GeneratorMode.pin => pin(o.pinLength.clamp(4, 12).toInt()),
        _ => password(o),
      };

  static String password(GeneratorOptions o) {
    final sets = <String>[
      if (o.upper) _filter(upperSet, o.avoidAmbiguous),
      if (o.lower) _filter(lowerSet, o.avoidAmbiguous),
      if (o.digits) _filter(digitSet, o.avoidAmbiguous),
      if (o.symbols) symbolSet,
    ];
    if (sets.isEmpty) sets.add(_filter(lowerSet, o.avoidAmbiguous));
    final length = o.length.clamp(max(4, sets.length), 128).toInt();
    final chars = [for (final s in sets) s[_r.nextInt(s.length)]];
    final all = sets.join();
    while (chars.length < length) {
      chars.add(all[_r.nextInt(all.length)]);
    }
    chars.shuffle(_r);
    return chars.join();
  }

  static String passphrase(GeneratorOptions o) {
    final count = o.words.clamp(3, 12).toInt();
    final words = [
      for (var i = 0; i < count; i++)
        () {
          final w = Wordlist.words[_r.nextInt(Wordlist.words.length)];
          return o.capitalize ? w[0].toUpperCase() + w.substring(1) : w;
        }()
    ];
    if (o.includeNumber) {
      final at = _r.nextInt(count);
      words[at] += '${_r.nextInt(10)}';
    }
    return words.join(o.separator);
  }

  static String pin(int length) => List.generate(length, (_) => '${_r.nextInt(10)}').join();

  /// The entropy of what the options produce.
  static double bits(GeneratorOptions o) {
    double l2(num x) => log(x) / ln2;
    switch (o.mode) {
      case GeneratorMode.passphrase:
        final n = o.words.clamp(3, 12).toInt();
        return n * l2(Wordlist.words.length) + (o.includeNumber ? l2(10 * n) : 0);
      case GeneratorMode.pin:
        return o.pinLength.clamp(4, 12).toInt() * l2(10);
      case GeneratorMode.password:
        var pool = (o.upper ? _filter(upperSet, o.avoidAmbiguous).length : 0) +
            (o.lower ? _filter(lowerSet, o.avoidAmbiguous).length : 0) +
            (o.digits ? _filter(digitSet, o.avoidAmbiguous).length : 0) +
            (o.symbols ? symbolSet.length : 0);
        if (pool == 0) pool = 26;
        return o.length.clamp(4, 128).toInt() * l2(pool);
    }
  }
}

/// One-time codes (RFC 6238: HMAC-SHA1, 6 digits, 30 seconds).
class Totp {
  static const period = 30;

  /// A clean base32 secret from a setup key or an otpauth:// link; throws FormatException with a reason.
  static String normalize(String input) {
    var text = input.trim();
    if (text.toLowerCase().startsWith('otpauth://')) {
      final uri = Uri.tryParse(text);
      if (uri == null) throw const FormatException("That otpauth:// link isn't valid.");
      if (uri.host.toLowerCase() != 'totp') throw const FormatException('Only time-based (TOTP) codes are supported.');
      final q = {for (final e in uri.queryParameters.entries) e.key.toLowerCase(): e.value};
      if (!q.containsKey('secret')) throw const FormatException('That link has no secret in it.');
      if ((q['digits'] ?? '6') != '6') throw const FormatException('Only six-digit codes are supported.');
      if ((q['algorithm'] ?? 'SHA1').toUpperCase() != 'SHA1') throw const FormatException('Only SHA-1 codes (the usual kind) are supported.');
      text = q['secret']!;
    }
    final clean = text.replaceAll(' ', '').replaceAll('-', '').replaceAll('=', '').toUpperCase();
    final bytes = Base32.decode(clean);
    if (bytes == null) throw const FormatException("That isn't a setup key. It should be letters A–Z and digits 2–7, or an otpauth:// link.");
    if (bytes.length < 10) throw const FormatException('That setup key is too short.');
    return clean;
  }

  static Future<String> code(List<int> key, int unixSeconds) async {
    final counter = unixSeconds ~/ period;
    final msg = ByteData(8)..setInt64(0, counter);
    final mac = await Hmac.sha1().calculateMac(msg.buffer.asUint8List(), secretKey: SecretKey(key));
    final h = mac.bytes;
    final o = h.last & 0x0f;
    final bin = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
    return (bin % 1000000).toString().padLeft(6, '0');
  }

  static Future<String?> now(String secret) async {
    final key = Base32.decode(secret.replaceAll(' ', '').replaceAll('=', '').toUpperCase());
    if (key == null) return null;
    return code(key, DateTime.now().millisecondsSinceEpoch ~/ 1000);
  }

  static int get secondsLeft => period - (DateTime.now().millisecondsSinceEpoch ~/ 1000) % period;

  static String pretty(String c) => c.length == 6 ? '${c.substring(0, 3)} ${c.substring(3)}' : c;
}

/// Have I Been Pwned's k-anonymity check: only the first 5 characters of the SHA-1 are sent.
class Breaches {
  static final Map<String, int> _seen = {};
  static DateTime? lastChecked;

  static int timesSeen(VaultItem i) => _seen[i.secret ?? ''] ?? 0;

  static Future<void> check(Iterable<VaultItem> items, {http.Client? client}) async {
    final c = client ?? http.Client();
    try {
      for (final secret in items.map((i) => i.secret).whereType<String>().toSet()) {
        final hash = (await Sha1().hash(utf8.encode(secret))).bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join().toUpperCase();
        final r = await c.get(Uri.parse('https://api.pwnedpasswords.com/range/${hash.substring(0, 5)}'), headers: {'Add-Padding': 'true'});
        if (r.statusCode != 200) throw Exception('The breach service said ${r.statusCode}.');
        var count = 0;
        for (final line in const LineSplitter().convert(r.body)) {
          final parts = line.split(':');
          if (parts.length == 2 && parts[0].trim() == hash.substring(5)) count = int.tryParse(parts[1].trim()) ?? 0;
        }
        _seen[secret] = count;
      }
      lastChecked = DateTime.now();
    } finally {
      if (client == null) c.close();
    }
  }
}

class SecurityReport {
  SecurityReport(Iterable<VaultItem> items) {
    final all = items.toList();
    checked = all.where((i) => (i.secret ?? '').isNotEmpty).toList();
    weak = checked.where((i) => Strength.rate(i.secret).score <= 1).toList();
    final groups = <String, List<VaultItem>>{};
    for (final i in checked) {
      groups.putIfAbsent(i.secret!, () => []).add(i);
    }
    reusedGroups = groups.values.where((g) => g.length > 1).toList();
    reused = reusedGroups.expand((g) => g).toList();
    old = checked.where((i) => i.passwordChanged != null && DateTime.now().difference(i.passwordChanged!).inDays > 365).toList();
    no2fa = all.where((i) => i.kind == ItemKind.login && (i.totpSecret ?? '').isEmpty && i.passkeyCount == 0).toList();
    breached = checked.where((i) => Breaches.timesSeen(i) > 0).toList();
  }

  late final List<VaultItem> checked, weak, reused, old, no2fa, breached;
  late final List<List<VaultItem>> reusedGroups;

  int get score {
    if (checked.isEmpty) return 100;
    final n = checked.length;
    final logins = max(1, checked.where((i) => i.kind == ItemKind.login).length);
    final penalty = 0.6 * breached.length / n + 0.45 * weak.length / n + 0.30 * reused.length / n + 0.15 * old.length / n + 0.10 * no2fa.length / logins;
    return (100 * (1 - min(1.0, penalty))).round();
  }

  String get rating => score >= 90 ? 'Excellent' : score >= 75 ? 'Good' : score >= 55 ? 'Fair' : 'Needs work';

  List<VaultItem> get atRisk => {...breached, ...weak, ...reused, ...old}.toList();

  List<String> issues(VaultItem item) => [
        if (breached.contains(item)) Breaches.timesSeen(item) == 1 ? 'Found in a breach' : 'Found in breaches ${Breaches.timesSeen(item)} times',
        if (weak.contains(item)) 'Weak',
        for (final g in reusedGroups)
          if (g.contains(item)) 'Reused in ${g.length} items',
        if (old.contains(item)) 'Over a year old',
        if (no2fa.contains(item)) 'No two-step sign-in',
      ];
}

/// Short, common words for passphrases (the same 551 words as VaultHawk for Windows).
class Wordlist {
  static final words = _text.join(' ').split(' ');
  static final _set = words.toSet();
  static bool contains(String w) => _set.contains(w);

  static const _text = [
    'able acorn actor adapt admit adobe agent agree alarm album alert alley alpha amber amply angle ankle apple',
    'apron arena argue arrow aside atlas audio audit autumn avoid awake award badge baker balmy banjo barge basil',
    'basin batch beach beard beast bench berry bingo birch bison blank blaze blend bliss block bloom blush board',
    'bonus booth boxer brave bread brick bride brief brisk broom brush buddy bugle built bunch cabin cable cacao',
    'camel candy canoe canal cargo carol carry cedar chalk charm chart chase cheek chess chief chime choir chord',
    'cider cinch civic claim clamp clash clay clerk cliff climb cloak clock cloud clove coach coast cobra cocoa',
    'comet coral couch cover crane crate cream creek crisp crown crumb crust cubic curve cycle daily daisy dance',
    'dealt decal decoy delta denim depot depth diary diner disco ditch diver dizzy dodge donor donut dough draft',
    'drama dream dress drift drill drink drive drone dusty eagle early earth easel ebony elbow elder elect elm',
    'ember empty enjoy entry equal error essay event exact exile extra fable facet faith false fancy feast fence',
    'ferry fetch fever fiber field fiery final flame flash fleet flint float flock flora flute focus foggy forge',
    'forty forum fossil frame fresh frost fruit fudge gauge gecko giant given glade glass gleam glide globe glove',
    'goose grain grand grape graph grass gravy great green grill grove guard guess guide habit happy harbor haste',
    'hatch haven hazel heart hedge heron hiker hinge hobby honey hotel house humid husky igloo image inbox index',
    'ivory jelly jewel joint jolly judge juice jumbo kayak kebab kettle khaki kiosk kitten knack knife koala label',
    'ladle lake lance lapel laser latch lava layer leafy lemon level lever light lilac linen llama lobby lodge',
    'lofty logic lotus lucky lunar lunch lyric macro magic major mango manor maple march marsh mason match medal',
    'melon mercy merit metal meter midst mimic minor mirth mocha model molar money month moose mossy motor mound',
    'mouse movie mural music nacho naval nectar nerve never niche ninja noble north notch novel nudge oasis ocean',
    'olive omega onion opera orbit order otter ought ounce outer oxide ozone paddle panda panel paper parka party',
    'pasta patch pause peach pearl pedal penny perch piano pilot pinch pixel pizza plaid plank plaza plume plush',
    'poem polar polka pond porch posse pouch pound prism prize proud prune pulse punch puppy quail quart queen',
    'quest quick quiet quilt quota radar radio rainy rally ranch range raven razor ready realm rebel relay remix',
    'ridge rifle rinse river roast robin rocky rodeo rose rover royal ruby rumba rural rusty saddle salad salsa',
    'sandy satin sauce scale scarf scout scrub shade shake shark shelf shell shiny shore silky siren skate sleek',
    'slope smile smoky snack snowy sofa solar sonic spark spice spine spoon sport spray squid stack stage stamp',
    'steam steel stern stone storm story stove straw sugar suite sunny swamp swift swing syrup table taco talon',
    'tango tasty teapot tempo tenth thorn tiger timer toast token topaz torch tower trail train treat trend tribe',
    'trick tulip tunic tutor twine ultra umbra uncle union unity urban usher valid valve vapor vault velvet venue',
    'verse vivid vocal voter wafer wagon waltz watch water whale wheat wheel whisk widow windy wired witty woken',
    'woman world woven yacht yeast yield young zebra zesty zippy zonal',
  ];
}
