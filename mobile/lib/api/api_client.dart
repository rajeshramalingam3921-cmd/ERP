import 'dart:async';
import 'dart:convert';
import 'dart:typed_data';

import 'package:http/http.dart' as http;

import 'token_store.dart';

/// An error answer from the server, with its stable code and the correlation id support can trace.
class ApiException implements Exception {
  ApiException(this.status, this.code, this.message, {this.correlationId, this.fieldErrors = const {}});
  final int status;
  final String code;
  final String message;
  final String? correlationId;
  final Map<String, List<String>> fieldErrors;

  /// Text for the user: the server's message, plus the reference for server errors.
  String get display => status >= 500 && correlationId != null ? '$message (Reference: $correlationId)' : message;

  @override
  String toString() => 'ApiException($status, $code, $message)';
}

/// The session has ended (signed out elsewhere, password changed, expired): the user must sign in again.
class SessionEndedException extends ApiException {
  SessionEndedException() : super(401, 'unauthorized', 'Your session has ended. Please sign in again.');
}

/// The server no longer accepts this app version.
class UpdateRequiredException extends ApiException {
  UpdateRequiredException(String message) : super(426, 'app.update_required', message);
}

/// The server could not be reached (no network, DNS, TLS, timeout).
class NetworkException extends ApiException {
  NetworkException() : super(0, 'network', 'Could not reach the server. Check your connection and try again.');
}

class DeviceDescription {
  const DeviceDescription({required this.deviceName, required this.platform, required this.appVersion});
  final String deviceName;
  final String platform; // android | ios
  final String appVersion;
}

class SignedInUser {
  SignedInUser.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        email = j['email'] as String,
        fullName = j['fullName'] as String;
  final String id;
  final String email;
  final String fullName;
}

/// The password was right and the account uses two-factor sign-in: answer with a code from the authenticator app (or a
/// recovery code) before [expiresAt].
class TwoFactorChallenge {
  TwoFactorChallenge(this.token, this.expiresAt);
  final String token;
  final DateTime? expiresAt;
}

/// The outcome of a password sign-in: the signed-in [user], or a two-factor [challenge] to answer first.
class SignInResult {
  const SignInResult.signedIn(SignedInUser this.user) : challenge = null;
  const SignInResult.twoFactor(TwoFactorChallenge this.challenge) : user = null;
  final SignedInUser? user;
  final TwoFactorChallenge? challenge;
}

class Download {
  Download(this.bytes, this.fileName, this.contentType);
  final Uint8List bytes;
  final String fileName;
  final String contentType;
}

/// HTTP access to the RAJEX API for the app: bearer access token in memory, refresh token in [TokenStore], one refresh in
/// flight at a time, and one retry of a request that failed with 401.
class ApiClient {
  ApiClient({required this.baseUrl, required this.store, required this.device, http.Client? httpClient, this.timeout = const Duration(seconds: 30)})
      : _http = httpClient ?? http.Client();

  final Uri baseUrl;
  final TokenStore store;
  final DeviceDescription device;
  final Duration timeout;
  final http.Client _http;

  String? _accessToken;
  Future<bool>? _refreshing;

  /// Called once when the session ends while the app is in use.
  void Function()? onSessionEnded;

  bool get hasAccessToken => _accessToken != null;

  Uri _uri(String path, [Map<String, String?>? query]) {
    final q = query == null ? null : {for (final e in query.entries) if (e.value != null) e.key: e.value!};
    return baseUrl.replace(path: '${baseUrl.path}$path', queryParameters: q == null || q.isEmpty ? null : q);
  }

  Map<String, String> get _jsonHeaders => {'content-type': 'application/json', 'accept': 'application/json'};

  /// Every request goes through here. Redirects are never followed: a redirect could carry the bearer token or the
  /// refresh token to another address, and the API never redirects its own calls.
  Future<http.Response> _send(String method, Uri uri, Map<String, String> headers, [String? body]) async {
    final req = http.Request(method, uri)
      ..followRedirects = false
      ..headers.addAll(headers);
    if (body != null) req.body = body;
    return http.Response.fromStream(await _http.send(req));
  }

  Future<http.Response> _raw(Future<http.Response> Function() send) async {
    try {
      return await send().timeout(timeout);
    } on TimeoutException {
      throw NetworkException();
    } on http.ClientException {
      throw NetworkException();
    }
  }

  static ApiException errorOf(http.Response r) {
    Map<String, dynamic>? body;
    try {
      final d = jsonDecode(utf8.decode(r.bodyBytes));
      if (d is Map<String, dynamic>) body = d;
    } catch (_) {}
    final c = body?['code'];
    final code = c is String ? c : (r.statusCode == 429 ? 'rate_limited' : 'http_${r.statusCode}');
    final title = body?['title'], text = body?['message'];
    var message = title is String ? title : text is String ? text : _defaultMessage(r.statusCode);
    final errors = <String, List<String>>{};
    final raw = body?['errors'];
    if (raw is Map) {
      for (final e in raw.entries) {
        final v = e.value;
        errors[e.key.toString()] = v is List ? v.map((x) => x.toString()).toList() : [v.toString()];
      }
      if (errors.isNotEmpty) message = '$message ${errors.values.expand((x) => x).join(' ')}';
    }
    if (r.statusCode == 426) return UpdateRequiredException(message);
    return ApiException(r.statusCode, code, message, correlationId: body?['correlationId'] is String ? body!['correlationId'] as String : null, fieldErrors: errors);
  }

  static String _defaultMessage(int status) => switch (status) {
        401 => 'Your session has ended. Please sign in again.',
        403 => 'You do not have permission for this.',
        404 => 'Not found. It may have been removed or you may no longer have access.',
        429 => 'Too many attempts. Wait a minute and try again.',
        _ when status >= 500 => 'The server had a problem. Try again later.',
        _ => 'The request failed ($status).',
      };

  // ------------------------------------------------------------------ session

  /// Signs in with the password. Returns the user when signed in, or the challenge to answer with [verifyTwoFactor] when
  /// the account uses two-factor sign-in (no tokens are issued until then).
  Future<SignInResult> signIn(String email, String password) async {
    final installationId = await store.installationId();
    final r = await _raw(() => _send('POST', _uri('/api/v1/auth/mobile/login'), _jsonHeaders, jsonEncode({
          'email': email.trim(),
          'password': password,
          'device': {
            'installationId': installationId,
            'deviceName': device.deviceName,
            'platform': device.platform,
            'appVersion': device.appVersion,
          },
        })));
    if (r.statusCode != 200) throw errorOf(r);
    final j = jsonDecode(utf8.decode(r.bodyBytes));
    if (j is Map<String, dynamic> && j['twoFactorRequired'] == true) {
      return SignInResult.twoFactor(TwoFactorChallenge(j['challengeToken'] as String, DateTime.tryParse(j['challengeExpiresAt'] as String? ?? '')));
    }
    return SignInResult.signedIn(await _accept(r));
  }

  /// The second step of a sign-in: exactly one of [code] (6 digits from the authenticator app) or [recoveryCode].
  Future<SignedInUser> verifyTwoFactor(TwoFactorChallenge challenge, {String? code, String? recoveryCode}) async {
    final r = await _raw(() => _send('POST', _uri('/api/v1/auth/mobile/2fa/verify'), _jsonHeaders, jsonEncode({
          'challengeToken': challenge.token,
          'code': code?.replaceAll(' ', ''),
          'recoveryCode': recoveryCode?.trim(),
        })));
    if (r.statusCode != 200) throw errorOf(r);
    return _accept(r);
  }

  Future<SignedInUser> _accept(http.Response r) async {
    final j = jsonDecode(utf8.decode(r.bodyBytes)) as Map<String, dynamic>;
    _accessToken = j['accessToken'] as String;
    await store.writeRefreshToken(j['refreshToken'] as String);
    return SignedInUser.fromJson(j['user'] as Map<String, dynamic>);
  }

  /// Resumes a stored session. False when there is none or it has ended.
  Future<bool> restore() => _refresh();

  Future<bool> _refresh() {
    // Only one refresh at a time: a used refresh token is refused when replayed.
    return _refreshing ??= () async {
      try {
        final token = await store.readRefreshToken();
        if (token == null) return false;
        final r = await _raw(() => _send('POST', _uri('/api/v1/auth/mobile/refresh'), _jsonHeaders,
            jsonEncode({'refreshToken': token, 'appVersion': device.appVersion})));
        if (r.statusCode == 200) {
          await _accept(r);
          return true;
        }
        if (r.statusCode == 426) throw errorOf(r);
        if (r.statusCode == 401) {
          await _clear();
          return false;
        }
        throw errorOf(r); // rate limited or server trouble: keep the stored token and let the caller retry later
      } finally {
        scheduleMicrotask(() => _refreshing = null);
      }
    }();
  }

  Future<void> _clear() async {
    _accessToken = null;
    await store.writeRefreshToken(null);
  }

  /// Ends this device's session on the server (best effort) and forgets the tokens.
  Future<void> signOut() async {
    final token = await store.readRefreshToken();
    await _clear();
    if (token == null) return;
    try {
      await _raw(() => _send('POST', _uri('/api/v1/auth/logout'), _jsonHeaders, jsonEncode({'refreshToken': token})));
    } on ApiException {
      // Offline: the session will end at its expiry; the tokens are already gone from this device.
    }
  }

  // ------------------------------------------------------------------ requests

  Future<http.Response> _authorized(Future<http.Response> Function(Map<String, String> auth) send) async {
    if (_accessToken == null && !await _refresh()) throw _ended();
    var r = await _raw(() => send({'authorization': 'Bearer $_accessToken'}));
    if (r.statusCode == 401) {
      if (!await _refresh()) throw _ended();
      r = await _raw(() => send({'authorization': 'Bearer $_accessToken'}));
      if (r.statusCode == 401) {
        await _clear();
        throw _ended();
      }
    }
    if (r.statusCode < 200 || r.statusCode >= 300) throw errorOf(r); // including redirects, which are not followed
    return r;
  }

  /// A call that needs no sign-in (the app's settings published by the server).
  Future<dynamic> getPublic(String path) async {
    final r = await _raw(() => _send('GET', _uri(path), _jsonHeaders));
    if (r.statusCode != 200) throw errorOf(r);
    return _json(r);
  }

  SessionEndedException _ended() {
    onSessionEnded?.call();
    return SessionEndedException();
  }

  static dynamic _json(http.Response r) => r.bodyBytes.isEmpty ? null : jsonDecode(utf8.decode(r.bodyBytes));

  Future<dynamic> get(String path, {Map<String, String?>? query}) async =>
      _json(await _authorized((a) => _send('GET', _uri(path, query), {..._jsonHeaders, ...a})));

  Future<dynamic> post(String path, [Object? body]) async =>
      _json(await _authorized((a) => _send('POST', _uri(path), {..._jsonHeaders, ...a}, jsonEncode(body ?? {}))));

  Future<dynamic> delete(String path) async => _json(await _authorized((a) => _send('DELETE', _uri(path), {..._jsonHeaders, ...a})));

  Future<Download> download(String path) async {
    final r = await _authorized((a) => _send('GET', _uri(path), a));
    return Download(r.bodyBytes, _fileName(r.headers['content-disposition']) ?? 'download', r.headers['content-type'] ?? 'application/octet-stream');
  }

  /// Multipart upload; each attempt builds a fresh request because a sent request cannot be sent again.
  Future<dynamic> upload(String path, Map<String, String> fields, String fileName, Uint8List bytes) async {
    final r = await _authorized((a) async {
      final req = http.MultipartRequest('POST', _uri(path))
        ..followRedirects = false
        ..headers.addAll({'accept': 'application/json', ...a})
        ..fields.addAll(fields)
        ..files.add(http.MultipartFile.fromBytes('file', bytes, filename: fileName));
      return http.Response.fromStream(await _http.send(req));
    });
    return _json(r);
  }

  static String? _fileName(String? disposition) {
    if (disposition == null) return null;
    final star = RegExp(r"filename\*=UTF-8''([^;]+)", caseSensitive: false).firstMatch(disposition);
    if (star != null) return Uri.decodeComponent(star.group(1)!);
    final plain = RegExp(r'filename="?([^";]+)"?', caseSensitive: false).firstMatch(disposition);
    return plain?.group(1);
  }
}
