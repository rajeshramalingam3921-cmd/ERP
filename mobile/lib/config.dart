import 'package:flutter/foundation.dart';

/// Build-time configuration. The server address is given when building:
///   flutter build apk --dart-define=RAJEX_API_URL=https://erp.example.com
/// Nothing secret is configured here: the app holds only the signed-in user's own tokens.
class AppConfig {
  static const String apiUrl = String.fromEnvironment('RAJEX_API_URL');

  /// The API address, or a reason it cannot be used. Plain HTTP is accepted only for a local development server in a
  /// debug build (the Android emulator reaches the host as 10.0.2.2).
  static ({Uri? uri, String? error}) resolve([String value = apiUrl, bool debug = kDebugMode]) {
    if (value.isEmpty) return (uri: null, error: 'This build has no server address. Build it with --dart-define=RAJEX_API_URL=https://…');
    final uri = Uri.tryParse(value.trim());
    if (uri == null || !uri.hasScheme || uri.host.isEmpty) return (uri: null, error: 'The server address "$value" is not a valid URL.');
    const local = {'localhost', '127.0.0.1', '10.0.2.2'};
    if (uri.scheme == 'https' || (uri.scheme == 'http' && debug && local.contains(uri.host))) {
      return (uri: uri.replace(path: uri.path.endsWith('/') ? uri.path.substring(0, uri.path.length - 1) : uri.path), error: null);
    }
    return (uri: null, error: 'The server address must use HTTPS.');
  }
}
