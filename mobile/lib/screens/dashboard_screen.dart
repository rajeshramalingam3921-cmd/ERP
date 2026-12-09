import 'package:material_ui/material_ui.dart';

import '../api/models.dart';
import '../util/format.dart';
import '../widgets/common.dart';

class DashboardScreen extends StatefulWidget {
  const DashboardScreen({super.key});
  @override
  State<DashboardScreen> createState() => _DashboardScreenState();
}

enum _Period { month, year }

class _DashboardScreenState extends State<DashboardScreen> {
  _Period _period = _Period.year;
  int? _fyStart;

  Future<DashboardSummary> _load() async {
    final api = context.api;
    final id = context.companyId;
    _fyStart ??= await api.financialYearStartMonth(id);
    final now = DateTime.now();
    final r = _period == _Period.month ? monthToDate(now) : financialYearToDate(_fyStart!, now);
    return api.dashboard(id, r.from, r.to);
  }

  @override
  Widget build(BuildContext context) {
    return Column(children: [
      Padding(
        padding: const EdgeInsets.fromLTRB(16, 12, 16, 4),
        child: SegmentedButton<_Period>(
          segments: const [
            ButtonSegment(value: _Period.month, label: Text('This month')),
            ButtonSegment(value: _Period.year, label: Text('Financial year')),
          ],
          selected: {_period},
          onSelectionChanged: (v) => setState(() => _period = v.first),
        ),
      ),
      Expanded(
        child: Loader<DashboardSummary>(
          key: ValueKey(_period),
          load: _load,
          builder: (context, d, _) => _Body(d),
        ),
      ),
    ]);
  }
}

class _Body extends StatelessWidget {
  const _Body(this.d);
  final DashboardSummary d;

  @override
  Widget build(BuildContext context) {
    final f = d.finance, s = d.sales, p = d.purchases, inv = d.inventory;
    final tiles = <Widget>[
      if (f != null) ...[
        _Tile('Cash and bank', money(f['cashAndBankTotal'] as num)),
        _Tile('Receivables', money(f['receivables'] as num)),
        _Tile('Payables', money(f['payables'] as num)),
        _Tile('Net profit', money(f['netProfit'] as num), sub: 'Previous period ${money(f['previousNetProfit'] as num)}'),
        _Tile('Income', money(f['income'] as num)),
        _Tile('Expenses', money(f['expenses'] as num)),
      ],
      if (s != null) _Tile('Net sales', money(s['netSales'] as num), sub: '${s['invoices']} invoices · previous ${money(s['previousNetSales'] as num)}'),
      if (p != null) _Tile('Net purchases', money(p['netPurchases'] as num), sub: '${p['bills']} bills'),
      if (inv != null) _Tile('Stock value', money(inv['stockValue'] as num), sub: '${inv['belowReorder']} items at or below reorder level'),
    ];
    return ListView(padding: const EdgeInsets.all(12), children: [
      Text('${day(d.from)} – ${day(d.to)}', style: Theme.of(context).textTheme.labelLarge),
      const SizedBox(height: 8),
      if (d.approvals.isNotEmpty)
        Card(
          child: ListTile(
            leading: const Icon(Icons.fact_check),
            title: Text('${d.waiting} waiting for your approval'),
            subtitle: Text(d.approvals.where((a) => a.count > 0).map((a) => '${a.label}: ${a.count}').join(' · ')),
          ),
        ),
      if (tiles.isEmpty)
        const Padding(padding: EdgeInsets.all(24), child: Text('Your role does not include any dashboard figures.', textAlign: TextAlign.center)),
      LayoutBuilder(builder: (context, c) {
        final cols = c.maxWidth > 600 ? 3 : 2;
        final w = (c.maxWidth - (cols - 1) * 8) / cols;
        return Wrap(spacing: 8, runSpacing: 8, children: [for (final t in tiles) SizedBox(width: w, child: t)]);
      }),
      for (final n in d.notes) Padding(padding: const EdgeInsets.only(top: 12), child: Text(n, style: Theme.of(context).textTheme.bodySmall)),
    ]);
  }
}

class _Tile extends StatelessWidget {
  const _Tile(this.label, this.value, {this.sub});
  final String label, value;
  final String? sub;
  @override
  Widget build(BuildContext context) {
    final t = Theme.of(context).textTheme;
    return Card(
      margin: EdgeInsets.zero,
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(crossAxisAlignment: CrossAxisAlignment.start, children: [
          Text(label, style: t.labelMedium),
          const SizedBox(height: 4),
          FittedBox(fit: BoxFit.scaleDown, alignment: Alignment.centerLeft, child: Text(value, style: t.titleMedium)),
          if (sub != null) Padding(padding: const EdgeInsets.only(top: 4), child: Text(sub!, style: t.bodySmall)),
        ]),
      ),
    );
  }
}
