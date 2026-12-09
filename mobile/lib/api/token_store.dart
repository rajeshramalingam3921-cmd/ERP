import 'dart:math';

import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Where the app keeps the refresh token and its installation id. The access token is kept in memory only.
abstract class TokenStore {
  Future<String?> readRefreshToken();
  Future<void> writeRefreshToken(String? token);
  /// A random id created once per installation; the server keeps one session per installation.
  Future<String> installationId();
}

/// Android Keystore / iOS Keychain storage. On iOS the items never leave the device (not in backups to other devices).
class SecureTokenStore implements TokenStore {
  SecureTokenStore([FlutterSecureStorage? storage])
      : _s = storage ??
            const FlutterSecureStorage(iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock_this_device));

  final FlutterSecureStorage _s;
  static const _refreshKey = 'rajex.refreshToken';
  static const _installKey = 'rajex.installationId';

  @override
  Future<String?> readRefreshToken() => _s.read(key: _refreshKey);

  @override
  Future<void> writeRefreshToken(String? token) =>
      token == null ? _s.delete(key: _refreshKey) : _s.write(key: _refreshKey, value: token);

  @override
  Future<String> installationId() async {
    final existing = await _s.read(key: _installKey);
    if (existing != null && existing.length >= 8) return existing;
    final id = newInstallationId();
    await _s.write(key: _installKey, value: id);
    return id;
  }
}

/// 128 random bits as 32 hex characters (accepted by the server: 8–64 of A-Z a-z 0-9 _ -).
String newInstallationId([Random? random]) {
  final r = random ?? Random.secure();
  return List.generate(16, (_) => r.nextInt(256).toRadixString(16).padLeft(2, '0')).join();
}

/// For tests and previews.
class MemoryTokenStore implements TokenStore {
  MemoryTokenStore({this.refreshToken, String? installation}) : _installation = installation ?? newInstallationId();
  String? refreshToken;
  final String _installation;

  @override
  Future<String?> readRefreshToken() async => refreshToken;
  @override
  Future<void> writeRefreshToken(String? token) async => refreshToken = token;
  @override
  Future<String> installationId() async => _installation;
}
