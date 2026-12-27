import 'package:material_ui/material_ui.dart';

import '../widgets/common.dart';

/// Factory-floor, Warehouse, Maintenance & Employee Self-Service hub tab.
/// Loads nothing on home cold-start; each screen calls the live REST API only when opened.
class OperationsHubScreen extends StatelessWidget {
  const OperationsHubScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final company = SessionScope.of(context).company!;
    final canInventory = company.has('inventory.view');
    final canMaint = company.has('maintenance.view') || company.has('company.view');

    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('Plant Operations & Self-Service', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 12),
        if (canInventory) ...[
          Card(
            child: ListTile(
              key: const Key('open-warehouse-bins'),
              leading: const Icon(Icons.inventory_2_outlined),
              title: const Text('Warehouse Bins & Putaway'),
              subtitle: const Text('View bin stock, capacity utilisation, and put away unbinned stock'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileWarehouseBinsScreen())),
            ),
          ),
          Card(
            child: ListTile(
              key: const Key('open-shop-floor'),
              leading: const Icon(Icons.precision_manufacturing_outlined),
              title: const Text('Shop-Floor Operation Clocks'),
              subtitle: const Text('Inspect running and recent shop-floor work order timers'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileShopFloorScreen())),
            ),
          ),
        ],
        if (canMaint)
          Card(
            child: ListTile(
              key: const Key('open-maintenance'),
              leading: const Icon(Icons.engineering_outlined),
              title: const Text('Maintenance Requests'),
              subtitle: const Text('Report equipment breakdowns and track request status'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileMaintenanceScreen())),
            ),
          ),
        Card(
          child: ListTile(
            key: const Key('open-ess'),
            leading: const Icon(Icons.badge_outlined),
            title: const Text('Employee Self-Service (ESS)'),
            subtitle: const Text('View my profile, leave balances, and recent payslips'),
            trailing: const Icon(Icons.chevron_right),
            onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileEssScreen())),
          ),
        ),
      ],
    );
  }
}

class MobileWarehouseBinsScreen extends StatefulWidget {
  const MobileWarehouseBinsScreen({super.key});
  @override
  State<MobileWarehouseBinsScreen> createState() => _MobileWarehouseBinsScreenState();
}

class _MobileWarehouseBinsScreenState extends State<MobileWarehouseBinsScreen> {
  Future<void> _putaway(Map<String, dynamic> row, List<Map<String, dynamic>> bins, Future<void> Function() reload) async {
    final whBins = bins.where((b) => b['warehouseId'] == row['warehouseId'] && b['isActive'] == true).toList();
    if (whBins.isEmpty) {
      if (mounted) showMessage(context, 'No active bins in this warehouse.');
      return;
    }
    var selectedBinId = (row['defaultBinId'] as String?) ?? whBins.first['id'] as String;
    final qtyCtrl = TextEditingController(text: '${row['unbinnedQuantity']}');
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setS) => AlertDialog(
          title: Text('Put away ${row['itemCode']}'),
          content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
            DropdownButton<String>(
              value: selectedBinId,
              isExpanded: true,
              items: whBins.map((b) => DropdownMenuItem(value: b['id'] as String, child: Text('${b['code']}'))).toList(),
              onChanged: (v) { if (v != null) setS(() => selectedBinId = v); },
            ),
            const SizedBox(height: 8),
            TextField(controller: qtyCtrl, keyboardType: const TextInputType.numberWithOptions(decimal: true), decoration: const InputDecoration(labelText: 'Quantity')),
          ]),
          actions: [
            TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
            FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Put away')),
          ],
        ),
      ),
    );
    final rawQty = qtyCtrl.text.trim();
    qtyCtrl.dispose();
    if (ok != true || !mounted) return;
    final qty = double.tryParse(rawQty) ?? 0;
    if (qty <= 0) return;
    try {
      await context.api.putawayToBin(
        context.companyId,
        warehouseId: row['warehouseId'] as String,
        itemId: row['itemId'] as String,
        toBinId: selectedBinId,
        quantity: qty,
      );
      if (mounted) {
        showMessage(context, 'Stock put away into bin.');
        await reload();
      }
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
  }

  @override
  Widget build(BuildContext context) {
    final canTransfer = SessionScope.of(context).company!.has('inventory.transfer');
    return Scaffold(
      appBar: AppBar(title: const Text('Warehouse Bins & Putaway')),
      body: Loader<(List<Map<String, dynamic>>, List<Map<String, dynamic>>, List<Map<String, dynamic>>)>(
        load: () async {
          final api = context.api;
          final cid = context.companyId;
          final r = await Future.wait([api.warehouseBins(cid), api.unbinnedStock(cid), api.binStock(cid)]);
          return (r[0], r[1], r[2]);
        },
        builder: (context, data, reload) {
          final (bins, unbinned, stock) = data;
          return ListView(
            padding: const EdgeInsets.all(16),
            children: [
              Text('Awaiting Putaway (${unbinned.length})', style: Theme.of(context).textTheme.titleSmall),
              const SizedBox(height: 8),
              if (unbinned.isEmpty)
                const Card(child: ListTile(title: Text('All warehouse stock is placed in bins.')))
              else
                ...unbinned.map((u) => Card(
                  child: ListTile(
                    title: Text('${u['itemCode']} · ${u['itemName']}'),
                    subtitle: Text('${u['warehouseCode']} · Unbinned: ${u['unbinnedQuantity']}'),
                    trailing: canTransfer
                        ? FilledButton.tonal(onPressed: () => _putaway(u, bins, reload), child: const Text('Put away'))
                        : null,
                  ),
                )),
              const SizedBox(height: 16),
              Text('Bin Stock Balances (${stock.length})', style: Theme.of(context).textTheme.titleSmall),
              const SizedBox(height: 8),
              if (stock.isEmpty)
                const Card(child: ListTile(title: Text('No stock placed in bins yet.')))
              else
                ...stock.map((s) => Card(
                  child: ListTile(
                    title: Text('${s['binCode']} — ${s['itemCode']}'),
                    subtitle: Text('${s['warehouseCode']} · ${s['itemName']}'),
                    trailing: Text('${s['quantity']}', style: Theme.of(context).textTheme.titleMedium),
                  ),
                )),
            ],
          );
        },
      ),
    );
  }
}

class MobileShopFloorScreen extends StatelessWidget {
  const MobileShopFloorScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Shop-Floor Operation Clocks')),
      body: Loader<Map<String, dynamic>>(
        load: () => context.api.operationClocks(context.companyId),
        builder: (context, board, _) {
          final items = ((board['clocks'] ?? board['items'] ?? const []) as List).cast<Map<String, dynamic>>();
          if (items.isEmpty) return const EmptyState(icon: Icons.timer_outlined, title: 'No active or recent shop-floor clocks.');
          return ListView.builder(
            padding: const EdgeInsets.all(16),
            itemCount: items.length,
            itemBuilder: (_, i) {
              final c = items[i];
              return Card(
                child: ListTile(
                  leading: Icon(c['status'] == 'Running' ? Icons.play_circle_filled : Icons.check_circle_outline),
                  title: Text('${c['orderNumber'] ?? ''} · ${c['operationDescription'] ?? c['workCentreCode'] ?? 'Operation'}'),
                  subtitle: Text('Status: ${c['status'] ?? '—'} · Operator: ${c['operatorName'] ?? '—'}'),
                  trailing: Text('${c['elapsedMinutes'] ?? c['runMinutes'] ?? 0}m'),
                ),
              );
            },
          );
        },
      ),
    );
  }
}

class MobileMaintenanceScreen extends StatefulWidget {
  const MobileMaintenanceScreen({super.key});
  @override
  State<MobileMaintenanceScreen> createState() => _MobileMaintenanceScreenState();
}

class _MobileMaintenanceScreenState extends State<MobileMaintenanceScreen> {
  int _reloadTick = 0;

  Future<void> _reportBreakdown() async {
    try {
      final equip = await context.api.maintenanceEquipment(context.companyId);
      if (!mounted) return;
      if (equip.isEmpty) {
        showMessage(context, 'No equipment configured yet.');
        return;
      }
      var equipId = equip.first['id'] as String;
      var priority = 'High';
      final summaryCtrl = TextEditingController();
      final ok = await showDialog<bool>(
        context: context,
        builder: (ctx) => StatefulBuilder(
          builder: (ctx, setS) => AlertDialog(
            title: const Text('Report Breakdown'),
            content: Column(mainAxisSize: MainAxisSize.min, crossAxisAlignment: CrossAxisAlignment.stretch, children: [
              DropdownButton<String>(
                value: equipId,
                isExpanded: true,
                items: equip.map((e) => DropdownMenuItem(value: e['id'] as String, child: Text('${e['code']} · ${e['name']}'))).toList(),
                onChanged: (v) { if (v != null) setS(() => equipId = v); },
              ),
              const SizedBox(height: 8),
              DropdownButton<String>(
                value: priority,
                isExpanded: true,
                items: const ['Low', 'Normal', 'High', 'Critical'].map((p) => DropdownMenuItem(value: p, child: Text(p))).toList(),
                onChanged: (v) { if (v != null) setS(() => priority = v); },
              ),
              const SizedBox(height: 8),
              TextField(controller: summaryCtrl, decoration: const InputDecoration(labelText: 'Problem summary')),
            ]),
            actions: [
              TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
              FilledButton(onPressed: () => Navigator.pop(ctx, true), child: const Text('Submit')),
            ],
          ),
        ),
      );
      final text = summaryCtrl.text.trim();
      summaryCtrl.dispose();
      if (ok != true || !mounted || text.isEmpty) return;
      await context.api.createMaintenanceRequest(context.companyId, equipmentId: equipId, summary: text, priority: priority);
      if (mounted) {
        showMessage(context, 'Maintenance request raised.');
        setState(() => _reloadTick++);
      }
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Maintenance Requests')),
      floatingActionButton: FloatingActionButton.extended(
        key: const Key('add-maint-req'),
        onPressed: _reportBreakdown,
        icon: const Icon(Icons.add_alert_outlined),
        label: const Text('Report'),
      ),
      body: Loader<List<Map<String, dynamic>>>(
        key: ValueKey(_reloadTick),
        load: () => context.api.maintenanceRequests(context.companyId),
        builder: (context, items, _) {
          if (items.isEmpty) return const EmptyState(icon: Icons.engineering_outlined, title: 'No maintenance requests yet.');
          return ListView.builder(
            padding: const EdgeInsets.all(16),
            itemCount: items.length,
            itemBuilder: (_, i) {
              final r = items[i];
              return Card(
                child: ListTile(
                  title: Text('${r['number'] ?? ''} · ${r['summary'] ?? ''}'),
                  subtitle: Text('${r['equipmentCode'] ?? ''} · Priority: ${r['priority'] ?? 'Normal'}'),
                  trailing: Chip(label: Text('${r['status'] ?? ''}')),
                ),
              );
            },
          );
        },
      ),
    );
  }
}

class MobileEssScreen extends StatelessWidget {
  const MobileEssScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Employee Self-Service')),
      body: Loader<(Map<String, dynamic>, List<Map<String, dynamic>>, Map<String, dynamic>)>(
        load: () async {
          final api = context.api;
          final cid = context.companyId;
          final profile = await api.essProfile(cid);
          final slips = await api.essPayslips(cid);
          final leave = await api.essLeave(cid);
          return (profile, slips, leave);
        },
        builder: (context, data, _) {
          final (profile, slips, leave) = data;
          final linked = profile['linked'] == true;
          final balances = ((leave['balances'] ?? const []) as List).cast<Map<String, dynamic>>();
          return ListView(
            padding: const EdgeInsets.all(16),
            children: [
              Card(
                child: ListTile(
                  leading: const Icon(Icons.person_outline),
                  title: Text('${profile['fullName'] ?? profile['employeeName'] ?? 'My Profile'}'),
                  subtitle: Text(linked ? '${profile['employeeCode'] ?? ''} · ${profile['departmentName'] ?? ''} · ${profile['designationName'] ?? ''}' : 'No employee record linked to this login yet.'),
                ),
              ),
              const SizedBox(height: 12),
              Text('Leave Balances (${balances.length})', style: Theme.of(context).textTheme.titleSmall),
              const SizedBox(height: 6),
              if (balances.isEmpty)
                const Card(child: ListTile(title: Text('No leave balances available.')))
              else
                ...balances.map((b) => Card(
                  child: ListTile(
                    title: Text('${b['leaveTypeName'] ?? b['leaveTypeCode'] ?? ''}'),
                    trailing: Text('${b['remaining'] ?? b['balance'] ?? 0} d'),
                  ),
                )),
              const SizedBox(height: 12),
              Text('Recent Payslips (${slips.length})', style: Theme.of(context).textTheme.titleSmall),
              const SizedBox(height: 6),
              if (slips.isEmpty)
                const Card(child: ListTile(title: Text('No payslips issued yet.')))
              else
                ...slips.take(6).map((p) => Card(
                  child: ListTile(
                    title: Text('${p['periodLabel'] ?? p['month'] ?? 'Payslip'}'),
                    subtitle: Text('Status: ${p['status'] ?? 'Posted'}'),
                    trailing: Text('₹${p['netPay'] ?? 0}'),
                  ),
                )),
            ],
          );
        },
      ),
    );
  }
}
