import 'package:material_ui/material_ui.dart';

import '../api/models.dart';
import '../util/format.dart';
import '../widgets/common.dart';
import 'approval_detail_screen.dart';

class ApprovalsScreen extends StatelessWidget {
  const ApprovalsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final companyId = context.companyId;
    return Loader<ApprovalInbox>(
      load: () => context.api.approvals(companyId),
      builder: (context, inbox, reload) {
        if (inbox.items.isEmpty && inbox.webOnly.isEmpty) {
          return const EmptyState(icon: Icons.task_alt, title: 'Nothing is waiting for you.', message: 'Documents that need your approval appear here.');
        }
        return ListView(children: [
          for (final w in inbox.webOnly)
            ListTile(
              leading: const Icon(Icons.desktop_windows_outlined),
              title: Text('${w.label}: ${w.count}'),
              subtitle: const Text('Review these in the web app.'),
            ),
          if (inbox.truncated)
            const ListTile(leading: Icon(Icons.info_outline), title: Text('Showing the oldest 50 of each type. Decide these to see more.')),
          for (final i in inbox.items)
            ApprovalTile(item: i, onTap: () async {
              final changed = await Navigator.of(context).push<bool>(
                  MaterialPageRoute(builder: (_) => ApprovalDetailScreen(kind: i.kind, id: i.id)));
              if (changed == true) await reload();
            }),
        ]);
      },
    );
  }
}

class ApprovalTile extends StatelessWidget {
  const ApprovalTile({super.key, required this.item, this.onTap});
  final ApprovalItem item;
  final VoidCallback? onTap;

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    return ListTile(
      onTap: onTap,
      title: Text(item.title, maxLines: 1, overflow: TextOverflow.ellipsis),
      subtitle: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text('${item.kindLabel} · ${item.reference} · ${day(item.date)}${item.branchCode == null ? '' : ' · ${item.branchCode}'}'),
        if (item.subtitle != null) Text(item.subtitle!, maxLines: 1, overflow: TextOverflow.ellipsis),
        if (item.step case final s?) Text('Step ${s.number} of ${s.of}: ${s.label}', style: t.bodySmall?.copyWith(color: Theme.of(context).colorScheme.primary)),
        if (item.createdByMe) Text('You prepared this', style: t.bodySmall?.copyWith(color: Theme.of(context).colorScheme.tertiary)),
      ]),
      isThreeLine: item.subtitle != null || item.step != null || item.createdByMe,
      trailing: item.amount == null ? null : Text(money(item.amount), style: t.titleSmall),
    );
  }
}
