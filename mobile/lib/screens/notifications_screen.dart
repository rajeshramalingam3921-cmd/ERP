import 'package:material_ui/material_ui.dart';

import '../api/models.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'approval_detail_screen.dart';

/// Notifications are fetched when the screen opens and on pull-to-refresh (no push service is configured).
class NotificationsScreen extends StatefulWidget {
  const NotificationsScreen({super.key, required this.onUnreadChanged});
  final void Function(int unread) onUnreadChanged;
  @override
  State<NotificationsScreen> createState() => _NotificationsScreenState();
}

class _NotificationsScreenState extends State<NotificationsScreen> {
  int _generation = 0;

  Future<NotificationPage> _load() async {
    final p = await context.api.notifications(context.companyId);
    widget.onUnreadChanged(p.unread);
    return p;
  }

  Future<void> _open(NotificationItem n) async {
    final api = context.api, companyId = context.companyId;
    if (n.unread) {
      try { await api.markRead(companyId, n.id); } catch (_) {}
    }
    try {
      final target = await api.approvalOf(companyId, n);
      if (!mounted) return;
      if (target != null) {
        await Navigator.of(context).push(MaterialPageRoute(builder: (_) => ApprovalDetailScreen(kind: target.kind, id: target.id)));
      } else if (n.kind == 'ApprovalRequest') {
        showMessage(context, 'There is nothing to decide here in the app.');
      }
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
    if (mounted) setState(() => _generation++);
  }

  Future<void> _readAll() async {
    try {
      await context.api.markAllRead(context.companyId);
      if (mounted) setState(() => _generation++);
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
  }

  @override
  Widget build(BuildContext context) {
    return Loader<NotificationPage>(
      key: ValueKey(_generation),
      load: _load,
      builder: (context, p, _) {
        if (p.items.isEmpty) return const EmptyState(icon: Icons.notifications_none, title: 'No notifications.');
        final t = Theme.of(context).textTheme;
        return ListView(children: [
          if (p.unread > 0)
            Align(alignment: Alignment.centerRight, child: TextButton(onPressed: _readAll, child: Text('Mark all ${p.unread} as read'))),
          for (final n in p.items)
            ListTile(
              leading: Icon(switch (n.kind) { 'ApprovalRequest' => Icons.pending_actions, 'Exception' => Icons.warning_amber, _ => Icons.check_circle_outline }),
              title: Text(n.title, style: n.unread ? t.titleSmall?.copyWith(fontWeight: FontWeight.bold) : null),
              subtitle: Text([if (n.body != null) n.body!, dayTime(n.createdAt), if (n.resolvedAt != null) 'Done'].join('\n')),
              isThreeLine: n.body != null,
              onTap: () => _open(n),
            ),
        ]);
      },
    );
  }
}
