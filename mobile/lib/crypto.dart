import 'dart:convert';
import 'dart:isolate';
import 'dart:math';
import 'dart:typed_data';

import 'package:cryptography/cryptography.dart';
import 'package:pointycastle/ecc/api.dart';
import 'package:pointycastle/ecc/curves/secp256r1.dart';

/// End-to-end encryption, the same as VaultHawk for Windows and VaultHawk Server (server/PROTOCOL.md):
/// password → PBKDF2-SHA256 → auth secret (sent to the server) + key-encryption key (stays on the phone);
/// a random data key sealed with AES-256-GCM; every vault item sealed with the data key.
class SyncCrypto {
  static const defaultIterations = 600000;
  static const keyAad = 'vh-key-v1';
  static final _random = Random.secure();
  static final _aes = AesGcm.with256bits(nonceLength: 12);

  static Uint8List randomBytes(int n) => Uint8List.fromList(List.generate(n, (_) => _random.nextInt(256)));

  /// Runs in a background isolate so the screen stays smooth (it takes a few seconds on a phone).
  static Future<Credentials> fromPassword(String password, List<int> salt, int iterations) =>
      Isolate.run(() => _derive(password, salt, iterations));

  static Future<Credentials> _derive(String password, List<int> salt, int iterations) async {
    final pbkdf2 = Pbkdf2(macAlgorithm: Hmac.sha256(), iterations: iterations, bits: 512);
    final key = await pbkdf2.deriveKey(secretKey: SecretKey(utf8.encode(password)), nonce: salt);
    final bytes = await key.extractBytes();
    return Credentials(Uint8List.fromList(bytes.sublist(0, 32)), Uint8List.fromList(bytes.sublist(32, 64)));
  }

  static Future<Credentials> fromRecoveryKey(List<int> recoveryKey) async =>
      Credentials(await hkdf(recoveryKey, const [], 'vh-recovery-auth'), await hkdf(recoveryKey, const [], 'vh-recovery-kek'));

  static Future<Uint8List> hkdf(List<int> secret, List<int> salt, String info) async {
    final k = await Hkdf(hmac: Hmac.sha256(), outputLength: 32).deriveKey(secretKey: SecretKey(secret), nonce: salt, info: utf8.encode(info));
    return Uint8List.fromList(await k.extractBytes());
  }

  /// nonce ‖ ciphertext ‖ tag
  static Future<Uint8List> sealBytes(List<int> key, List<int> plain, String aad, {List<int>? nonce}) async {
    final box = await _aes.encrypt(plain, secretKey: SecretKey(key), nonce: nonce ?? randomBytes(12), aad: utf8.encode(aad));
    return Uint8List.fromList([...box.nonce, ...box.cipherText, ...box.mac.bytes]);
  }

  static Future<Uint8List> openBytes(List<int> key, List<int> sealed, String aad) async {
    if (sealed.length < 28) throw const FormatException('Too short');
    final box = SecretBox(sealed.sublist(12, sealed.length - 16), nonce: sealed.sublist(0, 12), mac: Mac(sealed.sublist(sealed.length - 16)));
    return Uint8List.fromList(await _aes.decrypt(box, secretKey: SecretKey(key), aad: utf8.encode(aad)));
  }

  /// "v1." + base64(nonce ‖ ciphertext ‖ tag)
  static Future<String> seal(List<int> key, List<int> plain, String aad, {List<int>? nonce}) async =>
      'v1.${base64.encode(await sealBytes(key, plain, aad, nonce: nonce))}';

  static Future<Uint8List> open(List<int> key, String sealed, String aad) {
    if (!sealed.startsWith('v1.')) throw const FormatException('Unknown format');
    return openBytes(key, base64.decode(sealed.substring(3)), aad);
  }

  static String recordAad(String collection, String id) => 'vh-rec-v1:$collection:$id';

  /// "GIZT-INJW-…": 160 random bits in base32, groups of four.
  static (Uint8List, String) newRecoveryKey() {
    final bytes = randomBytes(20);
    return (bytes, formatRecoveryKey(bytes));
  }

  static String formatRecoveryKey(List<int> bytes) {
    final b32 = Base32.encode(bytes);
    return [for (var i = 0; i < b32.length; i += 4) b32.substring(i, min(i + 4, b32.length))].join('-');
  }

  static Uint8List? parseRecoveryKey(String text) {
    final clean = text.toUpperCase().replaceAll(RegExp(r'[^A-Z0-9]'), '');
    if (clean.length != 32) return null;
    return Base32.decode(clean);
  }
}

class Credentials {
  Credentials(this.authSecret, this.keyEncryptionKey);
  final Uint8List authSecret;
  final Uint8List keyEncryptionKey;
}

class Base32 {
  static const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';

  static String encode(List<int> data) {
    final sb = StringBuffer();
    var buffer = 0, bits = 0;
    for (final b in data) {
      buffer = ((buffer << 8) | b) & 0xFFFF;
      bits += 8;
      while (bits >= 5) {
        sb.write(alphabet[(buffer >> (bits - 5)) & 31]);
        bits -= 5;
      }
    }
    if (bits > 0) sb.write(alphabet[(buffer << (5 - bits)) & 31]);
    return sb.toString();
  }

  /// Null when [text] has characters that aren't base32.
  static Uint8List? decode(String text) {
    final out = <int>[];
    var buffer = 0, bits = 0;
    for (final c in text.split('')) {
      final v = alphabet.indexOf(c);
      if (v < 0) return null;
      buffer = ((buffer << 5) | v) & 0xFFFF;
      bits += 5;
      if (bits >= 8) {
        out.add((buffer >> (bits - 8)) & 0xFF);
        bits -= 8;
      }
    }
    return Uint8List.fromList(out);
  }
}

/// Sealing to someone's public key (shared collections, emergency access): ECDH P-256 with a one-time key,
/// HKDF-SHA256, then AES-256-GCM. "b1." + base64(len(2) ‖ one-time public key (SPKI) ‖ nonce ‖ ciphertext ‖ tag).
class Box {
  static const privateKeyAad = 'vh-priv-v1';
  static String shareKeyAad(String shareId) => 'vh-share-key-v1:$shareId';
  static String shareRecordAad(String shareId, String id) => 'vh-share-rec-v1:$shareId:$id';
  static String emergencyAad(String id) => 'vh-emergency-v1:$id';

  static final ECDomainParameters _curve = ECCurve_secp256r1();

  // SubjectPublicKeyInfo for an uncompressed P-256 point, without the 65 point bytes.
  static final _spkiPrefix = _hex('3059301306072a8648ce3d020106082a8648ce3d030107034200');
  // PKCS#8 (with the parameters and public key, like .NET and OpenSSL write it), without d and the point.
  static final _pkcs8Prefix = _hex('308187020100301306072a8648ce3d020106082a8648ce3d030107046d306b0201010420');
  static final _pkcs8Middle = _hex('a144034200');

  /// A new key pair: public key (SPKI, base64) and private key (PKCS#8 bytes).
  static (String, Uint8List) newKeyPair() {
    final d = _randomScalar();
    final q = (_curve.G * d)!.getEncoded(false);
    final pkcs8 = Uint8List.fromList([..._pkcs8Prefix, ..._bytes32(d), ..._pkcs8Middle, ...q]);
    return (base64.encode([..._spkiPrefix, ...q]), pkcs8);
  }

  static Future<String> seal(String recipientPublicKey, List<int> plain, String aad) async {
    final recipient = _pointFromSpki(base64.decode(recipientPublicKey));
    final eph = _randomScalar();
    final ephSpki = Uint8List.fromList([..._spkiPrefix, ...(_curve.G * eph)!.getEncoded(false)]);
    final key = await _sharedKey(eph, recipient, ephSpki, aad);
    final sealed = await SyncCrypto.sealBytes(key, plain, aad);
    return 'b1.${base64.encode([ephSpki.length >> 8, ephSpki.length & 255, ...ephSpki, ...sealed])}';
  }

  static Future<Uint8List> open(List<int> privateKeyPkcs8, String sealed, String aad) async {
    if (!sealed.startsWith('b1.')) throw const FormatException('Unknown format');
    final data = base64.decode(sealed.substring(3));
    final len = (data[0] << 8) | data[1];
    if (len <= 0 || 2 + len + 28 > data.length) throw const FormatException('Too short');
    final ephSpki = data.sublist(2, 2 + len);
    final key = await _sharedKey(privateScalar(privateKeyPkcs8), _pointFromSpki(ephSpki), ephSpki, aad);
    return SyncCrypto.openBytes(key, data.sublist(2 + len), aad);
  }

  static Future<Uint8List> _sharedKey(BigInt mine, ECPoint theirs, List<int> ephSpki, String aad) async {
    final shared = (theirs * mine)!;
    final x = _bytes32(shared.x!.toBigInteger()!);
    return SyncCrypto.hkdf(x, ephSpki, 'vh-box-v1:$aad');
  }

  static ECPoint _pointFromSpki(List<int> spki) {
    if (spki.length < 65) throw const FormatException('Not a public key');
    return _curve.curve.decodePoint(spki.sublist(spki.length - 65))!;
  }

  /// The private number d from a PKCS#8 (or SEC1) EC private key: the 32-byte OCTET STRING after "version 1".
  static BigInt privateScalar(List<int> der) {
    for (var i = 0; i + 5 + 32 <= der.length; i++) {
      if (der[i] == 0x02 && der[i + 1] == 0x01 && der[i + 2] == 0x01 && der[i + 3] == 0x04 && der[i + 4] == 0x20) {
        return _toBig(der.sublist(i + 5, i + 37));
      }
    }
    throw const FormatException('Not an EC private key');
  }

  static BigInt _randomScalar() {
    final n = _curve.n;
    while (true) {
      final d = _toBig(SyncCrypto.randomBytes(32));
      if (d > BigInt.zero && d < n) return d;
    }
  }

  static BigInt _toBig(List<int> b) {
    var r = BigInt.zero;
    for (final x in b) {
      r = (r << 8) | BigInt.from(x);
    }
    return r;
  }

  static Uint8List _bytes32(BigInt v) {
    final out = Uint8List(32);
    var x = v;
    for (var i = 31; i >= 0; i--) {
      out[i] = (x & BigInt.from(0xff)).toInt();
      x = x >> 8;
    }
    return out;
  }

  static Uint8List _hex(String h) => Uint8List.fromList([for (var i = 0; i < h.length; i += 2) int.parse(h.substring(i, i + 2), radix: 16)]);
}

/// Secure Send: a random key that only lives in the link (after #), so the server can't read what's sent.
class SendCrypto {
  static const accessIterations = 100000;
  static String payloadAad(String id) => 'vh-send-v1:$id';
  static String fileAad(String id) => 'vh-send-file-v1:$id';
  static const nameAad = 'vh-send-name';

  static String base64Url(List<int> b) => base64.encode(b).replaceAll('=', '').replaceAll('+', '-').replaceAll('/', '_');

  static Uint8List fromBase64Url(String s) {
    var t = s.replaceAll('-', '+').replaceAll('_', '/');
    while (t.length % 4 != 0) {
      t += '=';
    }
    return base64.decode(t);
  }

  /// PBKDF2-SHA256(password, "vh-send-access:{id}", 100,000) → 32 bytes; the server stores it hashed.
  static Future<Uint8List> accessSecret(String password, String id) => Isolate.run(() async {
        final k = await Pbkdf2(macAlgorithm: Hmac.sha256(), iterations: accessIterations, bits: 256)
            .deriveKey(secretKey: SecretKey(utf8.encode(password)), nonce: utf8.encode('vh-send-access:$id'));
        return Uint8List.fromList(await k.extractBytes());
      });
}
