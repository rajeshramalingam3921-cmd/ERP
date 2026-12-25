import 'package:flutter_test/flutter_test.dart';
import 'package:rajex_mobile/api/models.dart';
import 'package:rajex_mobile/api/rajex_api.dart';
import 'package:rajex_mobile/util/format.dart';

void main() {
  test('amounts use Indian grouping and rupees', () {
    expect(money(1234567.5), '₹12,34,567.50');
    expect(money(-500), '−₹500.00');
    expect(money(null), '');
  });

  test('financial year to date follows the company start month', () {
    expect(financialYearToDate(4, DateTime(2026, 12, 9)).from, DateTime(2026, 4, 1));
    expect(financialYearToDate(4, DateTime(2027, 2, 1)).from, DateTime(2026, 4, 1));
    expect(financialYearToDate(1, DateTime(2027, 2, 1)).from, DateTime(2027, 1, 1));
    expect(monthToDate(DateTime(2026, 12, 9)).from, DateTime(2026, 12, 1));
  });

  test('notification links open the matching approval', () {
    NotificationItem n(String? link) => NotificationItem.fromJson({
          'id': '1', 'kind': 'ApprovalRequest', 'title': 't', 'body': null, 'link': link, 'createdAt': '2026-12-09T10:00:00Z', 'readAt': null, 'resolvedAt': null,
        });
    const id = '3f2b8a51-0c4e-4d43-9a57-0b0f2a9e1c11';
    expect(n('journals/$id').approvalTarget(RajexApi.approvalKinds), (kind: 'journals', id: id));
    expect(n('leave-applications/$id').approvalTarget(RajexApi.approvalKinds), (kind: 'leave', id: id));
    expect(n('production-orders/$id').approvalTarget(RajexApi.approvalKinds), (kind: 'production-orders', id: id));
    expect(n('inventory/availability').approvalTarget(RajexApi.approvalKinds), isNull);
    expect(n('budgets/$id').approvalTarget(RajexApi.approvalKinds), isNull);
    expect(n(null).approvalTarget(RajexApi.approvalKinds), isNull);
  });

  test('status names read as words', () {
    expect(statusLabel('PendingApproval'), 'Pending approval');
    expect(statusLabel('Draft'), 'Draft');
    expect(statusLabel('PartiallyPaid'), 'Partially paid');
    expect(statusLabel(''), '');
  });
}
