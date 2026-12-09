import 'dart:convert';
import 'dart:math';

import 'package:flutter/foundation.dart';

import 'device_auth.dart';
import 'settings_store.dart';

/// App protection settings of the deployment (`GET /api/v1/mobile/config`).
class MobilePolicy {
  const MobilePolicy({this.requireAppLock = false, this.appLockMinutes = 5, this.allowScreenshots = false});

  factory MobilePolicy.fromJson(Map<String, dynamic> j) => MobilePolicy(
        requireAppLock: j['requireAppLock'] == true,
        appLockMinutes: ((j['appLockMinutes'] as num?)?.toInt() ?? 5).clamp(1, 60),
        allowScreenshots: j['allowScreenshots'] == true,
      );

  final bool requireAppLock;
  /// The longest time the app may stay unlocked while away or unused.
  final int appLockMinutes;
  final bool allowScreenshots;

  Map<String, dynamic> toJson() => {'requireAppLock': requireAppLock, 'appLockMinutes': appLockMinutes, 'allowScreenshots': allowScreenshots};
}

/// Asks for the device's fingerprint, face or screen lock before the app shows company data: at start with a stored session,
/// after the app has been away for the chosen time, and after that time without a touch while open.
///
/// This is a gate in the app, not encryption: the refresh token itself is protected by the platform's secure storage, and
/// every permission is still decided by the server.
class AppLock extends ChangeNotifier {
  AppLock({required this.auth, required this.settings, DateTime Function()? clock}) : _now = clock ?? DateTime.now;

  final DeviceAuth auth;
  final SettingsStore settings;
  final DateTime Function() _now;

  static const minuteOptions = [0, 1, 5, 15, 30, 60];

  MobilePolicy policy = const MobilePolicy();
  /// The device has a screen lock or biometrics.
  bool available = false;
  bool locked = false;
  bool busy = false;
  String? message;

  bool? _userEnabled;
  int? _userMinutes;
  DateTime? _awaySince;
  DateTime _lastTouch = DateTime.fromMillisecondsSinceEpoch(0);

  bool get required => policy.requireAppLock;
  /// On by default where the device can do it; the user may turn it off unless the deployment requires it.
  bool get enabled => available && (required || (_userEnabled ?? true));
  /// The deployment requires the lock but the device has no screen lock: the app cannot be used until one is set.
  bool get blocked => required && !available;
  int get minutes => min(_userMinutes ?? policy.appLockMinutes, policy.appLockMinutes);
  List<int> get minuteChoices => minuteOptions.where((m) => m <= policy.appLockMinutes).toList();

  static const _policyKey = 'policy', _enabledKey = 'lock.enabled', _minutesKey = 'lock.minutes';

  /// The policy seen last time (used until the server answers, and offline).
  Future<MobilePolicy> cachedPolicy() async {
    final raw = await settings.read(_policyKey);
    if (raw == null) return const MobilePolicy();
    try {
      return MobilePolicy.fromJson(jsonDecode(raw) as Map<String, dynamic>);
    } catch (_) {
      return const MobilePolicy();
    }
  }

  /// Loads the user's choices. A cold start begins locked when the lock is on (the session is resumed behind it).
  Future<void> load(MobilePolicy p) async {
    policy = p;
    available = await auth.isAvailable();
    final e = await settings.read(_enabledKey);
    _userEnabled = e == null ? null : e == 'true';
    _userMinutes = int.tryParse(await settings.read(_minutesKey) ?? '');
    locked = enabled;
    _lastTouch = _now();
    notifyListeners();
  }

  /// A newer policy from the server.
  Future<void> applyPolicy(MobilePolicy p) async {
    policy = p;
    await settings.write(_policyKey, jsonEncode(p.toJson()));
    notifyListeners();
  }

  /// Signed in with the password just now: nothing to unlock.
  void signedIn() => _open();
  /// Nothing to protect while signed out.
  void signedOut() => _open();

  void _open() {
    locked = false;
    message = null;
    _awaySince = null;
    _lastTouch = _now();
    notifyListeners();
  }

  void touch() => _lastTouch = _now();

  /// The app went to the background. Ignored while the system's unlock prompt is open (it can pause the app).
  void background() {
    if (busy) return;
    _awaySince ??= _now();
  }

  void foreground() {
    final away = _awaySince;
    _awaySince = null;
    if (busy) return;
    if (away != null && _now().difference(away) >= Duration(minutes: minutes)) lock();
    _lastTouch = _now();
  }

  /// Called periodically while the app is open: locks after the chosen time without a touch (at least a minute).
  void tick() {
    if (_awaySince != null) return;
    if (_now().difference(_lastTouch) >= Duration(minutes: max(minutes, 1))) lock();
  }

  void lock() {
    if (!enabled || locked) return;
    locked = true;
    message = null;
    notifyListeners();
  }

  Future<void> unlock() async {
    if (busy || !locked) return;
    busy = true;
    message = null;
    notifyListeners();
    final r = await auth.authenticate('Unlock VANTERIQ');
    busy = false;
    switch (r) {
      case UnlockResult.success:
        locked = false;
        _lastTouch = _now();
      case UnlockResult.cancelled:
        break;
      case UnlockResult.failed:
        message = 'Not recognised. Try again.';
      case UnlockResult.lockedOut:
        message = 'Too many attempts. Wait a moment, or unlock with the device PIN, pattern or password.';
      case UnlockResult.notSet:
        // The device's screen lock was removed: stay locked (signing out and in again is the way back).
        available = false;
        message = 'This device no longer has a screen lock. Set one in the device settings, or sign out.';
    }
    notifyListeners();
  }

  /// Turning the lock on or off is confirmed with the device's authentication. Refused when the deployment requires it.
  Future<bool> setEnabled(bool on) async {
    if ((!on && required) || !available || busy) return false;
    busy = true;
    notifyListeners();
    final r = await auth.authenticate(on ? 'Turn on the app lock' : 'Turn off the app lock');
    busy = false;
    if (r == UnlockResult.success) {
      _userEnabled = on;
      await settings.write(_enabledKey, '$on');
      message = null;
    } else {
      message = r == UnlockResult.notSet ? 'Set a screen lock on this device first.' : null;
      if (r == UnlockResult.notSet) available = false;
    }
    notifyListeners();
    return r == UnlockResult.success;
  }

  Future<void> setMinutes(int m) async {
    _userMinutes = min(m, policy.appLockMinutes);
    await settings.write(_minutesKey, '$_userMinutes');
    notifyListeners();
  }

  /// After the user has set a screen lock in the device settings.
  Future<void> recheck() async {
    available = await auth.isAvailable();
    if (available) message = null;
    notifyListeners();
  }
}
