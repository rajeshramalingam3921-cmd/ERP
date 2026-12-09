import 'package:material_ui/material_ui.dart';

import '../util/format.dart';
import '../widgets/common.dart';

/// The user's signed-in browsers and devices; a lost phone can be signed out from here or from the web app.
class DevicesScreen extends StatefulWidget {
  const DevicesScreen({super.key});
  @override
  State<DevicesScreen> createState() => _DevicesScreenState();
}

class _DevicesScreenState extends State<DevicesScreen> {
  int _generation = 0;

  Future<void> _end(Map<String, dynamic> s) async {
    final current = s['current'] == true;
    final ok = await showDialog<bool>(
      context: context,
      builder: (c) => AlertDialog(
        title: Text(current ? 'Sign out of this device?' : 'Sign out ${s['deviceName']}?'),
        actions: [
          TextButton(onPressed: () => Navigator.pop(c, false), child: const Text('Cancel')),
          FilledButton(onPressed: () => Navigator.pop(c, true), child: const Text('Sign out')),
        ],
      ),
    );
    if (ok != true || !mounted) return;
    if (current) {
      Navigator.of(context).pop();
      await context.session.signOut();
      return;
    }
    try {
      await context.api.endSession(s['id'] as String);
      if (mounted) { showMessage(context, 'Signed out ${s['deviceName']}.'); setState(() => _generation++); }
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Signed-in devices')),
      body: Loader<List<Map<String, dynamic>>>(
        key: ValueKey(_generation),
        load: () => context.api.sessions(),
        builder: (context, list, _) => ListView(children: [
          const Padding(
            padding: EdgeInsets.all(16),
            child: Text('If a device is lost or you do not recognise one, sign it out and change your password in the web app.'),
          ),
          for (final s in list)
            ListTile(
              leading: Icon(s['client'] == 'mobile' ? Icons.smartphone : Icons.computer),
              title: Text('${s['deviceName']}${s['current'] == true ? ' (this device)' : ''}'),
              subtitle: Text('Last active ${dayTime(DateTime.parse(s['lastSeenAt'] as String).toLocal())}'
                  '${s['appVersion'] == null ? '' : ' · app ${s['appVersion']}'}'),
              trailing: TextButton(onPressed: () => _end(s), child: const Text('Sign out')),
            ),
        ]),
      ),
    );
  }
}
