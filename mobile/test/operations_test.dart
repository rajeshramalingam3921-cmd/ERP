import 'package:flutter_test/flutter_test.dart';
import 'package:material_ui/material_ui.dart';

import 'app_flow_test.dart' show base, co, pumpApp;
import 'fake_server.dart';

FakeServer operationsServer() {
  final s = FakeServer();
  s.get('/api/v1/auth/me', (_) => {
        'user': {'id': 'u', 'email': 'ops@example.com', 'fullName': 'Karthik R', 'isSystemAdmin': false},
        'companies': [
          {
            'id': co, 'code': 'C0', 'name': 'Vornlo Plant',
            'permissions': ['company.view', 'inventory.view', 'inventory.transfer', 'maintenance.view'],
            'allBranches': true,
          },
        ],
      });
  s.get(base, (_) => {'id': co, 'financialYearStartMonth': 4});
  s.get('$base/reports/executive', (_) => {'from': '2026-04-01', 'to': '2026-12-26', 'approvals': [], 'notes': []});
  s.get('$base/notifications/summary', (_) => {'unread': 0, 'openRequests': 0, 'latest': []});
  s.get('$base/notifications', (_) => {'page': {'items': [], 'page': 1, 'pageSize': 30, 'total': 0}, 'unread': 0});
  s.get('$base/approvals', (_) => {'items': [], 'webOnly': [], 'truncated': false});
  s.get('$base/warehouse-bins', (_) => [
        {'id': 'b1', 'warehouseId': 'w1', 'warehouseCode': 'MAIN', 'code': 'Z1-R1-B1', 'isActive': true},
      ]);
  s.get('$base/warehouse-bins/unbinned', (_) => [
        {'warehouseId': 'w1', 'warehouseCode': 'MAIN', 'itemId': 'i1', 'itemCode': 'RM-01', 'itemName': 'Steel Rod', 'unbinnedQuantity': 25, 'defaultBinId': 'b1'},
      ]);
  s.get('$base/warehouse-bins/stock', (_) => [
        {'binId': 'b1', 'binCode': 'Z1-R1-B1', 'warehouseId': 'w1', 'warehouseCode': 'MAIN', 'itemId': 'i1', 'itemCode': 'RM-01', 'itemName': 'Steel Rod', 'quantity': 75},
      ]);
  s.get('$base/manufacturing/clocks', (_) => {
        'items': [{'id': 'c1', 'orderNumber': 'MO-001', 'operationDescription': 'CNC Milling', 'status': 'Running', 'operatorName': 'Surya', 'elapsedMinutes': 42}],
      });
  s.get('$base/maintenance/requests', (_) => [
        {'id': 'm1', 'number': 'MR-001', 'equipmentCode': 'CNC-01', 'summary': 'Coolant pump noise', 'priority': 'High', 'status': 'Open'},
      ]);
  s.get('$base/ess/profile', (_) => {'linked': true, 'fullName': 'Karthik R', 'employeeCode': 'EMP-001', 'departmentName': 'Production', 'designationName': 'Supervisor'});
  s.get('$base/ess/payslips', (_) => [{'periodLabel': 'Nov 2026', 'status': 'Posted', 'netPay': 48500}]);
  s.get('$base/ess/leave', (_) => {'balances': [{'leaveTypeName': 'Casual Leave', 'remaining': 7}]});
  return s;
}

void main() {
  testWidgets('Operations tab opens Warehouse Bins, Shop-Floor Clocks, Maintenance and ESS', (tester) async {
    final s = operationsServer();
    await pumpApp(tester, s, refreshToken: 'refresh-1');

    await tester.tap(find.text('Operations'));
    await tester.pumpAndSettle();

    // 1. Warehouse Bins & Putaway
    await tester.tap(find.byKey(const Key('open-warehouse-bins')));
    await tester.pumpAndSettle();
    expect(find.text('RM-01 · Steel Rod'), findsOneWidget);
    expect(find.text('Z1-R1-B1 — RM-01'), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();

    // 2. Shop-Floor Clocks
    await tester.tap(find.byKey(const Key('open-shop-floor')));
    await tester.pumpAndSettle();
    expect(find.text('MO-001 · CNC Milling'), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();

    // 3. Maintenance Requests
    await tester.tap(find.byKey(const Key('open-maintenance')));
    await tester.pumpAndSettle();
    expect(find.text('MR-001 · Coolant pump noise'), findsOneWidget);
    await tester.pageBack();
    await tester.pumpAndSettle();

    // 4. Employee Self-Service
    await tester.tap(find.byKey(const Key('open-ess')));
    await tester.pumpAndSettle();
    expect(find.text('Karthik R'), findsOneWidget);
    expect(find.text('Casual Leave'), findsOneWidget);
    expect(find.text('₹48500'), findsOneWidget);
  });
}
