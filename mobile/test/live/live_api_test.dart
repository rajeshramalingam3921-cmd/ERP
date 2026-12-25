// The app's own API code against a running RAJEX API (not a scripted server): checks that every model the screens use
// parses what the real server sends, and that the server's rules reach the app as the screens expect.
//
// Runs only with a server and its administrator; use an empty test database, never production:
//   RAJEX_LIVE_API=http://localhost:5080 RAJEX_LIVE_ADMIN_EMAIL=... RAJEX_LIVE_ADMIN_PASSWORD=... flutter test test/live
// Optional: RAJEX_LIVE_MIN_VERSION when the server runs with Mobile__MinimumAppVersion.
//
// Plain test() only: widget tests replace HTTP with a stub.
import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:rajex_mobile/api/api_client.dart';
import 'package:rajex_mobile/api/rajex_api.dart';
import 'package:rajex_mobile/api/token_store.dart';

final env = Platform.environment;
final base = env['RAJEX_LIVE_API'];
final skip = base == null || env['RAJEX_LIVE_ADMIN_EMAIL'] == null ? 'RAJEX_LIVE_API and RAJEX_LIVE_ADMIN_* not set' : null;
const password = 'Live-Test-Pass-1';

RajexApi app(String name, {String version = '9.0.0', TokenStore? store}) => RajexApi(ApiClient(
      baseUrl: Uri.parse(base!),
      store: store ?? MemoryTokenStore(),
      device: DeviceDescription(deviceName: name, platform: 'android', appVersion: version),
      httpClient: http.Client(),
    ));

String d(DateTime t) => '${t.year}-${t.month.toString().padLeft(2, '0')}-${t.day.toString().padLeft(2, '0')}';

void main() {
  late RajexApi admin, accountant, approver;
  late String co, approverId, branch, j1, j2;
  late Map<String, String> accounts, roles;
  final today = DateTime.now();
  final fyStart = DateTime(today.month >= 4 ? today.year : today.year - 1, 4, 1);
  final run = DateTime.now().millisecondsSinceEpoch.toRadixString(36).toUpperCase();
  final approverStore = MemoryTokenStore();
  var approverEnded = 0;

  Future<String> journal(RajexApi maker, double amount, String narration) async {
    final j = await maker.client.post('/api/v1/companies/$co/journals', {
      'branchId': branch, 'journalDate': d(today), 'narration': narration, 'type': 'Manual',
      'lines': [
        {'accountId': accounts['1121'], 'debit': amount, 'credit': 0},
        {'accountId': accounts['3100'], 'debit': 0, 'credit': amount},
      ],
    }) as Map<String, dynamic>;
    await maker.client.post('/api/v1/companies/$co/journals/${j['id']}/submit');
    return j['id'] as String;
  }

  group('live API', skip: skip, () {
    test('reads the app policy before signing in, then signs in as a device', () async {
      admin = app('Live test admin');
      final p = await admin.policy();
      expect(p.appLockMinutes, inInclusiveRange(1, 60));
      await admin.client.signIn(env['RAJEX_LIVE_ADMIN_EMAIL']!, env['RAJEX_LIVE_ADMIN_PASSWORD']!);
      final me = await admin.me();
      expect(me.email.toLowerCase(), env['RAJEX_LIVE_ADMIN_EMAIL']!.toLowerCase());
    });

    test('wrong password: a readable message, no session', () async {
      final a = app('Live test wrong password');
      await expectLater(a.client.signIn(env['RAJEX_LIVE_ADMIN_EMAIL']!, 'not-the-password'),
          throwsA(isA<ApiException>().having((e) => e.code, 'code', 'auth.invalid_credentials').having((e) => e.message, 'message', 'Invalid email or password.')));
      expect(await a.client.store.readRefreshToken(), isNull);
    });

    test('sets up a company with an accountant and an approver', () async {
      final c = await admin.client.post('/api/v1/companies', {
        'code': 'M$run', 'name': 'Mobile live $run', 'stateCode': '33', 'requireJournalApproval': true, 'firstFinancialYearStart': d(fyStart),
      }) as Map<String, dynamic>;
      co = c['id'] as String;
      branch = ((await admin.client.get('/api/v1/companies/$co/branches')) as List).first['id'] as String;
      accounts = {for (final a in (await admin.client.get('/api/v1/companies/$co/accounts')) as List) a['code'] as String: a['id'] as String};
      roles = {for (final r in (await admin.client.get('/api/v1/companies/$co/roles')) as List) r['name'] as String: r['id'] as String};
      Future<String> user(String role) async {
        final email = '${role.toLowerCase()}.$run@live.test'.toLowerCase();
        await admin.client.post('/api/v1/companies/$co/users', {
          'email': email, 'fullName': 'Live $role', 'initialPassword': password, 'roles': [{'roleId': roles[role]}],
        });
        return email;
      }
      final accEmail = await user('Accountant');
      final appEmail = await user('Approver');
      accountant = app('Live accountant phone');
      await accountant.client.signIn(accEmail, password);
      approver = app('Live approver phone', store: approverStore);
      approver.client.onSessionEnded = () => approverEnded++;
      approverId = (await approver.client.signIn(appEmail, password)).user!.id;
      expect((await approver.me()).companies.single.id, co);
    });

    test('the approver sees the submitted journal with its details', () async {
      j1 = await journal(accountant, 5000, 'Live capital $run');
      final inbox = await approver.approvals(co);
      final item = inbox.items.singleWhere((i) => i.id == j1);
      expect(item.kind, 'journals');
      expect(item.isPending, isTrue);
      expect(item.createdByMe, isFalse);
      expect(item.amount, 5000);
      final detail = await approver.approval(co, 'journals', j1);
      expect(detail.lines, hasLength(2));
      expect(detail.lines.first.amount, 5000);
      expect(detail.fields.any((f) => f.value == '₹5,000.00'), isTrue);
      // The accountant may not approve journals: nothing to decide.
      expect((await accountant.approvals(co)).items.where((i) => i.id == j1), isEmpty);
    });

    test('attachments: one added by the office is opened on the phone', () async {
      final list = await admin.attachments(co, 'Journal', j1);
      if (!list.storageConfigured) {
        markTestSkipped('The server has no file storage configured.');
        return;
      }
      final bytes = Uint8List.fromList(utf8.encode('%PDF-1.4\n% live test $run\n'));
      await admin.uploadAttachment(co, 'Journal', j1, 'voucher-$run.pdf', bytes, description: 'Bank voucher');
      final seen = await approver.attachments(co, 'Journal', j1);
      final a = seen.items.singleWhere((x) => x.fileName == 'voucher-$run.pdf');
      final file = await approver.downloadAttachment(co, a.id);
      expect(file.bytes, bytes);
      expect(file.fileName, 'voucher-$run.pdf');
    });

    test('the server refuses a decision the rules do not allow, with its own message', () async {
      j2 = await journal(admin, 750, 'Live own entry $run');
      await expectLater(admin.approve(co, 'journals', j2),
          throwsA(isA<ApiException>().having((e) => e.status, 'status', 403).having((e) => e.message, 'message', isNotEmpty)));
      await expectLater(approver.reject(co, 'journals', j2, '  '),
          throwsA(isA<ApiException>().having((e) => e.status, 'status', 400).having((e) => e.code, 'code', 'validation')));
      final rejected = await approver.reject(co, 'journals', j2, 'Wrong ledger');
      expect(rejected.item.status, 'Draft'); // a rejected journal goes back to its preparer
      expect(rejected.item.isPending, isFalse);
      expect(rejected.fields.where((f) => f.label == 'Rejection reason').single.value, 'Wrong ledger');
    });

    test('approving posts once, also when the answer is lost and the app retries', () async {
      final first = await approver.approve(co, 'journals', j1, note: 'Checked with the bank');
      expect(first.item.status, 'Posted');
      final retry = await approver.approve(co, 'journals', j1);
      expect(retry.item.status, 'Posted');
      expect((await approver.approvals(co)).items.where((i) => i.id == j1), isEmpty);
      final tb = await admin.client.get('/api/v1/companies/$co/reports/trial-balance', query: {'from': d(fyStart), 'to': d(today)}) as Map<String, dynamic>;
      final bank = (tb['rows'] as List).cast<Map<String, dynamic>>().where((r) => r['code'] == '1121').toList();
      expect(bank, hasLength(1));
      expect(bank.single['periodDebit'], 5000); // once, not twice
    });

    test('the dashboard parses and includes the posted entry', () async {
      final s = await admin.dashboard(co, fyStart, today);
      expect(s.finance, isNotNull);
      expect(s.finance!['cashAndBankTotal'], 5000);
    });

    test('an approval chain asks for its steps one after another', () async {
      await admin.client.post('/api/v1/companies/$co/workflows', {
        'documentType': 'Journal', 'name': 'Large journals', 'minAmount': 100000, 'maxAmount': null, 'isActive': true,
        'steps': [
          {'stepOrder': 1, 'roleId': roles['Approver'], 'label': 'Department head'},
          {'stepOrder': 2, 'roleId': roles['Administrator'], 'label': 'Managing director'},
        ],
      });
      final j = await journal(accountant, 250000, 'Live chain $run');
      final first = (await approver.approvals(co)).items.singleWhere((i) => i.id == j);
      expect((first.step!.number, first.step!.of, first.step!.label, first.step!.yourTurn), (1, 2, 'Department head', true));
      // The person of the last step cannot go first.
      expect((await admin.approvals(co)).items.where((i) => i.id == j), isEmpty);
      await expectLater(admin.approve(co, 'journals', j), throwsA(isA<ApiException>().having((e) => e.status, 'status', 403)));
      final between = await approver.approve(co, 'journals', j, note: 'Agreed');
      expect(between.item.isPending, isTrue);
      expect((between.item.step!.number, between.item.step!.yourTurn), (2, false));
      expect((await approver.approvals(co)).items.where((i) => i.id == j), isEmpty);
      expect((await admin.approvals(co)).items.singleWhere((i) => i.id == j).step!.yourTurn, isTrue);
      final last = await admin.approve(co, 'journals', j);
      expect(last.item.status, 'Posted');
    });

    test('the approver is notified and can mark it read', () async {
      // The worker reads each document as it is when it runs (every 15 s by default), so the request must still be open.
      final j3 = await journal(accountant, 300, 'Live pending $run');
      final deadline = DateTime.now().add(const Duration(seconds: 45));
      while (true) {
        final page = await approver.notifications(co);
        final n = page.items.where((x) => x.approvalTarget(RajexApi.approvalKinds)?.id == j3).firstOrNull;
        if (n != null) {
          final before = await approver.unreadCount(co);
          if (n.readAt == null) {
            await approver.markRead(co, n.id);
            expect(await approver.unreadCount(co), before - 1);
          }
          break;
        }
        if (DateTime.now().isAfter(deadline)) fail('No notification for the journal within 45 s');
        await Future<void>.delayed(const Duration(seconds: 2));
      }
    }, timeout: const Timeout(Duration(seconds: 90)));

    test('an administrator signing the approver out ends the app session within seconds', () async {
      final sessions = await approver.sessions();
      expect(sessions.where((s) => s['deviceName'] == 'Live approver phone' && s['current'] == true), hasLength(1));
      await admin.client.post('/api/v1/companies/$co/users/$approverId/sessions/revoke');
      final deadline = DateTime.now().add(const Duration(seconds: 20));
      while (true) {
        try {
          await approver.me();
        } on SessionEndedException {
          break;
        }
        if (DateTime.now().isAfter(deadline)) fail('The app could still call the API 20 s after the sign-out');
        await Future<void>.delayed(const Duration(seconds: 1));
      }
      expect(approverEnded, 1);
      expect(await approverStore.readRefreshToken(), isNull);
    }, timeout: const Timeout(Duration(seconds: 60)));

    test('an outdated app is asked to update', () async {
      final min = env['RAJEX_LIVE_MIN_VERSION'];
      if (min == null) {
        markTestSkipped('RAJEX_LIVE_MIN_VERSION not set');
        return;
      }
      await expectLater(app('Live old app', version: '0.0.1').client.signIn(env['RAJEX_LIVE_ADMIN_EMAIL']!, env['RAJEX_LIVE_ADMIN_PASSWORD']!),
          throwsA(isA<UpdateRequiredException>().having((e) => e.message, 'message', contains(min))));
    });

    test('two-factor sign-in: the app answers the challenge with a code from the authenticator', () async {
      final email = 'twofactor.$run@live.test'.toLowerCase();
      await admin.client.post('/api/v1/companies/$co/users', {
        'email': email, 'fullName': 'Live two-factor', 'initialPassword': password, 'roles': [{'roleId': roles['Viewer']}],
      });
      // Turned on from the app's own client here; users normally do it on the web account page.
      final setupApp = app('Live 2FA setup');
      await setupApp.client.signIn(email, password);
      final setup = await setupApp.client.post('/api/v1/auth/2fa/setup', {'password': password}) as Map<String, dynamic>;
      final secret = base32Decode(setup['secret'] as String);
      final step = DateTime.now().millisecondsSinceEpoch ~/ 30000;
      await setupApp.client.post('/api/v1/auth/2fa/enable', {'code': totp(secret, step - 1)});

      final phone = app('Live 2FA phone');
      final first = await phone.client.signIn(email, password);
      expect(first.user, isNull);
      expect(await phone.client.store.readRefreshToken(), isNull);
      await expectLater(phone.client.verifyTwoFactor(first.challenge!, code: totp(secret, step - 1)), // already used: refused
          throwsA(isA<ApiException>().having((e) => e.code, 'code', 'auth.invalid_code')));
      final user = await phone.client.verifyTwoFactor(first.challenge!, code: totp(secret, step));
      expect(user.email, email);
      expect(await phone.client.store.readRefreshToken(), isNotNull);
      expect((await phone.me()).companies.single.id, co);
    });

    tearDownAll(() async {
      try {
        await admin.client.signOut();
      } catch (_) {}
    });
  });
}

// ------------------------------------------------------------------ TOTP (RFC 6238) for the live test, as an authenticator app computes it

List<int> base32Decode(String s) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  var bits = 0, value = 0;
  final out = <int>[];
  for (final ch in s.replaceAll(' ', '').toUpperCase().split('')) {
    value = (value << 5) | alphabet.indexOf(ch);
    bits += 5;
    if (bits >= 8) {
      out.add((value >> (bits - 8)) & 0xff);
      bits -= 8;
    }
  }
  return out;
}

String totp(List<int> key, int step) {
  final counter = List<int>.generate(8, (i) => (step >> (8 * (7 - i))) & 0xff);
  final h = _hmacSha1(key, counter);
  final o = h[19] & 0x0f;
  final v = ((h[o] & 0x7f) << 24) | (h[o + 1] << 16) | (h[o + 2] << 8) | h[o + 3];
  return (v % 1000000).toString().padLeft(6, '0');
}

List<int> _hmacSha1(List<int> key, List<int> message) {
  var k = key.length > 64 ? _sha1(key) : key;
  k = [...k, ...List.filled(64 - k.length, 0)];
  final inner = _sha1([...k.map((b) => b ^ 0x36), ...message]);
  return _sha1([...k.map((b) => b ^ 0x5c), ...inner]);
}

List<int> _sha1(List<int> data) {
  int rotl(int x, int n) => ((x << n) | (x >> (32 - n))) & 0xffffffff;
  final ml = data.length * 8;
  final msg = [...data, 0x80];
  while (msg.length % 64 != 56) {
    msg.add(0);
  }
  for (var i = 7; i >= 0; i--) {
    msg.add((ml >> (8 * i)) & 0xff);
  }
  var h0 = 0x67452301, h1 = 0xEFCDAB89, h2 = 0x98BADCFE, h3 = 0x10325476, h4 = 0xC3D2E1F0;
  for (var c = 0; c < msg.length; c += 64) {
    final w = List<int>.filled(80, 0);
    for (var i = 0; i < 16; i++) {
      w[i] = (msg[c + 4 * i] << 24) | (msg[c + 4 * i + 1] << 16) | (msg[c + 4 * i + 2] << 8) | msg[c + 4 * i + 3];
    }
    for (var i = 16; i < 80; i++) {
      w[i] = rotl(w[i - 3] ^ w[i - 8] ^ w[i - 14] ^ w[i - 16], 1);
    }
    var a = h0, b = h1, cc = h2, d = h3, e = h4;
    for (var i = 0; i < 80; i++) {
      final int f, k;
      if (i < 20) { f = (b & cc) | ((~b & 0xffffffff) & d); k = 0x5A827999; }
      else if (i < 40) { f = b ^ cc ^ d; k = 0x6ED9EBA1; }
      else if (i < 60) { f = (b & cc) | (b & d) | (cc & d); k = 0x8F1BBCDC; }
      else { f = b ^ cc ^ d; k = 0xCA62C1D6; }
      final t = (rotl(a, 5) + f + e + k + w[i]) & 0xffffffff;
      e = d; d = cc; cc = rotl(b, 30); b = a; a = t;
    }
    h0 = (h0 + a) & 0xffffffff; h1 = (h1 + b) & 0xffffffff; h2 = (h2 + cc) & 0xffffffff; h3 = (h3 + d) & 0xffffffff; h4 = (h4 + e) & 0xffffffff;
  }
  return [for (final h in [h0, h1, h2, h3, h4]) for (var i = 3; i >= 0; i--) (h >> (8 * i)) & 0xff];
}
