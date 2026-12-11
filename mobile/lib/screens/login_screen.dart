import 'package:material_ui/material_ui.dart';

import '../widgets/common.dart';

class LoginScreen extends StatefulWidget {
  const LoginScreen({super.key});
  @override
  State<LoginScreen> createState() => _LoginScreenState();
}

class _LoginScreenState extends State<LoginScreen> {
  final _email = TextEditingController();
  final _password = TextEditingController();
  bool _busy = false;
  String? _error;

  Future<void> _submit() async {
    if (_busy || _email.text.trim().isEmpty || _password.text.isEmpty) return;
    setState(() { _busy = true; _error = null; });
    try {
      await context.session.signIn(_email.text, _password.text);
    } catch (e) {
      if (mounted) setState(() => _error = errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  void dispose() {
    _email.dispose();
    _password.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);
    if (session.pendingChallenge != null) return const TwoFactorScreen();
    final notice = session.notice;
    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: AutofillGroup(
                child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                  Text('RAJEX ERP', style: Theme.of(context).textTheme.headlineMedium, textAlign: TextAlign.center),
                  const SizedBox(height: 4),
                  const Text('Sign in with the account your administrator created for you.', textAlign: TextAlign.center),
                  const SizedBox(height: 24),
                  if (notice != null && _error == null)
                    Card(child: Padding(padding: const EdgeInsets.all(12), child: Text(notice))),
                  if (_error != null)
                    Card(
                      color: Theme.of(context).colorScheme.errorContainer,
                      child: Padding(padding: const EdgeInsets.all(12), child: Text(_error!, key: const Key('login-error'))),
                    ),
                  const SizedBox(height: 8),
                  TextField(
                    key: const Key('email'),
                    controller: _email,
                    decoration: const InputDecoration(labelText: 'Email', border: OutlineInputBorder()),
                    keyboardType: TextInputType.emailAddress,
                    autofillHints: const [AutofillHints.username],
                    textInputAction: TextInputAction.next,
                    autocorrect: false,
                  ),
                  const SizedBox(height: 12),
                  TextField(
                    key: const Key('password'),
                    controller: _password,
                    decoration: const InputDecoration(labelText: 'Password', border: OutlineInputBorder()),
                    obscureText: true,
                    autofillHints: const [AutofillHints.password],
                    onSubmitted: (_) => _submit(),
                  ),
                  const SizedBox(height: 20),
                  FilledButton(
                    key: const Key('sign-in'),
                    onPressed: _busy ? null : _submit,
                    child: Padding(
                      padding: const EdgeInsets.all(12),
                      child: _busy ? const SizedBox(height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2)) : const Text('Sign in'),
                    ),
                  ),
                ]),
              ),
            ),
          ),
        ),
      ),
    );
  }
}

/// The second step of a sign-in when the account uses two-factor sign-in: a code from the authenticator app, or a
/// recovery code. Tokens are issued by the server only after this step.
class TwoFactorScreen extends StatefulWidget {
  const TwoFactorScreen({super.key});
  @override
  State<TwoFactorScreen> createState() => _TwoFactorScreenState();
}

class _TwoFactorScreenState extends State<TwoFactorScreen> {
  final _code = TextEditingController();
  bool _recovery = false;
  bool _busy = false;
  String? _error;

  bool get _ready => _recovery ? _code.text.trim().isNotEmpty : _code.text.replaceAll(' ', '').length == 6;

  Future<void> _submit() async {
    if (_busy || !_ready) return;
    setState(() { _busy = true; _error = null; });
    try {
      final value = _code.text.trim();
      await context.session.verifyTwoFactor(code: _recovery ? null : value, recoveryCode: _recovery ? value : null);
    } catch (e) {
      if (mounted) setState(() { _error = errorText(e); _code.clear(); });
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  void dispose() {
    _code.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      body: SafeArea(
        child: Center(
          child: SingleChildScrollView(
            padding: const EdgeInsets.all(24),
            child: ConstrainedBox(
              constraints: const BoxConstraints(maxWidth: 420),
              child: Column(crossAxisAlignment: CrossAxisAlignment.stretch, children: [
                Text('Two-factor sign-in', style: Theme.of(context).textTheme.headlineSmall, textAlign: TextAlign.center),
                const SizedBox(height: 8),
                Text(_recovery ? 'Enter one of your recovery codes. Each works once.' : 'Enter the 6-digit code from your authenticator app.',
                    textAlign: TextAlign.center),
                const SizedBox(height: 16),
                if (_error != null)
                  Card(
                    color: Theme.of(context).colorScheme.errorContainer,
                    child: Padding(padding: const EdgeInsets.all(12), child: Text(_error!, key: const Key('two-factor-error'))),
                  ),
                const SizedBox(height: 8),
                TextField(
                  key: const Key('two-factor-code'),
                  controller: _code,
                  autofocus: true,
                  decoration: InputDecoration(labelText: _recovery ? 'Recovery code' : 'Authentication code', border: const OutlineInputBorder()),
                  keyboardType: _recovery ? TextInputType.text : TextInputType.number,
                  autofillHints: _recovery ? null : const [AutofillHints.oneTimeCode],
                  autocorrect: false,
                  maxLength: _recovery ? 12 : 7,
                  onSubmitted: (_) => _submit(),
                ),
                const SizedBox(height: 12),
                FilledButton(
                  key: const Key('verify'),
                  onPressed: _busy ? null : _submit,
                  child: Padding(
                    padding: const EdgeInsets.all(12),
                    child: _busy ? const SizedBox(height: 20, width: 20, child: CircularProgressIndicator(strokeWidth: 2)) : const Text('Verify'),
                  ),
                ),
                const SizedBox(height: 8),
                TextButton(
                  key: const Key('use-recovery'),
                  onPressed: _busy ? null : () => setState(() { _recovery = !_recovery; _error = null; _code.clear(); }),
                  child: Text(_recovery ? 'Use the authenticator app' : 'Use a recovery code'),
                ),
                TextButton(
                  key: const Key('two-factor-cancel'),
                  onPressed: _busy ? null : () => context.session.cancelTwoFactor(),
                  child: const Text('Back to sign in'),
                ),
              ]),
            ),
          ),
        ),
      ),
    );
  }
}
