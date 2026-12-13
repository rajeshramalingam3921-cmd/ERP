import 'package:material_ui/material_ui.dart';

import '../api/models.dart';
import '../util/format.dart';
import '../widgets/common.dart';

/// Hub tab for field sales & retail staff: CRM Leads, Service/AMC Tickets, and Retail POS Quick Billing.
/// Does not issue network requests until the user opens a module, keeping home cold-start fast.
class CrmPosHubScreen extends StatelessWidget {
  const CrmPosHubScreen({super.key});

  @override
  Widget build(BuildContext context) {
    final company = SessionScope.of(context).company!;
    final canSalesView = company.has('sales.view');
    final canPos = company.has('sales.invoice') && company.has('receipts.create');

    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        Text('Field Sales, CRM & POS', style: Theme.of(context).textTheme.titleMedium),
        const SizedBox(height: 12),
        if (canPos)
          Card(
            child: ListTile(
              key: const Key('open-pos'),
              leading: const Icon(Icons.point_of_sale),
              title: const Text('Retail POS Quick Billing'),
              subtitle: const Text('Search stock items, build a cart, and post GST bill + cash/UPI receipt'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobilePosScreen())),
            ),
          ),
        if (canSalesView) ...[
          Card(
            child: ListTile(
              key: const Key('open-crm'),
              leading: const Icon(Icons.trending_up),
              title: const Text('CRM Leads & Pipeline'),
              subtitle: const Text('Track opportunities, weighted forecast, and add new leads on the go'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileCrmLeadsScreen())),
            ),
          ),
          Card(
            child: ListTile(
              key: const Key('open-tickets'),
              leading: const Icon(Icons.build_outlined),
              title: const Text('Service & AMC Tickets'),
              subtitle: const Text('Inspect customer warranty & AMC support tickets'),
              trailing: const Icon(Icons.chevron_right),
              onTap: () => Navigator.of(context).push(MaterialPageRoute(builder: (_) => const MobileTicketsScreen())),
            ),
          ),
        ],
        if (!canPos && !canSalesView)
          const Padding(
            padding: EdgeInsets.only(top: 32),
            child: Text('Your role does not have Sales or POS permissions in this company.', textAlign: TextAlign.center),
          ),
      ],
    );
  }
}

class MobileCrmLeadsScreen extends StatefulWidget {
  const MobileCrmLeadsScreen({super.key});
  @override
  State<MobileCrmLeadsScreen> createState() => _MobileCrmLeadsScreenState();
}

class _MobileCrmLeadsScreenState extends State<MobileCrmLeadsScreen> {
  int _reloadTick = 0;

  Future<void> _addLead() async {
    final nameCtrl = TextEditingController();
    final compCtrl = TextEditingController();
    final valCtrl = TextEditingController(text: '50000');
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('New Lead'),
        content: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            TextField(key: const Key('lead-name'), controller: nameCtrl, decoration: const InputDecoration(labelText: 'Opportunity name')),
            TextField(key: const Key('lead-company'), controller: compCtrl, decoration: const InputDecoration(labelText: 'Company')),
            TextField(key: const Key('lead-value'), controller: valCtrl, keyboardType: TextInputType.number, decoration: const InputDecoration(labelText: 'Expected value (₹)')),
          ],
        ),
        actions: [
          TextButton(onPressed: () => Navigator.pop(ctx, false), child: const Text('Cancel')),
          FilledButton(
            key: const Key('save-lead'),
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Save'),
          ),
        ],
      ),
    );
    if (saved != true || !mounted || nameCtrl.text.trim().isEmpty) return;
    try {
      await context.api.createLead(
        context.companyId,
        name: nameCtrl.text,
        companyName: compCtrl.text,
        expectedValue: double.tryParse(valCtrl.text) ?? 0,
      );
      if (mounted) {
        showMessage(context, 'Lead created.');
        setState(() => _reloadTick++);
      }
    } catch (e) {
      if (mounted) showMessage(context, errorText(e));
    }
  }

  @override
  Widget build(BuildContext context) {
    final canCreate = SessionScope.of(context).company!.has('sales.create');
    return Scaffold(
      appBar: AppBar(title: const Text('CRM Leads & Pipeline')),
      floatingActionButton: canCreate
          ? FloatingActionButton(key: const Key('add-lead'), onPressed: _addLead, child: const Icon(Icons.add))
          : null,
      body: Loader<({CrmPipeline pipe, List<CrmLead> leads})>(
        key: ValueKey(_reloadTick),
        load: () async {
          final results = await Future.wait([
            context.api.crmPipeline(context.companyId),
            context.api.crmLeads(context.companyId),
          ]);
          return (pipe: results[0] as CrmPipeline, leads: results[1] as List<CrmLead>);
        },
        builder: (context, data, reload) => ListView(
          padding: const EdgeInsets.all(12),
          children: [
            Card(
              child: Padding(
                padding: const EdgeInsets.all(14),
                child: Row(
                  mainAxisAlignment: MainAxisAlignment.spaceAround,
                  children: [
                    _metric(context, 'Open', '${data.pipe.openLeads}'),
                    _metric(context, 'Pipeline', moneyCompact(data.pipe.totalOpenValue)),
                    _metric(context, 'Weighted', moneyCompact(data.pipe.weightedOpenValue)),
                    _metric(context, 'Won', '${data.pipe.wonLeads}'),
                  ],
                ),
              ),
            ),
            const SizedBox(height: 8),
            if (data.leads.isEmpty)
              const Padding(padding: EdgeInsets.all(32), child: Text('No leads yet.', textAlign: TextAlign.center)),
            for (final l in data.leads)
              Card(
                child: ListTile(
                  title: Text(l.name),
                  subtitle: Text('${l.code}${l.companyName != null ? ' · ${l.companyName}' : ''} · ${l.stage} (${l.probabilityPercent}%)'),
                  trailing: Text(money(l.expectedValue), style: Theme.of(context).textTheme.titleSmall),
                ),
              ),
          ],
        ),
      ),
    );
  }

  Widget _metric(BuildContext context, String label, String value) => Column(
        children: [
          Text(label, style: Theme.of(context).textTheme.labelSmall),
          const SizedBox(height: 2),
          Text(value, style: Theme.of(context).textTheme.titleMedium),
        ],
      );
}

class MobileTicketsScreen extends StatelessWidget {
  const MobileTicketsScreen({super.key});

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Service & AMC Tickets')),
      body: Loader<List<ServiceTicketItem>>(
        load: () => context.api.serviceTickets(context.companyId),
        builder: (context, list, reload) {
          if (list.isEmpty) return const EmptyState(icon: Icons.build_outlined, title: 'No service tickets');
          return ListView.builder(
            padding: const EdgeInsets.all(12),
            itemCount: list.length,
            itemBuilder: (_, i) {
              final t = list[i];
              return Card(
                child: ListTile(
                  title: Text(t.subject),
                  subtitle: Text('${t.number} · ${t.customerName}${t.contractRef != null ? ' · ${t.contractRef}' : ''}'),
                  trailing: Chip(label: Text('${t.priority} · ${t.status}')),
                ),
              );
            },
          );
        },
      ),
    );
  }
}

class MobilePosScreen extends StatefulWidget {
  const MobilePosScreen({super.key});
  @override
  State<MobilePosScreen> createState() => _MobilePosScreenState();
}

class _MobilePosScreenState extends State<MobilePosScreen> {
  final _searchCtrl = TextEditingController();
  final Map<String, ({PosItem item, int qty})> _cart = {};
  String? _branchId, _warehouseId, _depositAccountId;
  List<PosItem> _items = [];
  bool _loading = true;
  bool _checkingOut = false;
  String? _error;
  PosCheckoutOutcome? _lastReceipt;

  @override
  void initState() {
    super.initState();
    _init();
  }

  Future<void> _init() async {
    setState(() { _loading = true; _error = null; });
    try {
      final cid = context.companyId;
      final api = context.api;
      final res = await Future.wait([
        api.branches(cid),
        api.warehouses(cid),
        api.accounts(cid),
      ]);
      final branches = res[0];
      final whs = res[1];
      final accts = res[2];
      _branchId = branches.isNotEmpty ? branches.first['id'] as String : null;
      _warehouseId = whs.isNotEmpty ? whs.first['id'] as String : null;
      final cashOrBank = accts.where((a) => a['isGroup'] == false && (a['subtype'] == 'Cash' || a['subtype'] == 'Bank')).toList();
      _depositAccountId = cashOrBank.isNotEmpty ? cashOrBank.first['id'] as String : null;
      if (_warehouseId != null) {
        _items = await api.posItems(cid, _warehouseId!);
      }
      if (mounted) setState(() => _loading = false);
    } catch (e) {
      if (mounted) setState(() { _error = errorText(e); _loading = false; });
    }
  }

  Future<void> _search() async {
    if (_warehouseId == null) return;
    setState(() { _loading = true; _error = null; });
    try {
      _items = await context.api.posItems(context.companyId, _warehouseId!, search: _searchCtrl.text);
      if (mounted) setState(() => _loading = false);
    } catch (e) {
      if (mounted) setState(() { _error = errorText(e); _loading = false; });
    }
  }

  Future<void> _checkout() async {
    if (_cart.isEmpty || _branchId == null || _warehouseId == null || _depositAccountId == null) return;
    setState(() { _checkingOut = true; _error = null; });
    try {
      final now = DateTime.now();
      final dateStr = '${now.year.toString().padLeft(4, '0')}-${now.month.toString().padLeft(2, '0')}-${now.day.toString().padLeft(2, '0')}';
      final outcome = await context.api.posCheckout(context.companyId, {
        'branchId': _branchId,
        'warehouseId': _warehouseId,
        'customerId': null,
        'saleDate': dateStr,
        'depositAccountId': _depositAccountId,
        'paymentMode': 'Cash',
        'paymentReference': 'MOBILE-POS',
        'lines': [
          for (final entry in _cart.values)
            {'itemId': entry.item.id, 'quantity': entry.qty, 'rate': entry.item.rate, 'discountPercent': 0, 'priceIncludesTax': false},
        ],
      });
      if (mounted) {
        setState(() { _lastReceipt = outcome; _cart.clear(); _checkingOut = false; });
        showMessage(context, 'Bill ${outcome.invoiceNumber} posted (${money(outcome.totalAmount)}).');
      }
    } catch (e) {
      if (mounted) setState(() { _error = errorText(e); _checkingOut = false; });
    }
  }

  @override
  Widget build(BuildContext context) {
    final cartCount = _cart.values.fold(0, (a, e) => a + e.qty);
    final cartSub = _cart.values.fold<double>(0, (a, e) => a + (e.item.rate * e.qty));
    return Scaffold(
      appBar: AppBar(title: const Text('Retail POS')),
      bottomNavigationBar: cartCount > 0
          ? SafeArea(
              child: Padding(
                padding: const EdgeInsets.all(12),
                child: SizedBox(
                  width: double.infinity,
                  child: FilledButton(
                    key: const Key('pos-checkout'),
                    onPressed: _checkingOut ? null : _checkout,
                    child: Text(_checkingOut ? 'Posting…' : 'Checkout $cartCount item(s) · Est. ${money(cartSub)} + GST'),
                  ),
                ),
              ),
            )
          : null,
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.all(12),
            child: Row(
              children: [
                Expanded(
                  child: TextField(
                    key: const Key('pos-search'),
                    controller: _searchCtrl,
                    decoration: const InputDecoration(hintText: 'Search SKU, barcode, or item…', border: OutlineInputBorder(), isDense: true),
                    onSubmitted: (_) => _search(),
                  ),
                ),
                const SizedBox(width: 8),
                FilledButton.tonal(onPressed: _search, child: const Text('Find')),
              ],
            ),
          ),
          if (_error != null) Padding(padding: const EdgeInsets.symmetric(horizontal: 12), child: Text(_error!, style: const TextStyle(color: Colors.red))),
          if (_lastReceipt != null)
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 12, vertical: 4),
              child: Card(
                child: ListTile(
                  leading: const Icon(Icons.check_circle, color: Colors.green),
                  title: Text('Posted ${_lastReceipt!.invoiceNumber}'),
                  subtitle: Text('Receipt ${_lastReceipt!.receiptNumber} · Total ${money(_lastReceipt!.totalAmount)}'),
                ),
              ),
            ),
          Expanded(
            child: _loading
                ? const Center(child: CircularProgressIndicator())
                : ListView.builder(
                    itemCount: _items.length,
                    itemBuilder: (_, i) {
                      final it = _items[i];
                      final qty = _cart[it.id]?.qty ?? 0;
                      return ListTile(
                        title: Text(it.name),
                        subtitle: Text('${it.code} · Stock: ${it.onHand} ${it.uom} · GST ${it.gstRate}%'),
                        trailing: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            Text(money(it.rate)),
                            const SizedBox(width: 8),
                            FilledButton.tonal(
                              key: Key('add-${it.code}'),
                              onPressed: () => setState(() => _cart[it.id] = (item: it, qty: qty + 1)),
                              child: Text(qty > 0 ? '+1 ($qty)' : 'Add'),
                            ),
                          ],
                        ),
                      );
                    },
                  ),
          ),
        ],
      ),
    );
  }
}
