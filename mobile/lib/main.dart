import 'dart:async';
import 'dart:io' show Platform;

import 'package:device_info_plus/device_info_plus.dart';
import 'package:material_ui/material_ui.dart';
import 'package:package_info_plus/package_info_plus.dart';

import 'api/api_client.dart';
import 'api/rajex_api.dart';
import 'api/token_store.dart';
import 'config.dart';
import 'screens/company_screen.dart';
import 'security/app_lock.dart';
import 'security/device_auth.dart';
import 'security/lock_gate.dart';
import 'security/screen_guard.dart';
import 'security/settings_store.dart';
import 'screens/home_screen.dart';
import 'screens/login_screen.dart';
import 'state/session.dart';
import 'util/file_cache.dart';
import 'widgets/common.dart';

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  final config = AppConfig.resolve();
  if (config.uri == null) {
    runApp(MessageApp(title: 'Not configured', message: config.error!));
    return;
  }
  final client = ApiClient(baseUrl: config.uri!, store: SecureTokenStore(), device: await describeDevice());
  final api = RajexApi(client);
  final lock = AppLock(auth: LocalDeviceAuth(), settings: SecureSettingsStore());
  // Start with the policy seen last time (secure by default), then take the server's current one.
  final cached = await lock.cachedPolicy();
  await ScreenGuard.apply(allowScreenshots: cached.allowScreenshots);
  await lock.load(cached);
  final session = AppSession(api, onSignedOut: AttachmentCache.clear, lock: lock);
  runApp(RajexApp(session: session));
  unawaited(refreshPolicy(api, lock));
  await session.start();
}

/// Reads the deployment's app protection settings; offline, the last known ones stay in force.
Future<void> refreshPolicy(RajexApi api, AppLock lock) async {
  try {
    final p = await api.policy();
    await lock.applyPolicy(p);
    await ScreenGuard.apply(allowScreenshots: p.allowScreenshots);
  } on ApiException {
    // Keep the cached policy.
  }
}

/// How this device is named in the user's list of signed-in devices.
Future<DeviceDescription> describeDevice() async {
  final pkg = await PackageInfo.fromPlatform();
  final info = DeviceInfoPlugin();
  if (Platform.isIOS) {
    final i = await info.iosInfo;
    return DeviceDescription(deviceName: i.model.isEmpty ? 'iPhone' : i.model, platform: 'ios', appVersion: pkg.version);
  }
  final a = await info.androidInfo;
  final name = '${a.manufacturer[0].toUpperCase()}${a.manufacturer.substring(1)} ${a.model}'.trim();
  return DeviceDescription(deviceName: name.length > 100 ? name.substring(0, 100) : name, platform: 'android', appVersion: pkg.version);
}

ThemeData _theme(Brightness b) => ThemeData(colorSchemeSeed: const Color(0xFF1F5F99), brightness: b, useMaterial3: true);

class RajexApp extends StatelessWidget {
  const RajexApp({super.key, required this.session});
  final AppSession session;

  @override
  Widget build(BuildContext context) {
    return SessionScope(
      session: session,
      child: MaterialApp(
        title: 'RAJEX ERP',
        theme: _theme(Brightness.light),
        darkTheme: _theme(Brightness.dark),
        builder: (context, child) => LockGate(child: child!),
        home: const _Root(),
      ),
    );
  }
}

class _Root extends StatelessWidget {
  const _Root();
  @override
  Widget build(BuildContext context) {
    final s = SessionScope.of(context);
    return switch (s.status) {
      SessionStatus.starting => const Scaffold(body: Center(child: CircularProgressIndicator())),
      SessionStatus.signedOut => const LoginScreen(),
      SessionStatus.updateRequired => _Message(title: 'Update required', message: s.updateMessage ?? 'Update the app to continue.'),
      SessionStatus.signedIn => s.company == null ? const CompanyScreen() : const HomeScreen(),
    };
  }
}

class MessageApp extends StatelessWidget {
  const MessageApp({super.key, required this.title, required this.message});
  final String title, message;
  @override
  Widget build(BuildContext context) => MaterialApp(theme: _theme(Brightness.light), home: _Message(title: title, message: message));
}

class _Message extends StatelessWidget {
  const _Message({required this.title, required this.message});
  final String title, message;
  @override
  Widget build(BuildContext context) => Scaffold(
        body: SafeArea(
          child: Center(
            child: Padding(
              padding: const EdgeInsets.all(24),
              child: Column(mainAxisSize: MainAxisSize.min, children: [
                Text(title, style: Theme.of(context).textTheme.headlineSmall),
                const SizedBox(height: 12),
                Text(message, textAlign: TextAlign.center),
              ]),
            ),
          ),
        ),
      );
}
