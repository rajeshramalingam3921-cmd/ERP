import 'dart:convert';

import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'app_flow_test.dart' show base, co, pumpApp;
import 'fake_server.dart';

FakeServer crmPosServer() {
  final s = FakeServer();
  s.get('/api/v1/auth/me', (_) => {
        'user': {'id': 'u', 'email': 'sales@example.com', 'fullName': 'Priya S', 'isSystemAdmin': false},
        'companies': [
          {
            'id': co, 'code': 'C0', 'name': 'Pro Retail',
            'permissions': ['company.view', 'sales.view', 'sales.create', 'sales.invoice', 'receipts.create'],
            'allBranches': true,
          },
        ],
      });
  s.get(base, (_) => {'id': co, 'financialYearStartMonth': 4});
  s.get('$base/reports/executive', (_) => {'from': '2026-04-01', 'to': '2026-12-13', 'approvals': [], 'notes': []});
  s.get('$base/notifications/summary', (_) => {'unread': 0, 'openRequests': 0, 'latest': []});
  s.get('$base/notifications', (_) => {'page': {'items': [], 'page': 1, 'pageSize': 30, 'total': 0}, 'unread': 0});
  s.get('$base/approvals', (_) => {'items': [], 'webOnly': [], 'truncated': false});
  s.get('$base/crm/pipeline', (_) => {'totalLeads': 1, 'openLeads': 1, 'wonLeads': 0, 'totalOpenValue': 100000, 'weightedOpenValue': 50000});
  s.get('$base/crm/leads', (_) => [
        {'id': 'l1', 'code': 'LD-01', 'name': 'Chennai Hospital Deal', 'companyName': 'Apollo Care', 'stage': 'Proposal', 'expectedValue': 100000, 'probabilityPercent': 50, 'weightedValue': 50000},
      ]);
  s.post('$base/crm/leads', (r) {
    final b = jsonDecode(r.body) as Map<String, dynamic>;
    return {'id': 'l2', 'code': 'LD-02', 'name': b['name'], 'companyName': b['companyName'], 'stage': 'New', 'expectedValue': b['expectedValue'], 'probabilityPercent': 25, 'weightedValue': 12500};
  });
  s.get('$base/crm/tickets', (_) => [
        {'id': 't1', 'number': 'SRV-2026-00001', 'customerName': 'Apollo Care', 'subject': 'UPS Battery AMC', 'priority': 'High', 'status': 'Open', 'contractRef': 'AMC-01'},
      ]);
  s.get('$base/branches', (_) => [{'id': 'b1', 'code': 'HO', 'name': 'Head Office'}]);
  s.get('$base/warehouses', (_) => [{'id': 'w1', 'code': 'MAIN', 'name': 'Main Store'}]);
  s.get('$base/accounts', (_) => [{'id': 'a1', 'code': '1110', 'name': 'Cash', 'isGroup': false, 'subtype': 'Cash'}]);
  s.get('$base/pos/items', (_) => [
        {'id': 'i1', 'code': 'SKU1', 'name': 'Thermal Paper Roll', 'uom': 'NOS', 'gstRate': 18, 'rate': 100, 'onHand': 50},
      ]);
  s.post('$base/pos/checkout', (_) => {
        'invoiceId': 'inv1', 'invoiceNumber': 'SI/HO/26-27/0001', 'receiptNumber': 'CR/HO/26-27/0001', 'totalAmount': 118, 'changeDue': 0,
      });
  return s;
}

void main() {
  testWidgets('CRM Leads, Service Tickets, and Retail POS work on mobile', (tester) async {
    final s = crmPosServer();
    await pumpApp(tester, s, refreshToken: 'refresh-1');

    // Open CRM & POS tab.
    await tester.tap(find.text('CRM & POS'));
    await tester.pumpAndSettle();

    // 1. CRM Leads & create lead.
    await tester.tap(find.byKey(const Key('open-crm')));
    await tester.pumpAndSettle();
    expect(find.text('Chennai Hospital Deal'), findsOneWidget);

    await tester.tap(find.byKey(const Key('add-lead')));
    await tester.pumpAndSettle();
    await tester.enterText(find.byKey(const Key('lead-name')), 'Madurai Textile Order');
    await tester.tap(find.byKey(const Key('save-lead')));
    await tester.pumpAndSettle();
    expect(s.requests.any((r) => r.method == 'POST' && r.url.path == '$base/crm/leads'), isTrue);

    await tester.pageBack();
    await tester.pumpAndSettle();

    // 2. Service Tickets.
    await tester.tap(find.byKey(const Key('open-tickets')));
    await tester.pumpAndSettle();
    expect(find.text('UPS Battery AMC'), findsOneWidget);

    await tester.pageBack();
    await tester.pumpAndSettle();

    // 3. Retail POS Quick Billing checkout.
    await tester.tap(find.byKey(const Key('open-pos')));
    await tester.pumpAndSettle();
    expect(find.text('Thermal Paper Roll'), findsOneWidget);
    await tester.tap(find.byKey(const Key('add-SKU1')));
    await tester.pumpAndSettle();
    await tester.tap(find.byKey(const Key('pos-checkout')));
    await tester.pumpAndSettle();
    expect(find.text('Posted SI/HO/26-27/0001'), findsOneWidget);
  });
}
