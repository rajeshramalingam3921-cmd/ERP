import 'package:flutter/services.dart';

/// Android: blocks screenshots, screen recording and the app-switcher preview (FLAG_SECURE, set by MainActivity before the
/// first frame). iOS cannot block screenshots; the app covers its screen when it leaves the foreground instead.
class ScreenGuard {
  static const _channel = MethodChannel('in.rajex/screen');

  static Future<void> apply({required bool allowScreenshots}) async {
    try {
      await _channel.invokeMethod<void>('setSecure', !allowScreenshots);
    } on MissingPluginException {
      // iOS and tests: nothing to set.
    } on PlatformException {
      // Keep the current state (secure by default).
    }
  }
}
