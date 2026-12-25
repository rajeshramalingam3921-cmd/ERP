import 'package:material_ui/material_ui.dart';

import '../api/models.dart';
import '../util/format.dart';
import '../widgets/attachments_section.dart';
import '../widgets/common.dart';

/// One document with its details, attachments and the approve / reject actions. Pops `true` when a decision was made.
class ApprovalDetailScreen extends StatefulWidget {
  const ApprovalDetailScreen({super.key, required this.kind, required this.id});
  final String kind, id;
  @override
  State<ApprovalDetailScreen> createState() => _ApprovalDetailScreenState();
}

class _ApprovalDetailScreenState extends State<ApprovalDetailScreen> {
  ApprovalDetail? _detail;
  Object? _error;
  bool _busy = false;
  bool _decided = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _error = null);
    try {
      final d = await context.api.approval(context.companyId, widget.kind, widget.id);
      if (mounted) setState(() => _detail = d);
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  Future<void> _decide({required bool approve}) async {
    final input = await showDialog<String>(context: context, builder: (_) => _DecisionDialog(approve: approve, item: _detail!.item));
    if (input == null || !mounted) return;
    setState(() => _busy = true);
    try {
      final api = context.api;
      final d = approve
          ? await api.approve(context.companyId, widget.kind, widget.id, note: input)
          : await api.reject(context.companyId, widget.kind, widget.id, input);
      if (!mounted) return;
      setState(() { _detail = d; _decided = true; });
      showMessage(context, !approve
          ? 'Rejected and returned to the preparer.'
          : d.item.isPending
              ? 'Your approval is recorded. The document now waits for the next step.'
              : 'Approved. Status: ${d.item.status}.');
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    final d = _detail;
    return PopScope(
      canPop: false,
      onPopInvokedWithResult: (didPop, _) { if (!didPop) Navigator.of(context).pop(_decided); },
      child: Scaffold(
        appBar: AppBar(title: Text(d == null ? 'Approval' : '${d.item.kindLabel} ${d.item.reference}', overflow: TextOverflow.ellipsis)),
        body: d == null
            ? Center(
                child: _error == null
                    ? const CircularProgressIndicator()
                    : Column(mainAxisSize: MainAxisSize.min, children: [
                        Padding(padding: const EdgeInsets.all(16), child: Text(errorText(_error!), textAlign: TextAlign.center)),
                        FilledButton.tonal(onPressed: _load, child: const Text('Try again')),
                      ]))
            : RefreshIndicator(onRefresh: _load, child: _content(d)),
        bottomNavigationBar: d == null || !d.item.isPending
            ? null
            : d.item.step?.yourTurn == false
                ? _waiting(d.item.step!)
                : _actions(d.item),
      ),
    );
  }

  Widget _content(ApprovalDetail d) {
    final t = Theme.of(context).textTheme;
    final i = d.item;
    return ListView(padding: const EdgeInsets.all(16), children: [
      Text(i.title, style: t.titleLarge),
      if (i.subtitle != null) Text(i.subtitle!),
      const SizedBox(height: 8),
      Wrap(spacing: 8, runSpacing: 4, children: [
        Chip(label: Text(statusLabel(i.status)), key: const Key('status')),
        if (i.branchCode != null) Chip(label: Text(i.branchCode!)),
        Chip(label: Text(day(i.date))),
      ]),
      if (i.amount != null) Padding(padding: const EdgeInsets.symmetric(vertical: 8), child: Text(money(i.amount), style: t.headlineSmall)),
      Text('Prepared by ${i.createdByMe ? 'you' : i.createdByName ?? 'unknown'} on ${dayTime(i.createdAt)}', style: t.bodySmall),
      const Divider(height: 24),
      for (final f in d.fields)
        Padding(
          padding: const EdgeInsets.symmetric(vertical: 4),
          child: Row(crossAxisAlignment: CrossAxisAlignment.start, children: [
            SizedBox(width: 130, child: Text(f.label, style: t.labelMedium)),
            Expanded(child: Text(f.value)),
          ]),
        ),
      if (d.lines.isNotEmpty) ...[
        const Divider(height: 24),
        Text('Lines', style: t.titleSmall),
        for (final l in d.lines)
          ListTile(
            contentPadding: EdgeInsets.zero,
            dense: true,
            title: Text(l.description),
            subtitle: l.detail == null ? null : Text(l.detail!),
            trailing: l.amount == null ? null : Text(money(l.amount)),
          ),
      ],
      if (i.attachmentType != null) ...[
        const Divider(height: 24),
        AttachmentsSection(entityType: i.attachmentType!, entityId: i.id),
      ],
      const SizedBox(height: 24),
    ]);
  }

  /// Under an approval chain only the people of the next step decide.
  Widget _waiting(ApprovalStep s) => SafeArea(
        child: Padding(
          padding: const EdgeInsets.all(16),
          child: Text('Step ${s.number} of ${s.of} waits for someone with the role ${s.roleName}.', key: const Key('waiting'), textAlign: TextAlign.center),
        ),
      );

  Widget _actions(ApprovalItem i) => SafeArea(
        child: Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 8),
          child: Column(mainAxisSize: MainAxisSize.min, children: [
            if (i.createdByMe)
              const Padding(
                padding: EdgeInsets.only(bottom: 8),
                child: Text('You prepared this. Another person usually has to approve it; the server decides.', textAlign: TextAlign.center),
              ),
            Row(children: [
              Expanded(
                child: OutlinedButton(
                  key: const Key('reject'),
                  onPressed: _busy ? null : () => _decide(approve: false),
                  child: const Text('Reject'),
                ),
              ),
              const SizedBox(width: 12),
              Expanded(
                child: FilledButton(
                  key: const Key('approve'),
                  onPressed: _busy ? null : () => _decide(approve: true),
                  child: _busy ? const SizedBox(height: 18, width: 18, child: CircularProgressIndicator(strokeWidth: 2)) : Text(_approveLabel(i.step)),
                ),
              ),
            ]),
          ]),
        ),
      );
}

/// Names the step while others follow it.
String _approveLabel(ApprovalStep? s) => s == null || s.isLast ? 'Approve' : 'Approve step ${s.number} of ${s.of}';

/// Asks for confirmation; a reason is required to reject, a note is optional to approve. Returns null when cancelled.
class _DecisionDialog extends StatefulWidget {
  const _DecisionDialog({required this.approve, required this.item});
  final bool approve;
  final ApprovalItem item;
  @override
  State<_DecisionDialog> createState() => _DecisionDialogState();
}

class _DecisionDialogState extends State<_DecisionDialog> {
  final _text = TextEditingController();
  @override
  void dispose() {
    _text.dispose();
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    final i = widget.item;
    final ok = widget.approve || _text.text.trim().isNotEmpty;
    return AlertDialog(
      title: Text(widget.approve ? 'Approve?' : 'Reject?'),
      content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.start, children: [
        Text('${i.kindLabel} ${i.reference}${i.amount == null ? '' : ' for ${money(i.amount)}'}'),
        if (widget.approve)
          Text(i.step == null || i.step!.isLast
              ? 'Approving may post it to the books at once.'
              : 'The document then waits for step ${i.step!.number + 1} of ${i.step!.of}.'),
        const SizedBox(height: 12),
        TextField(
          key: const Key('decision-text'),
          controller: _text,
          maxLength: 500,
          maxLines: 3,
          minLines: 1,
          onChanged: (_) => setState(() {}),
          decoration: InputDecoration(
            labelText: widget.approve ? 'Note (optional)' : 'Reason (required)',
            border: const OutlineInputBorder(),
          ),
        ),
      ]),
      actions: [
        TextButton(onPressed: () => Navigator.pop(context), child: const Text('Cancel')),
        FilledButton(
          key: const Key('confirm'),
          onPressed: ok ? () => Navigator.pop(context, _text.text.trim()) : null,
          child: Text(widget.approve ? _approveLabel(i.step) : 'Reject'),
        ),
      ],
    );
  }
}
