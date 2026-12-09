import 'dart:io';

import 'package:path_provider/path_provider.dart';

/// Opened attachments are written to the app's private temporary folder so another app can show them. They are removed when
/// the user signs out, when the session ends and when the app starts, so documents do not stay on the phone.
class AttachmentCache {
  static Future<Directory> directory() async {
    final dir = Directory('${(await getTemporaryDirectory()).path}/attachments');
    await dir.create(recursive: true);
    return dir;
  }

  static Future<void> clear() async {
    try {
      final dir = Directory('${(await getTemporaryDirectory()).path}/attachments');
      if (await dir.exists()) await dir.delete(recursive: true);
    } catch (_) {
      // A file still open in a viewer app may not be removable now; the next start tries again.
    }
  }
}
