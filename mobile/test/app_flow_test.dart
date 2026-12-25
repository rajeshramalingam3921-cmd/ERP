import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';
import 'package:rajex_mobile/api/api_client.dart';
import 'package:rajex_mobile/api/rajex_api.dart';
import 'package:rajex_mobile/api/token_store.dart';
import 'package:rajex_mobile/main.dart';
import 'package:rajex_mobile/state/session.dart';

import 'api_client_test.dart' show device;
import 'fake_server.dart';

const co = '11111111-1111-1111-1111-111111111111';
const jid = '22222222-2222-2222-2222-222222222222';
const base = '/api/v1/companies/$co';

Map<String, dynamic> item({String status = 'PendingApproval', bool mine = false}) => {
      'kind': 'journals', 'kindLabel': 'Journal', 'id': jid, 'reference': 'JV-0007', 'date': '2026-12-01', 'title': 'Owner capital',
      'subtitle': null, 'amount': 125000.5, 'status': status, 'branchCode': 'HO', 'createdByName': 'Ravi', 'createdAt': '2026-12-01T09:00:00Z',
      'createdByMe': mine, 'attachmentType': 'Journal',
    };

Map<String, dynamic> detail([String status = 'PendingApproval', List<Map<String, String>> extra = const []]) => {
      'item': item(status: status),
      'fields': [{'label': 'Total debit', 'value': '₹1,25,000.50'}, ...extra],
      'lines': [
        {'description': '1121 · Bank', 'detail': null, 'amount': 125000.5},
        {'description': '3100 · Capital', 'detail': null, 'amount': -125000.5},
      ],
    };

FakeServer server({int companies = 1}) {
  final s = FakeServer();
  s.get('/api/v1/auth/me', (_) => {
        'user': {'id': 'u', 'email': 'asha@example.com', 'fullName': 'Asha K', 'isSystemAdmin': false},
        'companies': [
          for (var i = 0; i < companies; i++)
            {'id': i == 0 ? co : '33333333-3333-3333-3333-33333333333$i', 'code': 'C$i', 'name': i == 0 ? 'Rajex Traders' : 'Other Co $i',
             'permissions': ['company.view', 'journal.approve'], 'allBranches': true},
        ],
      });
  s.get(base, (_) => {'id': co, 'financialYearStartMonth': 4});
  s.get('$base/reports/executive', (r) => {
        'from': r.url.queryParameters['from'], 'to': r.url.queryParameters['to'],
        'finance': {'cashAndBankTotal': 250000, 'receivables': 82000, 'payables': 41000, 'income': 500000, 'expenses': 320000, 'netProfit': 180000, 'previousNetProfit': 150000},
        'sales': null, 'purchases': null, 'inventory': null,
        'approvals': [{'kind': 'journals', 'label': 'Journals', 'count': 1}], 'notes': [],
      });
  s.get('$base/notifications/summary', (_) => {'unread': 1, 'openRequests': 1, 'latest': []});
  s.get('$base/notifications', (_) => {
        'page': {'items': [{'id': 'n1', 'kind': 'ApprovalRequest', 'event': 'journal.submitted', 'title': 'Journal JV-0007 awaits your approval',
                            'body': 'Owner capital', 'link': 'journals/$jid', 'createdAt': '2026-12-01T09:00:00Z', 'readAt': null, 'resolvedAt': null}],
                 'page': 1, 'pageSize': 30, 'total': 1},
        'unread': 1,
      });
  s.post('$base/notifications/n1/read', (_) => {});
  s.get('$base/approvals', (_) => {'items': [item()], 'webOnly': [{'kind': 'budgets', 'label': 'Budgets', 'count': 2}], 'truncated': false});
  s.get('$base/approvals/journals/$jid', (_) => detail());
  s.get('$base/attachments', (_) => {'items': [], 'canAttach': false, 'storageConfigured': true, 'maxBytes': 10485760, 'allowedExtensions': ['.pdf']});
  return s;
}

Future<AppSession> pumpApp(WidgetTester tester, FakeServer s, {String? refreshToken, Future<void> Function()? onSignedOut}) async {
  final client = ApiClient(baseUrl: Uri.parse('https://erp.example.com'), store: MemoryTokenStore(refreshToken: refreshToken), device: device, httpClient: s.client);
  final session = AppSession(RajexApi(client), onSignedOut: onSignedOut);
  await tester.pumpWidget(RajexApp(session: session));
  await session.start();
  await tester.pumpAndSettle();
  return session;
}

Future<void> signIn(WidgetTester tester) async {
  await tester.enterText(find.byKey(const Key('email')), 'asha@example.com');
  await tester.enterText(find.byKey(const Key('password')), 'Correct-Pass-1');
  await tester.tap(find.byKey(const Key('sign-in')));
  await tester.pumpAndSettle();
}

void main() {
  testWidgets('sign in, see the dashboard, sign out', (tester) async {
    final s = server();
    await pumpApp(tester, s);
    expect(find.text('Sign in'), findsWidgets);

    await tester.enterText(find.byKey(const Key('email')), 'asha@example.com');
    await tester.enterText(find.byKey(const Key('password')), 'wrong');
    await tester.tap(find.byKey(const Key('sign-in')));
    await tester.pumpAndSettle();
    expect(find.text('Invalid email or password.'), findsOneWidget);

    await signIn(tester);
    expect(find.text('Rajex Traders'), findsOneWidget); // one company: chosen automatically
    expect(find.text('₹2,50,000.00'), findsOneWidget);
    expect(find.text('1 waiting for your approval'), findsOneWidget);
    // The dashboard asked for the financial year to date (April start).
    final q = s.requests.lastWhere((r) => r.url.path.endsWith('/reports/executive')).url.queryParameters;
    expect(q['from']!.substring(5), '04-01');

    await tester.tap(find.byKey(const Key('menu')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Sign out'));
    await tester.pumpAndSettle();
    expect(find.text('You have signed out.'), findsOneWidget);
    expect(s.requests.any((r) => r.url.path == '/api/v1/auth/logout'), isTrue);
  });

  testWidgets('two-factor sign-in asks for a code or a recovery code, and an expired step returns to the password', (tester) async {
    final s = server();
    var challenges = 0;
    s.handlers['POST /api/v1/auth/mobile/login'] = (_) => FakeServer.json(
        {'twoFactorRequired': true, 'enrolmentRequired': false, 'challengeToken': 'ch-${++challenges}', 'challengeExpiresAt': '2026-12-09T10:05:00Z'});
    s.handlers['POST /api/v1/auth/mobile/2fa/verify'] = (r) {
      final b = jsonDecode(r.body) as Map<String, dynamic>;
      if (b['challengeToken'] == 'ch-1') return FakeServer.problem(422, 'auth.challenge_expired', 'This sign-in has expired or was already used. Enter your password again.');
      if (b['recoveryCode'] == 'ABCDE-FGHJK') return FakeServer.json(FakeServer.auth(s.accessToken, 'refresh-1'));
      if (b['code'] == '123456') return FakeServer.json(FakeServer.auth(s.accessToken, 'refresh-1'));
      return FakeServer.problem(422, 'auth.invalid_code', 'That code is not right. Check the time on your phone and try the newest code.');
    };
    final session = await pumpApp(tester, s);

    // First challenge has expired on the server: back to the password with the server's message.
    await signIn(tester);
    expect(find.text('Two-factor sign-in'), findsOneWidget);
    await tester.enterText(find.byKey(const Key('two-factor-code')), '123456');
    await tester.tap(find.byKey(const Key('verify')));
    await tester.pumpAndSettle();
    expect(find.textContaining('This sign-in has expired'), findsOneWidget);
    expect(find.byKey(const Key('sign-in')), findsOneWidget);

    // Wrong code: the message stays on the code screen; a recovery code then signs in.
    await signIn(tester);
    await tester.enterText(find.byKey(const Key('two-factor-code')), '000000');
    await tester.tap(find.byKey(const Key('verify')));
    await tester.pumpAndSettle();
    expect(find.textContaining('That code is not right'), findsOneWidget);
    expect(session.status, SessionStatus.signedOut);
    await tester.tap(find.byKey(const Key('use-recovery')));
    await tester.pumpAndSettle();
    await tester.enterText(find.byKey(const Key('two-factor-code')), 'ABCDE-FGHJK');
    await tester.tap(find.byKey(const Key('verify')));
    await tester.pumpAndSettle();
    expect(session.status, SessionStatus.signedIn);
    expect(find.text('Rajex Traders'), findsOneWidget);
    final verify = s.requests.lastWhere((r) => r.url.path == '/api/v1/auth/mobile/2fa/verify');
    expect(jsonDecode(verify.body), {'challengeToken': 'ch-2', 'code': null, 'recoveryCode': 'ABCDE-FGHJK'});
  });

  testWidgets('a company that requires two-factor setup: the app shows the server message', (tester) async {
    final s = server();
    s.handlers['POST /api/v1/auth/mobile/login'] = (_) => FakeServer.problem(422, 'auth.two_factor_setup_required',
        'Your company requires two-factor sign-in. Set it up in the web app first (Your account → Two-factor sign-in), then sign in here.');
    await pumpApp(tester, s);
    await signIn(tester);
    expect(find.textContaining('Set it up in the web app first'), findsOneWidget);
  });

  testWidgets('a stored session resumes and offers a choice of companies', (tester) async {
    await pumpApp(tester, server(companies: 2), refreshToken: 'refresh-1');
    expect(find.text('Select a company'), findsOneWidget);
    await tester.tap(find.text('Other Co 1'));
    await tester.pumpAndSettle();
    expect(find.text('Other Co 1'), findsOneWidget);
  });

  testWidgets('reject needs a reason; the decision is sent once', (tester) async {
    final s = server();
    var rejects = 0;
    s.post('$base/approvals/journals/$jid/reject', (r) {
      rejects++;
      expect(jsonDecode(r.body), {'reason': 'Wrong ledger'});
      return detail('Rejected', [{'label': 'Rejection reason', 'value': 'Wrong ledger'}]);
    });
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    await tester.tap(find.text('Approvals'));
    await tester.pumpAndSettle();
    expect(find.text('Budgets: 2'), findsOneWidget); // decided in the web app
    expect(find.text('₹1,25,000.50'), findsOneWidget);
    await tester.tap(find.text('Owner capital'));
    await tester.pumpAndSettle();
    expect(find.text('3100 · Capital'), findsOneWidget);
    expect(find.text('−₹1,25,000.50'), findsOneWidget);
    expect(find.text('No files attached.'), findsOneWidget);

    await tester.tap(find.byKey(const Key('reject')));
    await tester.pumpAndSettle();
    final confirm = find.byKey(const Key('confirm'));
    expect(tester.widget<FilledButton>(confirm).onPressed, isNull); // no reason yet
    await tester.enterText(find.byKey(const Key('decision-text')), 'Wrong ledger');
    await tester.pump();
    await tester.tap(confirm);
    await tester.pumpAndSettle();
    expect(rejects, 1);
    expect(find.text('Rejected'), findsOneWidget);
    expect(find.byKey(const Key('approve')), findsNothing); // no longer pending
  });

  testWidgets('under an approval chain each step is decided on its own', (tester) async {
    Map<String, dynamic> step(int number, String label, String role, bool yourTurn) =>
        {'chain': 'Large journals', 'number': number, 'of': 2, 'label': label, 'roleName': role, 'yourTurn': yourTurn};
    final mine = {...item(), 'step': step(1, 'Department head', 'Approver', true)};
    final next = {...item(), 'step': step(2, 'Finance head', 'Finance Head', false)};
    final s = server();
    s.get('$base/approvals', (_) => {'items': [mine], 'webOnly': [], 'truncated': false});
    s.get('$base/approvals/journals/$jid', (_) => {...detail(), 'item': mine});
    s.post('$base/approvals/journals/$jid/approve', (_) => {...detail(), 'item': next});
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    await tester.tap(find.text('Approvals'));
    await tester.pumpAndSettle();
    expect(find.text('Step 1 of 2: Department head'), findsOneWidget);
    await tester.tap(find.text('Owner capital'));
    await tester.pumpAndSettle();
    expect(find.text('Approve step 1 of 2'), findsOneWidget);
    await tester.tap(find.byKey(const Key('approve')));
    await tester.pumpAndSettle();
    expect(find.text('The document then waits for step 2 of 2.'), findsOneWidget);
    expect(find.text('Approving may post it to the books at once.'), findsNothing);
    await tester.tap(find.byKey(const Key('confirm')));
    await tester.pumpAndSettle();
    expect(find.text('Your approval is recorded. The document now waits for the next step.'), findsOneWidget);
    // It still waits, but for somebody else: nothing to press.
    expect(find.text('Pending approval'), findsOneWidget);
    expect(find.text('Step 2 of 2 waits for someone with the role Finance Head.'), findsOneWidget);
    expect(find.byKey(const Key('approve')), findsNothing);
    expect(find.byKey(const Key('reject')), findsNothing);
  });

  testWidgets('the notification of an amendment opens the amendment, not its purchase order', (tester) async {
    const po = '44444444-4444-4444-4444-444444444444', am = '55555555-5555-5555-5555-555555555555';
    final amendment = {...item(), 'kind': 'po-amendments', 'kindLabel': 'Purchase order amendment', 'id': am, 'reference': 'PO-0003 / 1', 'pageId': po, 'attachmentType': null};
    final s = server();
    var waiting = true;
    s.get('$base/notifications', (_) => {
          'page': {'items': [{'id': 'n1', 'kind': 'ApprovalRequest', 'event': 'purchase_order.amendment_requested', 'title': 'Amendment 1 of purchase order PO-0003 awaits your approval',
                              'body': null, 'link': 'purchase-orders/$po', 'createdAt': '2026-12-01T09:00:00Z', 'readAt': null, 'resolvedAt': null}],
                   'page': 1, 'pageSize': 30, 'total': 1},
          'unread': 1,
        });
    s.get('$base/approvals', (r) => {'items': r.url.queryParameters['kind'] == 'po-amendments' && !waiting ? [] : [amendment], 'webOnly': [], 'truncated': false});
    s.get('$base/approvals/po-amendments/$am', (_) => {...detail(), 'item': amendment});
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    await tester.tap(find.text('Notifications'));
    await tester.pumpAndSettle();
    await tester.tap(find.textContaining('Amendment 1 of purchase order'));
    await tester.pumpAndSettle();
    expect(find.text('Purchase order amendment PO-0003 / 1'), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();
    waiting = false; // decided meanwhile
    await tester.tap(find.textContaining('Amendment 1 of purchase order'));
    await tester.pumpAndSettle();
    expect(find.text('There is nothing to decide here in the app.'), findsOneWidget);
    expect(s.requests.any((r) => r.url.path.contains('/approvals/purchase-orders/')), isFalse);
  });

  testWidgets('approve shows the server refusal when the user prepared the document', (tester) async {
    final s = server();
    s.get('$base/approvals', (_) => {'items': [item(mine: true)], 'webOnly': [], 'truncated': false});
    s.get('$base/approvals/journals/$jid', (_) => {...detail(), 'item': item(mine: true)});
    s.handlers['POST $base/approvals/journals/$jid/approve'] =
        (_) => FakeServer.problem(403, 'forbidden', 'The maker of a journal cannot approve it.');
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    await tester.tap(find.text('Approvals'));
    await tester.pumpAndSettle();
    expect(find.text('You prepared this'), findsOneWidget);
    await tester.tap(find.text('Owner capital'));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('approve')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('confirm')));
    await tester.pumpAndSettle();
    expect(find.text('The maker of a journal cannot approve it.'), findsOneWidget);
    expect(find.text('Pending approval'), findsOneWidget);
  });

  testWidgets('a notification opens its approval and is marked read', (tester) async {
    final s = server();
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    await tester.tap(find.text('Notifications'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Journal JV-0007 awaits your approval'));
    await tester.pumpAndSettle();
    expect(s.requests.any((r) => r.url.path == '$base/notifications/n1/read'), isTrue);
    expect(find.text('Journal JV-0007'), findsOneWidget); // detail screen title
  });

  testWidgets('a session ended elsewhere returns to sign-in', (tester) async {
    final s = server();
    final session = await pumpApp(tester, s, refreshToken: 'refresh-1');
    expect(session.status, SessionStatus.signedIn);
    s.accessToken = 'revoked';
    s.handlers['POST /api/v1/auth/mobile/refresh'] = (_) => FakeServer.problem(401, 'unauthorized', 'Session expired.');
    await tester.tap(find.text('Approvals'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Owner capital')); // the next request finds the session gone
    await tester.pumpAndSettle();
    expect(find.text('Your session has ended. Please sign in again.'), findsOneWidget);
  });

  testWidgets('an outdated app asks for an update', (tester) async {
    final s = server();
    s.handlers['POST /api/v1/auth/mobile/refresh'] = (_) => FakeServer.problem(426, 'app.update_required', 'Update to 2.0.0 or later.');
    await pumpApp(tester, s, refreshToken: 'refresh-1');
    expect(find.text('Update required'), findsOneWidget);
    expect(find.text('Update to 2.0.0 or later.'), findsOneWidget);
  });

  testWidgets('opened files are removed at start, at sign-out and when the session ends', (tester) async {
    var cleared = 0;
    Future<void> clear() async => cleared++;
    final s = server();
    await pumpApp(tester, s, refreshToken: 'refresh-1', onSignedOut: clear);
    expect(cleared, 1); // at start
    await tester.tap(find.byKey(const Key('menu')));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Sign out'));
    await tester.pumpAndSettle();
    expect(cleared, 2);
    await signIn(tester);
    s.accessToken = 'revoked';
    s.handlers['POST /api/v1/auth/mobile/refresh'] = (_) => FakeServer.problem(401, 'unauthorized', 'Session expired.');
    await tester.tap(find.text('Approvals'));
    await tester.pumpAndSettle();
    await tester.tap(find.text('Owner capital'));
    await tester.pumpAndSettle();
    expect(cleared, 3);
  });
}
