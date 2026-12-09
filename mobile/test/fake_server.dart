import 'dart:convert';

import 'package:http/http.dart' as http;
import 'package:http/testing.dart';

/// A scripted stand-in for the RAJEX API: handlers by "METHOD /path", with a log of the requests made.
class FakeServer {
  final requests = <http.Request>[];
  final handlers = <String, http.Response Function(http.Request r)>{};
  String accessToken = 'access-1';
  int refreshes = 0;

  static http.Response json(Object body, [int status = 200]) =>
      http.Response.bytes(utf8.encode(jsonEncode(body)), status, headers: {'content-type': 'application/json'});

  static http.Response problem(int status, String code, String title, {String? correlationId}) =>
      json({'status': status, 'title': title, 'code': code, 'correlationId': correlationId}, status);

  static Map<String, dynamic> auth(String access, String refresh) => {
        'accessToken': access, 'expiresAt': '2026-12-09T10:15:00Z', 'refreshToken': refresh, 'refreshTokenExpiresAt': '2027-01-08T10:00:00Z',
        'sessionId': '00000000-0000-0000-0000-0000000000aa',
        'user': {'id': '00000000-0000-0000-0000-000000000001', 'email': 'asha@example.com', 'fullName': 'Asha K', 'isSystemAdmin': false},
      };

  /// Login and refresh behave like the server: each refresh issues new tokens; requests need the current access token.
  FakeServer() {
    handlers['POST /api/v1/auth/mobile/login'] = (r) {
      final b = jsonDecode(r.body) as Map<String, dynamic>;
      if (b['password'] != 'Correct-Pass-1') return problem(422, 'auth.invalid_credentials', 'Invalid email or password.');
      return json(auth(accessToken, 'refresh-1'));
    };
    handlers['POST /api/v1/auth/mobile/refresh'] = (r) {
      final b = jsonDecode(r.body) as Map<String, dynamic>;
      if (b['refreshToken'] != 'refresh-$refreshes' && !(refreshes == 0 && b['refreshToken'] == 'refresh-1')) {
        return problem(401, 'unauthorized', 'Session expired. Please sign in again.');
      }
      refreshes++;
      accessToken = 'access-${refreshes + 1}';
      return json(auth(accessToken, 'refresh-${refreshes + 1}'));
    };
    handlers['POST /api/v1/auth/logout'] = (_) => http.Response('', 204);
  }

  bool authorized(http.Request r) => r.headers['authorization'] == 'Bearer $accessToken';

  void get(String path, Object Function(http.Request r) body) => handlers['GET $path'] = (r) => json(body(r));
  void post(String path, Object Function(http.Request r) body) => handlers['POST $path'] = (r) => json(body(r));

  MockClient get client => MockClient((r) async {
        requests.add(r);
        final h = handlers['${r.method} ${r.url.path}'];
        if (h == null) return problem(404, 'not_found', 'Not found.');
        if (!r.url.path.startsWith('/api/v1/auth/mobile/') && r.url.path != '/api/v1/mobile/config' && !r.url.path.endsWith('/logout') && !authorized(r)) return http.Response('', 401);
        return h(r);
      });
}
