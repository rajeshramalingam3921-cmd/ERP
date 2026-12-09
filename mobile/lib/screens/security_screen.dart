import 'package:material_ui/material_ui.dart';

import '../widgets/common.dart';

/// The app lock on this device: on/off (confirmed with the device's authentication) and how soon it locks.
class SecurityScreen extends StatelessWidget {
  const SecurityScreen({super.key});

  static String _after(int m) => switch (m) {
        0 => 'Immediately after leaving the app',
        1 => 'After 1 minute',
        _ => 'After $m minutes',
      };

  @override
  Widget build(BuildContext context) {
    final lock = context.session.lock;
    return Scaffold(
      appBar: AppBar(title: const Text('Security')),
      body: ListenableBuilder(
        listenable: lock,
        builder: (context, _) => ListView(children: [
          SwitchListTile(
            key: const Key('lock-switch'),
            title: const Text('App lock'),
            subtitle: Text(!lock.available
                ? 'Set a screen lock (PIN, pattern, password, fingerprint or face) on this device to use the app lock.'
                : lock.required
                    ? 'Required by your organisation.'
                    : 'Unlock with your fingerprint, face or the device screen lock.'),
            value: lock.enabled,
            onChanged: !lock.available || lock.required || lock.busy
                ? null
                : (v) async {
                    final ok = await lock.setEnabled(v);
                    if (!ok && context.mounted) showMessage(context, lock.message ?? 'Not changed.');
                  },
          ),
          if (lock.enabled) ...[
            const Padding(padding: EdgeInsets.fromLTRB(16, 16, 16, 4), child: Text('Lock the app')),
            RadioGroup<int>(
              groupValue: lock.minutes,
              onChanged: (m) => m == null ? null : lock.setMinutes(m),
              child: Column(children: [
                for (final m in lock.minuteChoices) RadioListTile<int>(key: Key('lock-after-$m'), value: m, title: Text(_after(m))),
              ]),
            ),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16),
              child: Text(
                'While the app is open, it also locks after ${lock.minutes < 1 ? 1 : lock.minutes} '
                'minute${lock.minutes <= 1 ? '' : 's'} without a touch.',
                style: Theme.of(context).textTheme.bodySmall,
              ),
            ),
          ],
          const Divider(height: 32),
          ListTile(
            leading: const Icon(Icons.screenshot_monitor_outlined),
            title: Text(lock.policy.allowScreenshots ? 'Screenshots allowed' : 'Screenshots blocked'),
            subtitle: const Text('Set by your organisation. On iPhone, the app hides its screen in the app switcher.'),
          ),
        ]),
      ),
    );
  }
}
