# VANTERIQ mobile app

Flutter app for Android and iOS: dashboard, approvals (approve/reject with attachments), notifications and signed-in
devices. It uses the VANTERIQ API with the same permissions as the web app; the API contract is in `../docs/MOBILE_API.md`.

## Requirements
- Flutter 3.50 (Dart 3.14). Android builds need the Android SDK; iOS builds need macOS with Xcode.
- A running VANTERIQ API.

## Build and run
The API address is fixed at build time:

```bash
flutter pub get
# Android emulator against an API on your computer (debug builds only may use http to loopback/10.0.2.2)
flutter run --dart-define=RAJEX_API_URL=http://10.0.2.2:5080
# Release build against a real server (https is required)
flutter build apk --release --dart-define=RAJEX_API_URL=https://erp.example.com
flutter build ipa --release --dart-define=RAJEX_API_URL=https://erp.example.com
```

Without `RAJEX_API_URL`, or with `http` to anything but a loopback address, the app starts on a screen explaining the
problem instead of signing in.

Release signing is not configured in this repository: add your own keystore (Android) and signing team (iOS) outside source
control. Store the keystore password in your build system's secrets, never in this folder.

## Tests
```bash
flutter analyze
flutter test
```
The tests run the API client and the screens against a scripted server (`test/fake_server.dart`); they do not need a device.

`test/live/` runs the app's API code against a real VANTERIQ API (skipped unless configured). Use an empty test database, never
production — it creates a company, users and journals:
```bash
RAJEX_LIVE_API=http://localhost:5080 RAJEX_LIVE_ADMIN_EMAIL=... RAJEX_LIVE_ADMIN_PASSWORD=... \
  RAJEX_LIVE_MIN_VERSION=0.1.0 flutter test test/live   # MIN_VERSION only if the API runs with Mobile__MinimumAppVersion
```

## Security notes
- **App lock**: on by default where the phone has a screen lock. The app asks for the fingerprint, face or device
  PIN/pattern/password at start, after being away for the chosen time (default and maximum 5 minutes, set by the server's
  `Mobile__AppLockMinutes`), and after that time without a touch while open. Turning it off needs the same
  authentication; with `Mobile__RequireAppLock=true` it cannot be turned off, and a phone without a screen lock cannot open
  the app. The lock is a gate in the app: it is not encryption of the stored token, and the server's access control does
  not depend on it.
- **Screen protection**: Android blocks screenshots, screen recording and the app-switcher preview from the first frame
  (`FLAG_SECURE`) unless the server allows screenshots. iOS cannot block screenshots; both platforms cover the app's screen
  when it leaves the foreground.
- **Network**: redirects are never followed (a token could be forwarded elsewhere); release builds use HTTPS only.
  Certificate pinning is not used: the server's certificate renews automatically (Let's Encrypt via Caddy), and a pinned
  certificate or intermediate would lock every installed app out at the next change.
- **Files**: opened attachments go to the app's temporary folder and are deleted at sign-out, when the session ends and
  at every start. Opening one hands a copy to the viewer app the user picks.
- Not done: root/jailbreak detection (easily bypassed; the server's access control is what protects the data).
- The refresh token is kept in the platform's secure storage (iOS Keychain, this device only, available after first
  unlock; Android: encrypted with a key held in the Android Keystore). The access token is held in memory only.
- Android release builds refuse cleartext traffic and exclude app data from backups.
- Signing out, or an administrator ending the session from the web app (Users → Devices), stops the app's access within
  seconds; the app then returns to the sign-in screen.
