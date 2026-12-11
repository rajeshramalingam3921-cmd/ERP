import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:http/testing.dart';
import 'package:rajex_mobile/api/api_client.dart';
import 'package:rajex_mobile/api/token_store.dart';
import 'package:rajex_mobile/config.dart';

import 'fake_server.dart';

const device = DeviceDescription(deviceName: 'Pixel 8', platform: 'android', appVersion: '1.0.0');

ApiClient clientFor(http.Client c, TokenStore store) => ApiClient(baseUrl: Uri.parse('https://erp.example.com'), store: store, device: device, httpClient: c);

void main() {
  group('configuration', () {
    test('requires HTTPS except a local server in a debug build', () {
      expect(AppConfig.resolve('https://erp.example.com/', false).uri.toString(), 'https://erp.example.com');
      expect(AppConfig.resolve('http://erp.example.com', true).error, contains('HTTPS'));
      expect(AppConfig.resolve('http://10.0.2.2:5080', true).uri, isNotNull);
      expect(AppConfig.resolve('http://10.0.2.2:5080', false).error, contains('HTTPS'));
      expect(AppConfig.resolve('', false).error, contains('RAJEX_API_URL'));
      expect(AppConfig.resolve('not a url', false).error, isNotNull);
    });
  });

  test('installation ids are random and accepted by the server', () {
    final a = newInstallationId(), b = newInstallationId();
    expect(a, isNot(b));
    expect(RegExp(r'^[A-Za-z0-9_-]{8,64}$').hasMatch(a), isTrue);
  });

  test('sign-in sends the device and stores only the refresh token', () async {
    final server = FakeServer();
    final store = MemoryTokenStore(installation: 'install-0001');
    final api = clientFor(server.client, store);
    final user = (await api.signIn(' asha@example.com ', 'Correct-Pass-1')).user!;
    expect(user.fullName, 'Asha K');
    expect(store.refreshToken, 'refresh-1');
    final body = jsonDecode(server.requests.single.body) as Map<String, dynamic>;
    expect(body['email'], 'asha@example.com');
    expect(body['device'], {'installationId': 'install-0001', 'deviceName': 'Pixel 8', 'platform': 'android', 'appVersion': '1.0.0'});
  });

  test('two-factor sign-in: no tokens until the code is accepted', () async {
    final server = FakeServer();
    server.handlers['POST /api/v1/auth/mobile/login'] = (_) =>
        FakeServer.json({'twoFactorRequired': true, 'enrolmentRequired': false, 'challengeToken': 'ch-1', 'challengeExpiresAt': '2026-12-09T10:05:00Z'});
    server.handlers['POST /api/v1/auth/mobile/2fa/verify'] = (r) {
      final b = jsonDecode(r.body) as Map<String, dynamic>;
      if (b['challengeToken'] != 'ch-1' || b['code'] != '123456') return FakeServer.problem(422, 'auth.invalid_code', 'That code is not right.');
      return FakeServer.json(FakeServer.auth('access-1', 'refresh-1'));
    };
    final store = MemoryTokenStore();
    final api = clientFor(server.client, store);
    final r = await api.signIn('asha@example.com', 'Correct-Pass-1');
    expect(r.user, isNull);
    expect(r.challenge!.token, 'ch-1');
    expect(store.refreshToken, isNull);
    expect(api.hasAccessToken, isFalse);
    await expectLater(api.verifyTwoFactor(r.challenge!, code: '654321'),
        throwsA(isA<ApiException>().having((e) => e.code, 'code', 'auth.invalid_code')));
    expect(store.refreshToken, isNull);
    final user = await api.verifyTwoFactor(r.challenge!, code: '123 456');
    expect(user.fullName, 'Asha K');
    expect(store.refreshToken, 'refresh-1');
    expect(api.hasAccessToken, isTrue);
  });

  test('a wrong password shows the server message', () async {
    final api = clientFor(FakeServer().client, MemoryTokenStore());
    await expectLater(api.signIn('asha@example.com', 'nope'),
        throwsA(isA<ApiException>().having((e) => e.code, 'code', 'auth.invalid_credentials').having((e) => e.display, 'display', 'Invalid email or password.')));
  });

  test('an expired access token is refreshed once and the request retried', () async {
    final server = FakeServer()..get('/api/v1/auth/me', (_) => {'ok': true});
    final store = MemoryTokenStore();
    final api = clientFor(server.client, store);
    await api.signIn('asha@example.com', 'Correct-Pass-1');
    server.accessToken = 'rotated-on-server'; // the app's token no longer works
    server.handlers['POST /api/v1/auth/mobile/refresh'] = (r) {
      server.refreshes++;
      server.accessToken = 'access-new';
      return FakeServer.json(FakeServer.auth('access-new', 'refresh-new'));
    };
    expect(await api.get('/api/v1/auth/me'), {'ok': true});
    expect(server.refreshes, 1);
    expect(store.refreshToken, 'refresh-new');
    final refreshBody = jsonDecode(server.requests.firstWhere((r) => r.url.path.endsWith('/refresh')).body);
    expect(refreshBody['appVersion'], '1.0.0');
  });

  test('requests that fail together share one refresh', () async {
    final server = FakeServer()..get('/api/v1/auth/me', (_) => {'ok': true});
    final store = MemoryTokenStore(refreshToken: 'refresh-1');
    final api = clientFor(server.client, store);
    final results = await Future.wait([for (var i = 0; i < 5; i++) api.get('/api/v1/auth/me')]);
    expect(results, everyElement({'ok': true}));
    expect(server.refreshes, 1, reason: 'a second refresh with the same token would end the session');
  });

  test('an ended session clears the stored token and tells the app once per failure', () async {
    final server = FakeServer()..get('/api/v1/auth/me', (_) => {'ok': true});
    final store = MemoryTokenStore(refreshToken: 'stolen-or-revoked');
    final api = clientFor(server.client, store);
    var ended = 0;
    api.onSessionEnded = () => ended++;
    await expectLater(api.get('/api/v1/auth/me'), throwsA(isA<SessionEndedException>()));
    expect(store.refreshToken, isNull);
    expect(ended, 1);
    expect(await api.restore(), isFalse);
  });

  test('an outdated app is told to update', () async {
    final server = FakeServer();
    server.handlers['POST /api/v1/auth/mobile/refresh'] =
        (_) => FakeServer.problem(426, 'app.update_required', 'This version of the app is no longer supported. Update to 2.0.0 or later.');
    final api = clientFor(server.client, MemoryTokenStore(refreshToken: 'refresh-1'));
    await expectLater(api.restore(), throwsA(isA<UpdateRequiredException>().having((e) => e.message, 'message', contains('2.0.0'))));
  });

  test('server errors carry the support reference; validation errors list the fields', () async {
    final server = FakeServer();
    server.handlers['GET /boom'] = (_) => FakeServer.problem(500, 'server_error', 'An unexpected error occurred.', correlationId: 'abc123');
    server.handlers['POST /bad'] = (_) => FakeServer.json({'title': 'Validation failed.', 'code': 'validation', 'errors': {'Reason': ['The Reason field is required.']}}, 400);
    final api = clientFor(server.client, MemoryTokenStore());
    await api.signIn('asha@example.com', 'Correct-Pass-1');
    await expectLater(api.get('/boom'), throwsA(isA<ApiException>().having((e) => e.display, 'display', 'An unexpected error occurred. (Reference: abc123)')));
    await expectLater(api.post('/bad'), throwsA(isA<ApiException>().having((e) => e.display, 'display', contains('The Reason field is required.'))));
  });

  test('sign-out forgets the tokens even when the server cannot be reached', () async {
    final store = MemoryTokenStore(refreshToken: 'refresh-1');
    final api = clientFor(MockClient((_) async => throw http.ClientException('offline')), store);
    await api.signOut();
    expect(store.refreshToken, isNull);
    expect(api.hasAccessToken, isFalse);
  });

  test('no network is reported as such', () async {
    final api = clientFor(MockClient((_) async => throw http.ClientException('offline')), MemoryTokenStore());
    await expectLater(api.signIn('a@b.c', 'x'), throwsA(isA<NetworkException>()));
  });
}
