// Data the app reads from the API. Amounts are for display only: the app never calculates with money.

DateTime? _date(Object? v) => v == null ? null : DateTime.parse(v as String).toLocal();
num? _num(Object? v) => v as num?;

class Membership {
  Membership.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        code = j['code'] as String,
        name = j['name'] as String,
        permissions = {...(j['permissions'] as List).cast<String>()},
        allBranches = j['allBranches'] as bool;
  final String id, code, name;
  final Set<String> permissions;
  final bool allBranches;
  bool has(String p) => permissions.contains(p);
}

class Me {
  Me.fromJson(Map<String, dynamic> j)
      : fullName = (j['user'] as Map)['fullName'] as String,
        email = (j['user'] as Map)['email'] as String,
        companies = (j['companies'] as List).map((c) => Membership.fromJson(c as Map<String, dynamic>)).toList();
  final String fullName, email;
  final List<Membership> companies;
}

/// The step of its approval chain a document waits for.
class ApprovalStep {
  ApprovalStep.fromJson(Map<String, dynamic> j)
      : number = j['number'] as int,
        of = j['of'] as int,
        label = j['label'] as String,
        roleName = j['roleName'] as String,
        yourTurn = j['yourTurn'] as bool;
  final int number, of;
  final String label, roleName;
  final bool yourTurn;
  bool get isLast => number >= of;
}

class ApprovalItem {
  ApprovalItem.fromJson(Map<String, dynamic> j)
      : kind = j['kind'] as String,
        kindLabel = j['kindLabel'] as String,
        id = j['id'] as String,
        reference = j['reference'] as String,
        date = DateTime.parse(j['date'] as String),
        title = j['title'] as String,
        subtitle = j['subtitle'] as String?,
        amount = _num(j['amount']),
        status = j['status'] as String,
        branchCode = j['branchCode'] as String?,
        createdByName = j['createdByName'] as String?,
        createdAt = _date(j['createdAt'])!,
        createdByMe = j['createdByMe'] as bool,
        attachmentType = j['attachmentType'] as String?,
        step = j['step'] == null ? null : ApprovalStep.fromJson(j['step'] as Map<String, dynamic>),
        pageId = j['pageId'] as String?;
  final String kind, kindLabel, id, reference, title, status;
  final DateTime date, createdAt;
  final String? subtitle, branchCode, createdByName, attachmentType;
  final num? amount;
  final bool createdByMe;

  /// Null when the document takes the ordinary approval by one person.
  final ApprovalStep? step;

  /// The document it belongs to, when that is another one (an amendment's purchase order).
  final String? pageId;
  bool get isPending => status == 'PendingApproval' || status == 'Pending';
}

class ApprovalDetail {
  ApprovalDetail.fromJson(Map<String, dynamic> j)
      : item = ApprovalItem.fromJson(j['item'] as Map<String, dynamic>),
        fields = (j['fields'] as List).map((f) => (label: f['label'] as String, value: f['value'] as String)).toList(),
        lines = (j['lines'] as List)
            .map((l) => (description: l['description'] as String, detail: l['detail'] as String?, amount: _num(l['amount'])))
            .toList();
  final ApprovalItem item;
  final List<({String label, String value})> fields;
  final List<({String description, String? detail, num? amount})> lines;
}

class ApprovalInbox {
  ApprovalInbox.fromJson(Map<String, dynamic> j)
      : items = (j['items'] as List).map((i) => ApprovalItem.fromJson(i as Map<String, dynamic>)).toList(),
        webOnly = (j['webOnly'] as List).map((w) => (label: w['label'] as String, count: w['count'] as int)).toList(),
        truncated = j['truncated'] as bool;
  final List<ApprovalItem> items;
  final List<({String label, int count})> webOnly;
  final bool truncated;
}

class NotificationItem {
  NotificationItem.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        kind = j['kind'] as String,
        event = j['event'] as String? ?? '',
        title = j['title'] as String,
        body = j['body'] as String?,
        link = j['link'] as String?,
        createdAt = _date(j['createdAt'])!,
        readAt = _date(j['readAt']),
        resolvedAt = _date(j['resolvedAt']);
  final String id, kind, event, title;
  final String? body, link;
  final DateTime createdAt;
  final DateTime? readAt, resolvedAt;
  bool get unread => readAt == null;

  /// The approval a notification points at ("journals/{id}" → kind journals), if it is one the inbox handles.
  ({String kind, String id})? approvalTarget(Set<String> kinds) {
    final m = RegExp(r'^([a-z-]+)/([0-9a-fA-F-]{36})$').firstMatch(link ?? '');
    if (m == null) return null;
    const aliases = {'leave-applications': 'leave', 'employee-advances': 'advances', 'payroll-runs': 'payroll'};
    final kind = aliases[m.group(1)] ?? m.group(1)!;
    return kinds.contains(kind) ? (kind: kind, id: m.group(2)!) : null;
  }
}

class NotificationPage {
  NotificationPage.fromJson(Map<String, dynamic> j)
      : items = ((j['page'] as Map)['items'] as List).map((n) => NotificationItem.fromJson(n as Map<String, dynamic>)).toList(),
        total = (j['page'] as Map)['total'] as int,
        unread = j['unread'] as int;
  final List<NotificationItem> items;
  final int total, unread;
}

class AttachmentItem {
  AttachmentItem.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        fileName = j['fileName'] as String,
        contentType = j['contentType'] as String,
        sizeBytes = j['sizeBytes'] as int,
        description = j['description'] as String?,
        uploadedByName = j['uploadedByName'] as String?,
        uploadedAt = _date(j['uploadedAt'])!;
  final String id, fileName, contentType;
  final int sizeBytes;
  final String? description, uploadedByName;
  final DateTime uploadedAt;
}

class AttachmentList {
  AttachmentList.fromJson(Map<String, dynamic> j)
      : items = (j['items'] as List).map((a) => AttachmentItem.fromJson(a as Map<String, dynamic>)).toList(),
        canAttach = j['canAttach'] as bool,
        storageConfigured = j['storageConfigured'] as bool,
        maxBytes = j['maxBytes'] as int,
        allowedExtensions = (j['allowedExtensions'] as List).cast<String>();
  final List<AttachmentItem> items;
  final bool canAttach, storageConfigured;
  final int maxBytes;
  final List<String> allowedExtensions;
}

/// The parts of the executive dashboard the app shows. A section is null when the user may not see its source report.
class DashboardSummary {
  DashboardSummary.fromJson(Map<String, dynamic> j)
      : from = DateTime.parse(j['from'] as String),
        to = DateTime.parse(j['to'] as String),
        finance = j['finance'] as Map<String, dynamic>?,
        sales = j['sales'] as Map<String, dynamic>?,
        purchases = j['purchases'] as Map<String, dynamic>?,
        inventory = j['inventory'] as Map<String, dynamic>?,
        approvals = (j['approvals'] as List).map((a) => (label: a['label'] as String, count: a['count'] as int)).toList(),
        notes = (j['notes'] as List).cast<String>();
  final DateTime from, to;
  final Map<String, dynamic>? finance, sales, purchases, inventory;
  final List<({String label, int count})> approvals;
  final List<String> notes;
  int get waiting => approvals.fold(0, (a, x) => a + x.count);
}

class CrmLead {
  CrmLead.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        code = j['code'] as String,
        name = j['name'] as String,
        companyName = j['companyName'] as String?,
        contactName = j['contactName'] as String?,
        phone = j['phone'] as String?,
        stage = j['stage'] as String,
        expectedValue = _num(j['expectedValue']) ?? 0,
        probabilityPercent = j['probabilityPercent'] as int,
        weightedValue = _num(j['weightedValue']) ?? 0,
        convertedCustomerId = j['convertedCustomerId'] as String?;
  final String id, code, name, stage;
  final String? companyName, contactName, phone, convertedCustomerId;
  final num expectedValue, weightedValue;
  final int probabilityPercent;
}

class CrmPipeline {
  CrmPipeline.fromJson(Map<String, dynamic> j)
      : totalLeads = j['totalLeads'] as int,
        openLeads = j['openLeads'] as int,
        wonLeads = j['wonLeads'] as int,
        totalOpenValue = _num(j['totalOpenValue']) ?? 0,
        weightedOpenValue = _num(j['weightedOpenValue']) ?? 0;
  final int totalLeads, openLeads, wonLeads;
  final num totalOpenValue, weightedOpenValue;
}

class ServiceTicketItem {
  ServiceTicketItem.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        number = j['number'] as String,
        customerName = j['customerName'] as String,
        subject = j['subject'] as String,
        priority = j['priority'] as String,
        status = j['status'] as String,
        contractRef = j['contractRef'] as String?;
  final String id, number, customerName, subject, priority, status;
  final String? contractRef;
}

class PosItem {
  PosItem.fromJson(Map<String, dynamic> j)
      : id = j['id'] as String,
        code = j['code'] as String,
        name = j['name'] as String,
        uom = j['uom'] as String,
        gstRate = _num(j['gstRate']) ?? 0,
        rate = _num(j['rate']) ?? 0,
        onHand = _num(j['onHand']) ?? 0;
  final String id, code, name, uom;
  final num gstRate, rate, onHand;
}

class PosCheckoutOutcome {
  PosCheckoutOutcome.fromJson(Map<String, dynamic> j)
      : invoiceId = j['invoiceId'] as String,
        invoiceNumber = j['invoiceNumber'] as String,
        receiptNumber = j['receiptNumber'] as String,
        totalAmount = _num(j['totalAmount']) ?? 0,
        changeDue = _num(j['changeDue']) ?? 0;
  final String invoiceId, invoiceNumber, receiptNumber;
  final num totalAmount, changeDue;
}

