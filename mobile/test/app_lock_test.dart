import 'package:flutter_test/flutter_test.dart';
import 'package:http/http.dart' as http;
import 'package:material_ui/material_ui.dart';
import 'package:rajex_mobile/api/api_client.dart';
import 'package:rajex_mobile/api/rajex_api.dart';
import 'package:rajex_mobile/api/token_store.dart';
import 'package:rajex_mobile/main.dart';
import 'package:rajex_mobile/security/app_lock.dart';
import 'package:rajex_mobile/security/device_auth.dart';
import 'package:rajex_mobile/security/settings_store.dart';
import 'package:rajex_mobile/state/session.dart';

import 'api_client_test.dart' show device;
import 'app_flow_test.dart' show server, signIn;

/// The device's prompt: answers from a queue (default: the user cancels).
class FakeAuth implements DeviceAuth {
  FakeAuth({this.available = true});
  bool available;
  final answers = <UnlockResult>[];
  int prompts = 0;
  @override
  Future<bool> isAvailable() async => available;
  @override
  Future<UnlockResult> authenticate(String reason) async {
    prompts++;
    return answers.isEmpty ? UnlockResult.cancelled : answers.removeAt(0);
  }
}

void main() {
  var now = DateTime(2026, 12, 9, 10);
  DateTime clock() => now;
  setUp(() => now = DateTime(2026, 12, 9, 10));

  Future<AppLock> newLock({MobilePolicy policy = const MobilePolicy(), bool available = true, MemorySettingsStore? settings}) async {
    final l = AppLock(auth: FakeAuth(available: available), settings: settings ?? MemorySettingsStore(), clock: clock);
    await l.load(policy);
    return l;
  }

  group('lock rules', () {
    test('on by default where the device has a screen lock; a cold start is locked', () async {
      final l = await newLock();
      expect(l.enabled, isTrue);
      expect(l.locked, isTrue);
      expect(l.minutes, 5);
      final none = await newLock(available: false);
      expect(none.enabled, isFalse);
      expect(none.locked, isFalse);
      expect(none.blocked, isFalse);
    });

    test('locks after the chosen time away, not before', () async {
      final l = await newLock();
      l.signedIn();
      l.background();
      now = now.add(const Duration(minutes: 4, seconds: 59));
      l.foreground();
      expect(l.locked, isFalse);
      l.background();
      now = now.add(const Duration(minutes: 5));
      l.foreground();
      expect(l.locked, isTrue);
    });

    test('locks after the chosen time without a touch while open', () async {
      final l = await newLock();
      l.signedIn();
      now = now.add(const Duration(minutes: 4));
      l.touch();
      now = now.add(const Duration(minutes: 4));
      l.tick();
      expect(l.locked, isFalse);
      now = now.add(const Duration(minutes: 1));
      l.tick();
      expect(l.locked, isTrue);
    });

    test('"immediately" locks on every return, and after a minute idle', () async {
      final l = await newLock();
      await l.setMinutes(0);
      l.signedIn();
      l.background();
      l.foreground();
      expect(l.locked, isTrue);
      final auth = l.auth as FakeAuth;
      auth.answers.add(UnlockResult.success);
      await l.unlock();
      now = now.add(const Duration(seconds: 59));
      l.tick();
      expect(l.locked, isFalse);
      now = now.add(const Duration(seconds: 1));
      l.tick();
      expect(l.locked, isTrue);
    });

    test('the system prompt pausing the app does not lock it again', () async {
      final l = await newLock();
      await l.setMinutes(0);
      final auth = l.auth as FakeAuth;
      auth.answers.add(UnlockResult.success);
      final pending = l.unlock(); // busy while the prompt is shown
      l.background();
      l.foreground();
      await pending;
      expect(l.locked, isFalse);
    });

    test('unlock outcomes', () async {
      final l = await newLock();
      final auth = l.auth as FakeAuth;
      await l.unlock(); // cancelled
      expect(l.locked, isTrue);
      expect(l.message, isNull);
      auth.answers.add(UnlockResult.failed);
      await l.unlock();
      expect(l.message, 'Not recognised. Try again.');
      auth.answers.add(UnlockResult.lockedOut);
      await l.unlock();
      expect(l.message, startsWith('Too many attempts.'));
      auth.answers.add(UnlockResult.notSet); // screen lock removed: stays locked
      await l.unlock();
      expect(l.locked, isTrue);
      expect(l.available, isFalse);
      auth.available = true;
      await l.recheck();
      auth.answers.add(UnlockResult.success);
      await l.unlock();
      expect(l.locked, isFalse);
    });

    test('turning the lock off needs the device authentication and is remembered', () async {
      final settings = MemorySettingsStore();
      final l = await newLock(settings: settings);
      final auth = l.auth as FakeAuth;
      expect(await l.setEnabled(false), isFalse); // cancelled
      expect(l.enabled, isTrue);
      auth.answers.add(UnlockResult.success);
      expect(await l.setEnabled(false), isTrue);
      expect(l.enabled, isFalse);
      final again = await newLock(settings: settings);
      expect(again.enabled, isFalse);
      expect(again.locked, isFalse);
    });

    test('a required lock cannot be turned off, and blocks a device without a screen lock', () async {
      final settings = MemorySettingsStore()..values['lock.enabled'] = 'false';
      const policy = MobilePolicy(requireAppLock: true, appLockMinutes: 2);
      final l = await newLock(policy: policy, settings: settings);
      expect(l.enabled, isTrue); // the user's earlier "off" does not count
      expect(l.locked, isTrue);
      (l.auth as FakeAuth).answers.add(UnlockResult.success);
      expect(await l.setEnabled(false), isFalse);
      expect((l.auth as FakeAuth).prompts, 0);
      // The deployment's maximum wins over the user's longer choice.
      await l.setMinutes(15);
      expect(l.minutes, 2);
      expect(l.minuteChoices, [0, 1]);
      final none = await newLock(policy: policy, available: false);
      expect(none.blocked, isTrue);
    });

    test('the last known policy is kept for offline starts', () async {
      final settings = MemorySettingsStore();
      final l = await newLock(settings: settings);
      await l.applyPolicy(MobilePolicy.fromJson({'requireAppLock': true, 'appLockMinutes': 90, 'allowScreenshots': true}));
      final cached = await l.cachedPolicy();
      expect(cached.requireAppLock, isTrue);
      expect(cached.appLockMinutes, 60);
      expect(cached.allowScreenshots, isTrue);
      expect((await AppLock(auth: FakeAuth(), settings: MemorySettingsStore()).cachedPolicy()).allowScreenshots, isFalse);
    });
  });

  group('lock screens', () {
    Future<(AppSession, FakeAuth)> pump(WidgetTester tester, {String? refreshToken = 'refresh-1', MobilePolicy policy = const MobilePolicy(), bool available = true, List<UnlockResult> answers = const []}) async {
      final s = server();
      final auth = FakeAuth(available: available)..answers.addAll(answers);
      final lock = AppLock(auth: auth, settings: MemorySettingsStore(), clock: clock);
      await lock.load(policy);
      final client = ApiClient(baseUrl: Uri.parse('https://erp.example.com'), store: MemoryTokenStore(refreshToken: refreshToken), device: device, httpClient: s.client);
      final session = AppSession(RajexApi(client), lock: lock);
      await tester.pumpWidget(RajexApp(session: session));
      await session.start();
      await tester.pumpAndSettle();
      return (session, auth);
    }

    testWidgets('a resumed session opens behind the lock and the prompt appears at once', (tester) async {
      final (_, auth) = await pump(tester);
      expect(find.byKey(const Key('lock-screen')), findsOneWidget);
      expect(auth.prompts, 1); // asked straight away, the user cancelled
      expect(find.text('Rajex Traders'), findsOneWidget); // the app is underneath, kept in its state ...
      expect(find.text('Rajex Traders').hitTestable(), findsNothing); // ... but cannot be seen or touched
      auth.answers.add(UnlockResult.success);
      await tester.tap(find.byKey(const Key('unlock')));
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('lock-screen')), findsNothing);
      expect(find.text('Rajex Traders').hitTestable(), findsOneWidget);
    });

    testWidgets('signing in with the password does not ask again', (tester) async {
      final (_, auth) = await pump(tester, refreshToken: null);
      await signIn(tester);
      expect(find.byKey(const Key('lock-screen')), findsNothing);
      expect(auth.prompts, 0);
    });

    testWidgets('leaving the app covers it; coming back after the time away locks it', (tester) async {
      await pump(tester, answers: [UnlockResult.success]);
      expect(find.byKey(const Key('lock-screen')), findsNothing);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
      await tester.pump();
      expect(find.byKey(const Key('privacy-cover')), findsOneWidget);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.hidden);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.paused);
      now = now.add(const Duration(minutes: 6));
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.hidden);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.inactive);
      tester.binding.handleAppLifecycleStateChanged(AppLifecycleState.resumed);
      await tester.pumpAndSettle();
      expect(find.byKey(const Key('privacy-cover')), findsNothing);
      expect(find.byKey(const Key('lock-screen')), findsOneWidget);
    });

    testWidgets('the lock screen can sign out', (tester) async {
      final (session, _) = await pump(tester);
      await tester.tap(find.byKey(const Key('lock-sign-out')));
      await tester.pumpAndSettle();
      expect(session.status, SessionStatus.signedOut);
      expect(find.byKey(const Key('lock-screen')), findsNothing);
      expect(find.text('You have signed out.'), findsOneWidget);
    });

    testWidgets('a required lock on a device without a screen lock blocks the app', (tester) async {
      await pump(tester, policy: const MobilePolicy(requireAppLock: true), available: false);
      expect(find.byKey(const Key('lock-required')), findsOneWidget);
      expect(find.text('Set a screen lock'), findsOneWidget);
    });

    testWidgets('security settings: choose the time, turn off with the device authentication', (tester) async {
      final (session, auth) = await pump(tester, answers: [UnlockResult.success]);
      await tester.tap(find.byKey(const Key('menu')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Security'));
      await tester.pumpAndSettle();
      expect(find.text('Screenshots blocked'), findsOneWidget);
      expect(find.byKey(const Key('lock-after-15')), findsNothing); // above the deployment's 5-minute maximum
      await tester.tap(find.byKey(const Key('lock-after-1')));
      await tester.pumpAndSettle();
      expect(session.lock.minutes, 1);

      await tester.tap(find.byKey(const Key('lock-switch'))); // the user cancels the prompt: stays on
      await tester.pumpAndSettle();
      expect(session.lock.enabled, isTrue);
      auth.answers.add(UnlockResult.success);
      await tester.tap(find.byKey(const Key('lock-switch')));
      await tester.pumpAndSettle();
      expect(session.lock.enabled, isFalse);
      expect(auth.prompts, 3);
      expect(find.byKey(const Key('lock-after-1')), findsNothing);
    });

    testWidgets('a required lock shows as required and cannot be switched', (tester) async {
      await pump(tester, policy: const MobilePolicy(requireAppLock: true), answers: [UnlockResult.success]);
      await tester.tap(find.byKey(const Key('menu')));
      await tester.pumpAndSettle();
      await tester.tap(find.text('Security'));
      await tester.pumpAndSettle();
      expect(find.text('Required by your organisation.'), findsOneWidget);
      expect(tester.widget<SwitchListTile>(find.byKey(const Key('lock-switch'))).onChanged, isNull);
    });
  });

  test('the server policy is read without signing in and applied', () async {
    final s = server();
    s.get('/api/v1/mobile/config', (_) => {'minimumAppVersion': null, 'accessTokenMinutes': 15, 'sessionDays': 90, 'serverTime': '2026-12-09T10:00:00Z',
          'requireAppLock': true, 'appLockMinutes': 1, 'allowScreenshots': false});
    final api = RajexApi(ApiClient(baseUrl: Uri.parse('https://erp.example.com'), store: MemoryTokenStore(), device: device, httpClient: s.client));
    final settings = MemorySettingsStore();
    final lock = AppLock(auth: FakeAuth(), settings: settings);
    await lock.load(const MobilePolicy());
    await refreshPolicy(api, lock);
    expect(lock.required, isTrue);
    expect(lock.minutes, 1);
    expect(s.requests.single.headers['authorization'], isNull);
    expect((await lock.cachedPolicy()).requireAppLock, isTrue);
    // Offline: the cached policy stays.
    s.handlers.clear();
    final offline = RajexApi(ApiClient(baseUrl: Uri.parse('https://erp.example.com'), store: MemoryTokenStore(), device: device,
        httpClient: MockClientThrowing()));
    await refreshPolicy(offline, lock);
    expect(lock.required, isTrue);
  });
}

class MockClientThrowing extends http.BaseClient {
  @override
  Future<http.StreamedResponse> send(http.BaseRequest request) => throw http.ClientException('offline');
}
