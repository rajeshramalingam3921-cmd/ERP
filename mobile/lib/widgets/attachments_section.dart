import 'dart:io';

import 'package:file_picker/file_picker.dart';
import 'package:material_ui/material_ui.dart';
import 'package:open_filex/open_filex.dart';
import 'package:path_provider/path_provider.dart';

import '../api/models.dart';
import '../util/format.dart';
import 'common.dart';

/// Files attached to a document: open them, and add one when the user may (the server checks again).
class AttachmentsSection extends StatefulWidget {
  const AttachmentsSection({super.key, required this.entityType, required this.entityId});
  final String entityType, entityId;
  @override
  State<AttachmentsSection> createState() => _AttachmentsSectionState();
}

class _AttachmentsSectionState extends State<AttachmentsSection> {
  AttachmentList? _list;
  Object? _error;
  String? _busy; // id being opened, or 'upload'

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    try {
      final l = await context.api.attachments(context.companyId, widget.entityType, widget.entityId);
      if (mounted) setState(() { _list = l; _error = null; });
    } catch (e) {
      if (mounted) setState(() => _error = e);
    }
  }

  /// Downloads into the app's private cache (removed with the app, not visible to other apps) and opens it.
  Future<void> _open(AttachmentItem a) async {
    setState(() => _busy = a.id);
    try {
      final d = await context.api.downloadAttachment(context.companyId, a.id);
      final dir = Directory('${(await getTemporaryDirectory()).path}/attachments');
      await dir.create(recursive: true);
      final safe = a.fileName.replaceAll(RegExp(r'[^A-Za-z0-9._ -]'), '_');
      final file = File('${dir.path}/${a.id.substring(0, 8)}_$safe');
      await file.writeAsBytes(d.bytes, flush: true);
      final r = await OpenFilex.open(file.path, type: d.contentType);
      if (r.type != ResultType.done && mounted) showMessage(context, 'No app on this device can open ${a.fileName}.');
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    } finally {
      if (mounted) setState(() => _busy = null);
    }
  }

  Future<void> _upload(AttachmentList l) async {
    final picked = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: l.allowedExtensions.map((e) => e.replaceFirst('.', '')).toList(),
    );
    final f = picked.firstOrNull;
    if (f == null || !mounted) return;
    final size = await f.length();
    if (!mounted) return;
    if (size != null && size > l.maxBytes) return showMessage(context, 'The file is larger than ${fileSize(l.maxBytes)}.');
    setState(() => _busy = 'upload');
    try {
      final bytes = await f.readAsBytes();
      if (bytes.length > l.maxBytes) throw StateError('too large');
      if (!mounted) return;
      await context.api.uploadAttachment(context.companyId, widget.entityType, widget.entityId, f.name, bytes);
      if (mounted) showMessage(context, 'Attached ${f.name}.');
      await _load();
    } on StateError {
      if (mounted) showMessage(context, 'The file is larger than ${fileSize(l.maxBytes)}.');
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    } finally {
      if (mounted) setState(() => _busy = null);
    }
  }

  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    final l = _list;
    return Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
      Row(children: [
        Expanded(child: Text('Attachments', style: t.titleSmall)),
        if (l != null && l.canAttach && l.storageConfigured)
          TextButton.icon(
            onPressed: _busy == null ? () => _upload(l) : null,
            icon: _busy == 'upload' ? const SizedBox(width: 16, height: 16, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.attach_file),
            label: const Text('Attach'),
          ),
      ]),
      if (_error != null) Text(errorText(_error!)),
      if (l == null && _error == null) const LinearProgressIndicator(),
      if (l != null && !l.storageConfigured) const Text('File storage is not set up on the server.'),
      if (l != null && l.items.isEmpty && l.storageConfigured) const Text('No files attached.'),
      if (l != null)
        for (final a in l.items)
          ListTile(
            contentPadding: EdgeInsets.zero,
            leading: _busy == a.id ? const SizedBox(width: 24, height: 24, child: CircularProgressIndicator(strokeWidth: 2)) : const Icon(Icons.insert_drive_file_outlined),
            title: Text(a.fileName),
            subtitle: Text('${fileSize(a.sizeBytes)} · ${a.uploadedByName ?? ''} · ${day(a.uploadedAt)}${a.description == null ? '' : '\n${a.description}'}'),
            onTap: _busy == null ? () => _open(a) : null,
          ),
    ]);
  }
}
