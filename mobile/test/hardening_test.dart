import 'dart:convert';
import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:rajex_mobile/api/api_client.dart';
import 'package:rajex_mobile/api/token_store.dart';

import 'api_client_test.dart' show device;

void main() {
  test('redirects are not followed, so tokens never go to another address', () async {
    // A real HTTP server on the loopback address: the mock client used elsewhere never follows redirects anyway.
    final server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    final seen = <String>[];
    server.listen((req) async {
      seen.add('${req.method} ${req.uri.path} ${req.headers.value('authorization') ?? '-'}');
      final res = req.response;
      if (req.uri.path == '/api/v1/auth/mobile/login') {
        res.headers.contentType = ContentType.json;
        res.write(jsonEncode({
          'accessToken': 'access-1', 'expiresAt': '2026-12-09T10:15:00Z', 'refreshToken': 'refresh-1', 'refreshTokenExpiresAt': '2027-01-08T10:00:00Z',
          'sessionId': 's', 'user': {'id': 'u', 'email': 'a@b.c', 'fullName': 'A'},
        }));
      } else if (req.uri.path == '/api/v1/auth/mobile/refresh') {
        res.statusCode = 307;
        res.headers.set('location', 'http://127.0.0.1:${server.port}/collect');
      } else if (req.uri.path == '/api/v1/data') {
        res.statusCode = 302;
        res.headers.set('location', 'http://127.0.0.1:${server.port}/collect');
      } else {
        res.statusCode = 200;
      }
      await res.close();
    });
    final client = ApiClient(baseUrl: Uri.parse('http://127.0.0.1:${server.port}'), store: MemoryTokenStore(), device: device, httpClient: http.Client());
    try {
      await client.signIn('a@b.c', 'pw');
      await expectLater(client.get('/api/v1/data'), throwsA(isA<ApiException>().having((e) => e.status, 'status', 302)));
      // A redirected refresh keeps the stored token (it is not treated as "signed out") and is not followed either.
      final fresh = ApiClient(baseUrl: client.baseUrl, store: MemoryTokenStore(refreshToken: 'refresh-9'), device: device, httpClient: http.Client());
      await expectLater(fresh.restore(), throwsA(isA<ApiException>().having((e) => e.status, 'status', 307)));
      expect(await fresh.store.readRefreshToken(), 'refresh-9');
      expect(seen.where((s) => s.contains('/collect')), isEmpty);
      expect(seen, contains('GET /api/v1/data Bearer access-1'));
    } finally {
      await server.close(force: true);
    }
  });

  test('unexpected error bodies still give a readable message', () {
    final weird = ApiClient.errorOf(http.Response(jsonEncode({'title': 42, 'code': ['x'], 'errors': {'amount': 'must be positive', 'date': null}}), 400));
    expect(weird.code, 'http_400');
    expect(weird.message, startsWith('The request failed (400).'));
    expect(weird.fieldErrors['amount'], ['must be positive']);
    final html = ApiClient.errorOf(http.Response('<html>Bad gateway</html>', 502));
    expect(html.message, 'The server had a problem. Try again later.');
    final list = ApiClient.errorOf(http.Response('[1,2]', 403));
    expect(list.message, 'You do not have permission for this.');
  });
}
