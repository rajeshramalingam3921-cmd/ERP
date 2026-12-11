import 'package:flutter/foundation.dart';

import '../api/api_client.dart';
import '../api/models.dart';
import '../api/rajex_api.dart';
import '../security/app_lock.dart';
import '../security/device_auth.dart';
import '../security/settings_store.dart';

enum SessionStatus { starting, signedOut, signedIn, updateRequired }

/// Who is signed in and which company they are working in.
class AppSession extends ChangeNotifier {
  AppSession(this.api, {this.onSignedOut, AppLock? lock})
      : lock = lock ?? AppLock(auth: NoDeviceAuth(), settings: MemorySettingsStore()) {
    api.client.onSessionEnded = _ended;
  }

  final RajexApi api;
  /// The app lock in front of the signed-in screens.
  final AppLock lock;
  /// Removes what the signed-in user left on the device (opened attachments). Also run at start.
  final Future<void> Function()? onSignedOut;
  SessionStatus status = SessionStatus.starting;
  Me? me;
  Membership? company;
  /// Shown on the sign-in screen (why the user is there).
  String? notice;
  String? updateMessage;
  /// Set while a sign-in waits for its two-factor code.
  TwoFactorChallenge? pendingChallenge;

  Future<void> start() async {
    await onSignedOut?.call(); // leftovers from a previous run that ended without signing out
    try {
      if (await api.client.restore()) {
        await _loadMe();
        status = SessionStatus.signedIn;
      } else {
        status = SessionStatus.signedOut;
      }
    } on UpdateRequiredException catch (e) {
      _update(e);
    } on ApiException {
      // Offline or the server is unavailable: the stored session is kept; the user can retry by signing in.
      status = SessionStatus.signedOut;
      notice = 'Could not reach the server. Check your connection.';
    }
    notifyListeners();
  }

  Future<void> signIn(String email, String password) async {
    try {
      final challenge = (await api.client.signIn(email, password)).challenge;
      if (challenge != null) {
        pendingChallenge = challenge;
        notice = null;
        notifyListeners();
        return;
      }
      await _signedIn();
    } on UpdateRequiredException catch (e) {
      _update(e);
      notifyListeners();
    }
  }

  /// Answers the pending two-factor challenge. A wrong code throws (the challenge stays, up to the server's limit); an expired
  /// or exhausted challenge returns to the password with the server's message.
  Future<void> verifyTwoFactor({String? code, String? recoveryCode}) async {
    final c = pendingChallenge;
    if (c == null) return;
    try {
      await api.client.verifyTwoFactor(c, code: code, recoveryCode: recoveryCode);
      pendingChallenge = null;
      await _signedIn();
    } on UpdateRequiredException catch (e) {
      pendingChallenge = null;
      _update(e);
      notifyListeners();
    } on ApiException catch (e) {
      if (e.code != 'auth.challenge_expired') rethrow;
      cancelTwoFactor(e.message);
    }
  }

  /// Back to the password (the user cancelled, or the challenge ended).
  void cancelTwoFactor([String? message]) {
    pendingChallenge = null;
    notice = message;
    notifyListeners();
  }

  Future<void> _signedIn() async {
    await _loadMe();
    notice = null;
    lock.signedIn();
    status = SessionStatus.signedIn;
    notifyListeners();
  }

  Future<void> _loadMe() async {
    me = await api.me();
    // Keep the chosen company if the user still has it; a single company is chosen automatically.
    final keep = company == null ? null : me!.companies.where((c) => c.id == company!.id).firstOrNull;
    company = keep ?? (me!.companies.length == 1 ? me!.companies.single : null);
  }

  Future<void> reloadMe() async {
    await _loadMe();
    notifyListeners();
  }

  void selectCompany(Membership? c) {
    company = c;
    notifyListeners();
  }

  Future<void> signOut() async {
    await api.client.signOut();
    _reset('You have signed out.');
  }

  void _ended() => _reset('Your session has ended. Please sign in again.');

  void _reset(String message) {
    onSignedOut?.call();
    pendingChallenge = null;
    lock.signedOut();
    me = null;
    company = null;
    notice = message;
    status = SessionStatus.signedOut;
    notifyListeners();
  }

  void _update(UpdateRequiredException e) {
    updateMessage = e.message;
    status = SessionStatus.updateRequired;
  }
}
