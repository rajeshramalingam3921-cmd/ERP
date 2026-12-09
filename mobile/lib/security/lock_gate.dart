import 'dart:async';

import 'package:material_ui/material_ui.dart';

import '../state/session.dart';
import '../widgets/common.dart';

/// Sits above every screen: shows the lock screen over the app (keeping its state underneath), covers the app while it is
/// not in the foreground so the app switcher shows no figures, and locks after the chosen idle time.
class LockGate extends StatefulWidget {
  const LockGate({super.key, required this.child, this.tick = const Duration(seconds: 15)});
  final Widget child;
  final Duration tick;
  @override
  State<LockGate> createState() => _LockGateState();
}

class _LockGateState extends State<LockGate> with WidgetsBindingObserver {
  Timer? _timer;
  bool _covered = false;

  @override
  void initState() {
    super.initState();
    WidgetsBinding.instance.addObserver(this);
    _timer = Timer.periodic(widget.tick, (_) {
      if (mounted && SessionScope.read(context).status == SessionStatus.signedIn) context.session.lock.tick();
    });
  }

  @override
  void dispose() {
    _timer?.cancel();
    WidgetsBinding.instance.removeObserver(this);
    super.dispose();
  }

  @override
  void didChangeAppLifecycleState(AppLifecycleState state) {
    final lock = context.session.lock;
    switch (state) {
      case AppLifecycleState.resumed:
        lock.foreground();
        setState(() => _covered = false);
      case AppLifecycleState.inactive:
        setState(() => _covered = true);
      case AppLifecycleState.hidden || AppLifecycleState.paused:
        lock.background();
        setState(() => _covered = true);
      case AppLifecycleState.detached:
        break;
    }
  }

  @override
  Widget build(BuildContext context) {
    final session = SessionScope.of(context);
    final lock = session.lock;
    return ListenableBuilder(
      listenable: lock,
      builder: (context, _) {
        // Only signed-in screens show company data (the start-up screen is a spinner), so a first start without a stored
        // session never asks for the fingerprint.
        final protecting = session.status == SessionStatus.signedIn;
        final shield = protecting && (lock.blocked || lock.locked);
        return Stack(fit: StackFit.expand, children: [
          ExcludeSemantics(
            excluding: shield,
            child: TickerMode(
              enabled: !shield,
              child: Listener(behavior: HitTestBehavior.translucent, onPointerDown: (_) => lock.touch(), child: widget.child),
            ),
          ),
          if (protecting && lock.blocked)
            const _BlockedScreen()
          else if (protecting && lock.locked)
            const LockScreen(),
          if (_covered) const _PrivacyCover(),
        ]);
      },
    );
  }
}

class LockScreen extends StatefulWidget {
  const LockScreen({super.key});
  @override
  State<LockScreen> createState() => _LockScreenState();
}

class _LockScreenState extends State<LockScreen> {
  @override
  void initState() {
    super.initState();
    // Ask straight away; the button is there when the user cancels.
    WidgetsBinding.instance.addPostFrameCallback((_) {
      // Not while in the background (the prompt would fail); a cold start may not have reported "resumed" yet.
      final state = WidgetsBinding.instance.lifecycleState;
      if (mounted && (state == null || state == AppLifecycleState.resumed)) context.session.lock.unlock();
    });
  }

  @override
  Widget build(BuildContext context) {
    final session = context.session;
    final lock = session.lock;
    return ListenableBuilder(listenable: lock, builder: (context, _) => _Panel(
      key: const Key('lock-screen'),
      icon: Icons.lock_outline,
      title: 'VANTERIQ is locked',
      text: lock.message ?? 'Unlock with your fingerprint, face or the device screen lock.',
      actions: [
        FilledButton.icon(
          key: const Key('unlock'),
          onPressed: lock.busy ? null : lock.unlock,
          icon: const Icon(Icons.fingerprint),
          label: const Text('Unlock'),
        ),
        TextButton(key: const Key('lock-sign-out'), onPressed: lock.busy ? null : session.signOut, child: const Text('Sign out')),
      ],
    ));
  }
}

class _BlockedScreen extends StatelessWidget {
  const _BlockedScreen();
  @override
  Widget build(BuildContext context) {
    final session = context.session;
    return ListenableBuilder(listenable: session.lock, builder: (context, _) => _Panel(
      key: const Key('lock-required'),
      icon: Icons.phonelink_lock,
      title: 'Set a screen lock',
      text: 'Your organisation requires the app to be unlocked with a fingerprint, face or screen lock. '
          'Set a PIN, pattern or password in the device settings, then try again.',
      actions: [
        FilledButton(onPressed: session.lock.recheck, child: const Text('Try again')),
        TextButton(onPressed: session.signOut, child: const Text('Sign out')),
      ],
    ));
  }
}

class _Panel extends StatelessWidget {
  const _Panel({super.key, required this.icon, required this.title, required this.text, required this.actions});
  final IconData icon;
  final String title, text;
  final List<Widget> actions;
  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    return Scaffold(
      body: SafeArea(
        child: Center(
          child: Padding(
            padding: const EdgeInsets.all(32),
            child: Column(mainAxisSize: MainAxisSize.min, children: [
              Icon(icon, size: 56, color: Theme.of(context).colorScheme.primary),
              const SizedBox(height: 16),
              Text(title, style: t.headlineSmall, textAlign: TextAlign.center),
              const SizedBox(height: 12),
              Text(text, textAlign: TextAlign.center),
              const SizedBox(height: 24),
              ...actions,
            ]),
          ),
        ),
      ),
    );
  }
}

class _PrivacyCover extends StatelessWidget {
  const _PrivacyCover();
  @override
  Widget build(BuildContext context) => ColoredBox(
        key: const Key('privacy-cover'),
        color: Theme.of(context).colorScheme.surface,
        child: Center(child: Text('VANTERIQ', style: Theme.of(context).textTheme.headlineMedium)),
      );
}
