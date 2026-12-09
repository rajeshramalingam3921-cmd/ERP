import 'package:local_auth/local_auth.dart';

enum UnlockResult { success, cancelled, failed, lockedOut, notSet }

/// The device's own authentication: fingerprint or face, falling back to the device PIN, pattern or password.
abstract class DeviceAuth {
  /// True when the device has a screen lock or biometrics the app can ask for.
  Future<bool> isAvailable();
  Future<UnlockResult> authenticate(String reason);
}

class LocalDeviceAuth implements DeviceAuth {
  final _auth = LocalAuthentication();

  @override
  Future<bool> isAvailable() async {
    try {
      return await _auth.isDeviceSupported();
    } catch (_) {
      return false;
    }
  }

  @override
  Future<UnlockResult> authenticate(String reason) async {
    try {
      // biometricOnly false: the device PIN/pattern is accepted too, so a failed fingerprint never locks the user out.
      final ok = await _auth.authenticate(localizedReason: reason, persistAcrossBackgrounding: true);
      return ok ? UnlockResult.success : UnlockResult.failed;
    } on LocalAuthException catch (e) {
      return switch (e.code) {
        LocalAuthExceptionCode.userCanceled || LocalAuthExceptionCode.systemCanceled || LocalAuthExceptionCode.timeout ||
        LocalAuthExceptionCode.authInProgress => UnlockResult.cancelled,
        LocalAuthExceptionCode.temporaryLockout || LocalAuthExceptionCode.biometricLockout => UnlockResult.lockedOut,
        LocalAuthExceptionCode.noCredentialsSet => UnlockResult.notSet,
        _ => UnlockResult.failed,
      };
    } catch (_) {
      return UnlockResult.failed;
    }
  }
}

/// A device without a screen lock (and the default where no lock is wired, e.g. previews).
class NoDeviceAuth implements DeviceAuth {
  @override
  Future<bool> isAvailable() async => false;
  @override
  Future<UnlockResult> authenticate(String reason) async => UnlockResult.notSet;
}
