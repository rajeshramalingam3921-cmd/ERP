import 'dart:typed_data';

import 'api_client.dart';
import '../security/app_lock.dart';
import 'models.dart';

/// The calls the app makes. Every permission is decided by the server; the app only hides what it cannot use.
class RajexApi {
  RajexApi(this.client);
  final ApiClient client;

  static const approvalKinds = {
    'journals', 'purchase-requisitions', 'purchase-orders', 'po-amendments', 'supplier-invoices', 'supplier-payments', 'tds-challans',
    'sales-orders', 'sales-invoices', 'customer-notes', 'stock-adjustments', 'production-orders', 'leave', 'advances', 'reimbursements',
    'asset-transactions', 'payroll',
  };

  String _c(String companyId) => '/api/v1/companies/$companyId';

  /// App protection settings of the deployment (app lock, screenshots); readable before signing in.
  Future<MobilePolicy> policy() async => MobilePolicy.fromJson(await client.getPublic('/api/v1/mobile/config') as Map<String, dynamic>);

  Future<Me> me() async => Me.fromJson(await client.get('/api/v1/auth/me') as Map<String, dynamic>);

  Future<int> financialYearStartMonth(String companyId) async =>
      ((await client.get(_c(companyId))) as Map<String, dynamic>)['financialYearStartMonth'] as int;

  Future<DashboardSummary> dashboard(String companyId, DateTime from, DateTime to) async => DashboardSummary.fromJson(
      await client.get('${_c(companyId)}/reports/executive', query: {'from': _d(from), 'to': _d(to)}) as Map<String, dynamic>);

  Future<ApprovalInbox> approvals(String companyId, {String? kind}) async => ApprovalInbox.fromJson(
      await client.get('${_c(companyId)}/approvals', query: kind == null ? null : {'kind': kind}) as Map<String, dynamic>);

  /// The approval a notification is about, or null when there is none to open. The notification of an amendment points at its purchase
  /// order, so the amendment that waits is looked up.
  Future<({String kind, String id})?> approvalOf(String companyId, NotificationItem n) async {
    final target = n.approvalTarget(approvalKinds);
    if (target == null || !n.event.startsWith('purchase_order.amend')) return target;
    final a = (await approvals(companyId, kind: 'po-amendments')).items.where((i) => i.pageId == target.id).firstOrNull;
    return a == null ? null : (kind: a.kind, id: a.id);
  }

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

  // Phase 11 Mobile CRM & POS endpoints
  Future<List<CrmLead>> crmLeads(String companyId) async =>
      ((await client.get('${_c(companyId)}/crm/leads')) as List).map((e) => CrmLead.fromJson(e as Map<String, dynamic>)).toList();

  Future<CrmPipeline> crmPipeline(String companyId) async =>
      CrmPipeline.fromJson(await client.get('${_c(companyId)}/crm/pipeline') as Map<String, dynamic>);

  Future<CrmLead> createLead(String companyId, {required String name, String? companyName, String? phone, double expectedValue = 0, int probability = 25}) async =>
      CrmLead.fromJson(await client.post('${_c(companyId)}/crm/leads', {
        'name': name.trim(),
        'companyName': companyName?.trim().isEmpty == true ? null : companyName?.trim(),
        'phone': phone?.trim().isEmpty == true ? null : phone?.trim(),
        'stage': 'New',
        'expectedValue': expectedValue,
        'probabilityPercent': probability,
      }) as Map<String, dynamic>);

  Future<List<ServiceTicketItem>> serviceTickets(String companyId) async =>
      ((await client.get('${_c(companyId)}/crm/tickets')) as List).map((e) => ServiceTicketItem.fromJson(e as Map<String, dynamic>)).toList();

  Future<List<Map<String, dynamic>>> branches(String companyId) async =>
      ((await client.get('${_c(companyId)}/branches')) as List).cast<Map<String, dynamic>>();

  Future<List<Map<String, dynamic>>> warehouses(String companyId) async =>
      ((await client.get('${_c(companyId)}/warehouses')) as List).cast<Map<String, dynamic>>();

  Future<List<Map<String, dynamic>>> accounts(String companyId) async =>
      ((await client.get('${_c(companyId)}/accounts')) as List).cast<Map<String, dynamic>>();

  Future<List<PosItem>> posItems(String companyId, String warehouseId, {String? search}) async =>
      ((await client.get('${_c(companyId)}/pos/items', query: {'warehouseId': warehouseId, if (search != null && search.trim().isNotEmpty) 'search': search.trim()})) as List)
          .map((e) => PosItem.fromJson(e as Map<String, dynamic>))
          .toList();

  Future<PosCheckoutOutcome> posCheckout(String companyId, Map<String, dynamic> body) async =>
      PosCheckoutOutcome.fromJson(await client.post('${_c(companyId)}/pos/checkout', body) as Map<String, dynamic>);

  // P2 Factory Floor, Warehouse, Maintenance & ESS endpoints
  Future<List<Map<String, dynamic>>> warehouseBins(String companyId) async =>
      ((await client.get('${_c(companyId)}/warehouse-bins')) as List).cast<Map<String, dynamic>>();

  Future<List<Map<String, dynamic>>> unbinnedStock(String companyId) async =>
      ((await client.get('${_c(companyId)}/warehouse-bins/unbinned')) as List).cast<Map<String, dynamic>>();

  Future<List<Map<String, dynamic>>> binStock(String companyId) async =>
      ((await client.get('${_c(companyId)}/warehouse-bins/stock')) as List).cast<Map<String, dynamic>>();

  Future<Map<String, dynamic>> putawayToBin(String companyId, {required String warehouseId, required String itemId, required String toBinId, required double quantity}) async =>
      (await client.post('${_c(companyId)}/warehouse-bins/putaway', {
        'warehouseId': warehouseId, 'itemId': itemId, 'toBinId': toBinId, 'quantity': quantity,
      })) as Map<String, dynamic>;

  Future<Map<String, dynamic>> operationClocks(String companyId) async =>
      (await client.get('${_c(companyId)}/manufacturing/clocks')) as Map<String, dynamic>;

  Future<List<Map<String, dynamic>>> maintenanceRequests(String companyId) async =>
      ((await client.get('${_c(companyId)}/maintenance/requests')) as List).cast<Map<String, dynamic>>();

  Future<List<Map<String, dynamic>>> maintenanceEquipment(String companyId) async =>
      ((await client.get('${_c(companyId)}/maintenance/requests/equipment')) as List).cast<Map<String, dynamic>>();

  Future<Map<String, dynamic>> createMaintenanceRequest(String companyId, {required String equipmentId, required String summary, String priority = 'Normal'}) async =>
      (await client.post('${_c(companyId)}/maintenance/requests', {
        'equipmentId': equipmentId, 'summary': summary.trim(), 'priority': priority,
      })) as Map<String, dynamic>;

  Future<Map<String, dynamic>> essProfile(String companyId) async =>
      (await client.get('${_c(companyId)}/ess/profile')) as Map<String, dynamic>;

  Future<List<Map<String, dynamic>>> essPayslips(String companyId) async =>
      ((await client.get('${_c(companyId)}/ess/payslips')) as List).cast<Map<String, dynamic>>();

  Future<Map<String, dynamic>> essLeave(String companyId) async =>
      (await client.get('${_c(companyId)}/ess/leave')) as Map<String, dynamic>;

  static String _d(DateTime d) => '${d.year.toString().padLeft(4, '0')}-${d.month.toString().padLeft(2, '0')}-${d.day.toString().padLeft(2, '0')}';
}
