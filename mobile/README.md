# RAJEX mobile app

Flutter app for Android and iOS: dashboard, approvals (approve/reject with attachments), notifications and signed-in
devices. It uses the RAJEX API with the same permissions as the web app; the API contract is in `../docs/MOBILE_API.md`.

## Requirements
- Flutter 3.50 (Dart 3.14). Android builds need the Android SDK; iOS builds need macOS with Xcode.
- A running RAJEX API.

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

## Security notes
- The refresh token is kept in the platform's secure storage (iOS Keychain, this device only, available after first
  unlock; Android: encrypted with a key held in the Android Keystore). The access token is held in memory only.
- Android release builds refuse cleartext traffic and exclude app data from backups.
- Signing out, or an administrator ending the session from the web app (Users → Devices), stops the app's access within
  seconds; the app then returns to the sign-in screen.
