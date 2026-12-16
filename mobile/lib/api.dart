import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

/// A problem talking to VaultHawk Server, with a sentence to show.
class ApiException implements Exception {
  ApiException(this.status, this.error, this.message);
  final int? status;
  final String error;
  final String message;
  bool get isAuthProblem => status == 401;
  bool get isOffline => error == 'offline';
  @override
  String toString() => message;
}

/// Talks to VaultHawk Server (server/PROTOCOL.md). JSON is camelCase on the wire.
class Api {
  Api(String serverUrl, {http.Client? client, this.token}) : base = normalizeUrl(serverUrl), _http = client ?? http.Client();

  final Uri base;
  final http.Client _http;
  String? token;

  static const protocolVersion = 1;
  static const maxPushBatch = 500;
  static const maxFileBytes = 50 * 1024 * 1024;

  /// "192.168.1.20:8590" → http://192.168.1.20:8590/
  static Uri normalizeUrl(String url) {
    var u = url.trim();
    if (!u.contains('://')) u = 'http://$u';
    if (!u.endsWith('/')) u = '$u/';
    final uri = Uri.tryParse(u);
    if (uri == null || uri.host.isEmpty || !(uri.scheme == 'http' || uri.scheme == 'https')) {
      throw ApiException(null, 'bad_url', "That isn't a server address. It looks like http://192.168.1.20:8590.");
    }
    return uri;
  }

  void close() => _http.close();

  // ----- Plumbing -----

  Future<dynamic> _send(String method, String path, {Object? body, Uint8List? bytes, bool raw = false}) async {
    final req = http.Request(method, base.resolve(path));
    if (token != null) req.headers['Authorization'] = 'Bearer $token';
    if (bytes != null) {
      req.headers['Content-Type'] = 'application/octet-stream';
      req.bodyBytes = bytes;
    } else if (body != null) {
      req.headers['Content-Type'] = 'application/json';
      req.body = jsonEncode(body);
    }
    http.Response r;
    try {
      r = await http.Response.fromStream(await _http.send(req).timeout(const Duration(seconds: 60)));
    } on TimeoutException {
      throw ApiException(null, 'offline', "The server didn't answer. Check that it's running and that your phone is on the same network.");
    } on SocketException catch (e) {
      throw ApiException(null, 'offline', "Couldn't reach the server (${e.osError?.message ?? e.message}).");
    } on http.ClientException catch (e) {
      throw ApiException(null, 'offline', "Couldn't reach the server (${e.message}).");
    } on HandshakeException {
      throw ApiException(null, 'offline', "Couldn't make a secure connection to the server. If it doesn't use HTTPS, start the address with http://.");
    }
    if (r.statusCode >= 200 && r.statusCode < 300) {
      if (raw) return r.bodyBytes;
      return r.body.isEmpty ? null : jsonDecode(r.body);
    }
    var error = 'error', message = 'The server said ${r.statusCode}.';
    try {
      final j = jsonDecode(r.body);
      if (j is Map) {
        error = '${j['error'] ?? error}';
        message = '${j['message'] ?? message}';
      }
    } catch (_) {}
    if (r.statusCode == 401 && error == 'error') message = 'Signed out. Sign in again.';
    throw ApiException(r.statusCode, error, message);
  }

  Future<Map<String, dynamic>> _get(String path) async => Map<String, dynamic>.from(await _send('GET', path) as Map);
  Future<List<Map<String, dynamic>>> _list(String path) async =>
      [for (final x in (await _send('GET', path) as List)) Map<String, dynamic>.from(x as Map)];
  Future<Map<String, dynamic>> _post(String path, Object body) async {
    final r = await _send('POST', path, body: body);
    return r is Map ? Map<String, dynamic>.from(r) : <String, dynamic>{};
  }

  static String e(String s) => Uri.encodeComponent(s);

  // ----- Accounts -----

  Future<Map<String, dynamic>> info() => _get('api/v1/info');
  Future<Map<String, dynamic>> prelogin(String username) => _post('api/v1/auth/prelogin', {'username': username});
  Future<Map<String, dynamic>> register(Map<String, dynamic> body) => _post('api/v1/auth/register', body);
  Future<Map<String, dynamic>> login(Map<String, dynamic> body) => _post('api/v1/auth/login', body);
  Future<Map<String, dynamic>> recoveryStart(String username, String recoveryAuthSecret) =>
      _post('api/v1/auth/recover/start', {'username': username, 'recoveryAuthSecret': recoveryAuthSecret});
  Future<Map<String, dynamic>> recoveryFinish(Map<String, dynamic> body) => _post('api/v1/auth/recover/finish', body);
  Future<void> logout() => _post('api/v1/auth/logout', {});
  Future<Map<String, dynamic>> account() => _get('api/v1/account');
  Future<void> signOutDevice(String id) => _send('DELETE', 'api/v1/account/devices/${e(id)}');
  Future<Map<String, dynamic>> keys() => _get('api/v1/account/keys');
  Future<void> setKeys(String publicKey, String wrappedPrivateKey) =>
      _send('PUT', 'api/v1/account/keys', body: {'publicKey': publicKey, 'wrappedPrivateKey': wrappedPrivateKey});
  Future<Map<String, dynamic>> userKey(String username) => _get('api/v1/users/${e(username)}/key');

  // ----- Sync -----

  Future<Map<String, dynamic>> changes(int since) => _get('api/v1/sync/changes?since=$since');
  Future<Map<String, dynamic>> push(List<Map<String, dynamic>> changes) => _post('api/v1/sync/push', {'changes': changes});

  // ----- Shared collections -----

  Future<List<Map<String, dynamic>>> shares() => _list('api/v1/shares');
  Future<void> createShare(String id, String name, String wrappedKey) => _post('api/v1/shares', {'id': id, 'name': name, 'wrappedKey': wrappedKey});
  Future<void> renameShare(String id, String name) => _send('PATCH', 'api/v1/shares/${e(id)}', body: {'name': name});
  Future<void> deleteShare(String id) => _send('DELETE', 'api/v1/shares/${e(id)}');
  Future<void> addMember(String id, String username, String role, String wrappedKey) =>
      _post('api/v1/shares/${e(id)}/members', {'username': username, 'role': role, 'wrappedKey': wrappedKey});
  Future<void> changeRole(String id, String username, String role) =>
      _send('PATCH', 'api/v1/shares/${e(id)}/members/${e(username)}', body: {'role': role});
  Future<void> removeMember(String id, String username) => _send('DELETE', 'api/v1/shares/${e(id)}/members/${e(username)}');
  Future<Map<String, dynamic>> shareChanges(String id, int since) => _get('api/v1/shares/${e(id)}/changes?since=$since');
  Future<Map<String, dynamic>> sharePush(String id, List<Map<String, dynamic>> changes) => _post('api/v1/shares/${e(id)}/push', {'changes': changes});
  Future<List<Map<String, dynamic>>> shareActivity(String id) => _list('api/v1/shares/${e(id)}/activity');

  // ----- Secure Send -----

  Future<List<Map<String, dynamic>>> sends() => _list('api/v1/sends');
  Future<void> createSend(Map<String, dynamic> body) => _post('api/v1/sends', body);
  Future<void> uploadSendFile(String id, Uint8List sealed) => _send('PUT', 'api/v1/sends/${e(id)}/file', bytes: sealed);
  Future<void> deleteSend(String id) => _send('DELETE', 'api/v1/sends/${e(id)}');
  Future<Map<String, dynamic>> openSend(String id, String? accessSecret) => _post('api/v1/public/sends/${e(id)}', {'accessSecret': accessSecret});

  // ----- Emergency access -----

  Future<Map<String, dynamic>> emergency() => _get('api/v1/emergency');
  Future<void> inviteEmergency(String grantee, String access, int waitDays) =>
      _post('api/v1/emergency', {'grantee': grantee, 'access': access, 'waitDays': waitDays});
  Future<void> emergencyAction(String id, String action) => _post('api/v1/emergency/${e(id)}/$action', {});
  Future<void> confirmEmergency(String id, String wrappedKey) => _post('api/v1/emergency/${e(id)}/confirm', {'wrappedKey': wrappedKey});
  Future<void> removeEmergency(String id) => _send('DELETE', 'api/v1/emergency/${e(id)}');
  Future<Map<String, dynamic>> emergencyVault(String id) => _get('api/v1/emergency/${e(id)}/vault');
  Future<void> takeover(String id, Map<String, dynamic> body) => _post('api/v1/emergency/${e(id)}/takeover', body);
}

DateTime? apiDate(Object? v) => v is String ? DateTime.tryParse(v)?.toLocal() : null;
