import 'dart:typed_data';

import 'api_client.dart';
import '../security/app_lock.dart';
import 'models.dart';

/// The calls the app makes. Every permission is decided by the server; the app only hides what it cannot use.
class RajexApi {
  RajexApi(this.client);
  final ApiClient client;

  static const approvalKinds = {
    'journals', 'purchase-requisitions', 'purchase-orders', 'supplier-invoices', 'supplier-payments', 'tds-challans', 'sales-orders',
    'sales-invoices', 'customer-notes', 'stock-adjustments', 'leave', 'advances', 'reimbursements', 'asset-transactions', 'payroll',
  };

  String _c(String companyId) => '/api/v1/companies/$companyId';

  /// App protection settings of the deployment (app lock, screenshots); readable before signing in.
  Future<MobilePolicy> policy() async => MobilePolicy.fromJson(await client.getPublic('/api/v1/mobile/config') as Map<String, dynamic>);

  Future<Me> me() async => Me.fromJson(await client.get('/api/v1/auth/me') as Map<String, dynamic>);

  Future<int> financialYearStartMonth(String companyId) async =>
      ((await client.get(_c(companyId))) as Map<String, dynamic>)['financialYearStartMonth'] as int;

  Future<DashboardSummary> dashboard(String companyId, DateTime from, DateTime to) async => DashboardSummary.fromJson(
      await client.get('${_c(companyId)}/reports/executive', query: {'from': _d(from), 'to': _d(to)}) as Map<String, dynamic>);

  Future<ApprovalInbox> approvals(String companyId) async =>
      ApprovalInbox.fromJson(await client.get('${_c(companyId)}/approvals') as Map<String, dynamic>);

  Future<ApprovalDetail> approval(String companyId, String kind, String id) async =>
      ApprovalDetail.fromJson(await client.get('${_c(companyId)}/approvals/$kind/$id') as Map<String, dynamic>);

  Future<ApprovalDetail> approve(String companyId, String kind, String id, {String? note}) async => ApprovalDetail.fromJson(
      await client.post('${_c(companyId)}/approvals/$kind/$id/approve', {'note': (note?.trim().isEmpty ?? true) ? null : note!.trim()})
          as Map<String, dynamic>);

  Future<ApprovalDetail> reject(String companyId, String kind, String id, String reason) async => ApprovalDetail.fromJson(
      await client.post('${_c(companyId)}/approvals/$kind/$id/reject', {'reason': reason.trim()}) as Map<String, dynamic>);

  Future<NotificationPage> notifications(String companyId, {bool unreadOnly = false, int page = 1}) async => NotificationPage.fromJson(
      await client.get('${_c(companyId)}/notifications', query: {'unreadOnly': '$unreadOnly', 'page': '$page', 'pageSize': '30'})
          as Map<String, dynamic>);

  Future<int> unreadCount(String companyId) async =>
      ((await client.get('${_c(companyId)}/notifications/summary')) as Map<String, dynamic>)['unread'] as int;

  Future<void> markRead(String companyId, String id) => client.post('${_c(companyId)}/notifications/$id/read');
  Future<void> markAllRead(String companyId) => client.post('${_c(companyId)}/notifications/read-all');

  Future<AttachmentList> attachments(String companyId, String entityType, String entityId) async => AttachmentList.fromJson(
      await client.get('${_c(companyId)}/attachments', query: {'entityType': entityType, 'entityId': entityId}) as Map<String, dynamic>);

  Future<Download> downloadAttachment(String companyId, String id) => client.download('${_c(companyId)}/attachments/$id/download');

  Future<void> uploadAttachment(String companyId, String entityType, String entityId, String fileName, Uint8List bytes, {String? description}) =>
      client.upload('${_c(companyId)}/attachments',
          {'entityType': entityType, 'entityId': entityId, if (description != null && description.trim().isNotEmpty) 'description': description.trim()},
          fileName, bytes);

  Future<List<Map<String, dynamic>>> sessions() async => ((await client.get('/api/v1/auth/sessions')) as List).cast<Map<String, dynamic>>();
  Future<void> endSession(String id) => client.delete('/api/v1/auth/sessions/$id');

  static String _d(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
}
