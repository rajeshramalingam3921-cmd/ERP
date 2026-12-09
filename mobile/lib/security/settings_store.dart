import 'package:flutter_secure_storage/flutter_secure_storage.dart';

/// Device settings of the app (app lock choice, last known server policy). Kept in secure storage so that another app
/// cannot switch the lock off.
abstract class SettingsStore {
  Future<String?> read(String key);
  Future<void> write(String key, String? value);
}

class SecureSettingsStore implements SettingsStore {
  SecureSettingsStore([FlutterSecureStorage? storage])
      : _s = storage ?? const FlutterSecureStorage(iOptions: IOSOptions(accessibility: KeychainAccessibility.first_unlock_this_device));
  final FlutterSecureStorage _s;

  @override
  Future<String?> read(String key) => _s.read(key: 'rajex.setting.$key');

  @override
  Future<void> write(String key, String? value) =>
      value == null ? _s.delete(key: 'rajex.setting.$key') : _s.write(key: 'rajex.setting.$key', value: value);
}

class MemorySettingsStore implements SettingsStore {
  final values = <String, String>{};
  @override
  Future<String?> read(String key) async => values[key];
  @override
  Future<void> write(String key, String? value) async => value == null ? values.remove(key) : values[key] = value;
}
