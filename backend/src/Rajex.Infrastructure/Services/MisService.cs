using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Maintenance;
using Rajex.Infrastructure.Services.Manufacturing;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Quality;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services;

public record AccountBalance(Guid AccountId, string Code, string Name, decimal Balance);
public record FinanceSection(IReadOnlyList<AccountBalance> CashAndBank, decimal CashAndBankTotal, decimal Receivables, decimal Payables,
    decimal Income, decimal Expenses, decimal NetProfit, decimal PreviousIncome, decimal PreviousExpenses, decimal PreviousNetProfit,
    IReadOnlyList<MonthlyTrend> Trend, IReadOnlyList<StatementLine> TopExpenses, int DraftJournals, IReadOnlyList<RecentJournal> RecentJournals);
public record PartyTotal(Guid Id, string Name, decimal Amount);
public record AgingSummary(DateOnly AsOf, decimal NotDue, decimal Overdue, decimal Over90, decimal OpenDocuments);
public record SalesSection(int Invoices, int Notes, decimal NetSales, decimal TaxAmount, decimal TotalAmount, decimal PreviousNetSales,
    IReadOnlyList<PartyTotal> TopCustomers, AgingSummary? Receivables);
public record PurchaseSection(int Bills, decimal NetPurchases, decimal TaxAmount, decimal TotalAmount, decimal PreviousNetPurchases,
    IReadOnlyList<PartyTotal> TopSuppliers, AgingSummary? Payables);
public record MonthlyTrade(string Month, decimal? Sales, decimal? Purchases);
public record LowStockItem(Guid ItemId, string Code, string Name, decimal OnHand, decimal ReorderLevel, decimal ReorderQuantity);
public record InventorySection(DateOnly AsOf, decimal StockValue, int ItemsInStock, int BelowReorder, IReadOnlyList<LowStockItem> LowStock);
public record TaxSection(DateOnly AsOf, decimal OutputGst, decimal InputGst, decimal NetGst, decimal TdsPayable, decimal TdsReceivable);
public record ApprovalCount(string Kind, string Label, int Count);
public record BudgetSection(Guid FinancialYearId, string FinancialYear, DateOnly From, DateOnly To, [property: ServerText] string Basis, decimal IncomeBudget, decimal IncomeActual,
    decimal ExpenseBudget, decimal ExpenseActual, decimal NetBudget, decimal NetActual);
public record BranchPerformance(Guid BranchId, string Code, string Name, decimal Income, decimal Expenses, decimal NetProfit, decimal? NetSales);
public record ManufacturingOverviewSection(int DraftOrders, int ReleasedOrders, int InProgressOrders, int OnHoldOrders, int CompletedInPeriod,
    decimal GoodQuantity, decimal ScrapQuantity, decimal? YieldPercent, decimal DowntimeMinutes, decimal? AverageOeePercent, decimal OpenWipCost);
public record QualityOverviewSection(int OpenLots, int LotsDecided, decimal? AcceptancePercent, int OpenNcrs, int OverdueCapaActions,
    int GaugesDue, decimal QualityHeldStock, decimal BlockedStock);
public record MaintenanceOverviewSection(int OpenWorkOrders, int OverdueWorkOrders, int PlansDue, int BreakdownsInPeriod,
    decimal DowntimeHoursInPeriod, decimal? PreventiveSharePercent);
public record ExecutiveDashboard(DateOnly From, DateOnly To, Guid? BranchId, DateOnly PreviousFrom, DateOnly PreviousTo,
    FinanceSection? Finance, SalesSection? Sales, PurchaseSection? Purchases, IReadOnlyList<MonthlyTrade>? Trade, InventorySection? Inventory,
    TaxSection? Tax, BudgetSection? Budget, IReadOnlyList<ApprovalCount> Approvals, IReadOnlyList<BranchPerformance>? Branches, [property: ServerText] IReadOnlyList<string> Notes,
    ManufacturingOverviewSection? Manufacturing, QualityOverviewSection? Quality, MaintenanceOverviewSection? Maintenance, DateTimeOffset GeneratedAtUtc);

/// <summary>
/// Executive dashboard. Each section is computed only when the user holds the permission that guards its source report (and, for
/// optional operational modules, when the module is switched on), from the same data and rules as that report, so every figure can be
/// traced to it: ledger figures from posted journal lines, sales from the sales register (posted invoices and notes by document date),
/// purchases from posted supplier bills by posting date, stock value from stock movements, aging from the aging reports, and operational
/// figures from production orders, shop-floor confirmations, quality records and maintenance work orders.
/// </summary>
public class MisService(RajexDbContext db, ReportService reports, SalesReportService salesReports, PurchaseReportService purchaseReports,
    BudgetService budgets, ShopFloorService shopFloor, QualityService quality, MaintenanceService maintenance)
{
    private const int MaxDays = 732;

    public async Task<ExecutiveDashboard> ExecutiveAsync(Actor actor, DateOnly? fromDate, DateOnly? toDate, Guid? branchId, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var (from, to) = await ResolvePeriodAsync(actor.CompanyId, fromDate, toDate, ct);
        if (to < from) throw new BusinessRuleException("report.dates", "'To' date must be on or after 'from' date.");
        if (to.DayNumber - from.DayNumber > MaxDays) throw new BusinessRuleException("report.dates", "Choose a period of at most two years.");
        var days = to.DayNumber - from.DayNumber + 1;
        if (from.DayNumber <= days) throw new BusinessRuleException("report.dates", "Choose a valid reporting period.");
        if (branchId is { } b)
        {
            actor.RequireBranch(b);
            if (!await db.Branches.AnyAsync(x => x.Id == b && x.CompanyId == actor.CompanyId, ct)) throw new NotFoundException("Branch not found.");
        }
        var prevTo = from.AddDays(-1);
        var prevFrom = prevTo.AddDays(1 - days);
        var notes = new List<string>();
        var branches = BranchFilter(actor, branchId);
        var disabled = ModuleSwitches.Parse(await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.DisabledModules).FirstAsync(ct));

        var finance = actor.Has(Permissions.ReportsView) ? await FinanceAsync(actor, from, to, prevFrom, prevTo, branchId, ct) : null;

        SalesSection? sales = null;
        Dictionary<(int, int), decimal>? salesByMonth = null;
        if (actor.Has(Permissions.SalesView))
        {
            var cur = await SalesDocsAsync(actor.CompanyId, branches, from, to, ct);
            var prev = await SalesDocsAsync(actor.CompanyId, branches, prevFrom, prevTo, ct);
            salesByMonth = cur.GroupBy(d => (d.Date.Year, d.Date.Month)).ToDictionary(g => g.Key, g => g.Sum(d => d.Taxable));
            var custIds = cur.GroupBy(d => d.PartyId).OrderByDescending(g => g.Sum(d => d.Taxable)).Take(5).Select(g => g.Key).ToList();
            var names = await db.Customers.AsNoTracking().Where(c => custIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
            AgingSummary? aging = null;
            if (branchId is null)
            {
                var a = await salesReports.CustomerAgingAsync(actor, to, ct);
                aging = new AgingSummary(to, a.TotalNotDue, a.TotalDays1To30 + a.TotalDays31To60 + a.TotalDays61To90 + a.TotalOver90, a.TotalOver90, a.TotalOpenInvoices);
            }
            sales = new SalesSection(cur.Count(d => d.Kind == "Invoice"), cur.Count(d => d.Kind != "Invoice"), cur.Sum(d => d.Taxable), cur.Sum(d => d.Tax),
                cur.Sum(d => d.Total), prev.Sum(d => d.Taxable),
                custIds.Select(id => new PartyTotal(id, names.GetValueOrDefault(id, ""), cur.Where(d => d.PartyId == id).Sum(d => d.Taxable))).ToList(), aging);
        }

        PurchaseSection? purchases = null;
        Dictionary<(int, int), decimal>? purchasesByMonth = null;
        if (actor.Has(Permissions.PurchaseView))
        {
            var cur = await BillsAsync(actor.CompanyId, branches, from, to, ct);
            var prev = await BillsAsync(actor.CompanyId, branches, prevFrom, prevTo, ct);
            purchasesByMonth = cur.GroupBy(d => (d.Date.Year, d.Date.Month)).ToDictionary(g => g.Key, g => g.Sum(d => d.Taxable));
            var supIds = cur.GroupBy(d => d.PartyId).OrderByDescending(g => g.Sum(d => d.Taxable)).Take(5).Select(g => g.Key).ToList();
            var names = await db.Suppliers.AsNoTracking().Where(s => supIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);
            AgingSummary? aging = null;
            if (branchId is null)
            {
                var a = await purchaseReports.SupplierAgingAsync(actor, to, ct);
                aging = new AgingSummary(to, a.TotalNotDue, a.TotalDays1To30 + a.TotalDays31To60 + a.TotalDays61To90 + a.TotalOver90, a.TotalOver90, a.TotalOpenInvoices);
            }
            purchases = new PurchaseSection(cur.Count, cur.Sum(d => d.Taxable), cur.Sum(d => d.Tax), cur.Sum(d => d.Total), prev.Sum(d => d.Taxable),
                supIds.Select(id => new PartyTotal(id, names.GetValueOrDefault(id, ""), cur.Where(d => d.PartyId == id).Sum(d => d.Taxable))).ToList(), aging);
        }
        if (branchId is not null && (sales is not null || purchases is not null))
            notes.Add("Receivable and payable aging is company-wide, so it is not shown for a single branch.");

        List<MonthlyTrade>? trade = null;
        if (salesByMonth is not null || purchasesByMonth is not null)
        {
            trade = [];
            for (var m = new DateOnly(from.Year, from.Month, 1); m <= to && trade.Count < 24; m = m.AddMonths(1))
                trade.Add(new MonthlyTrade(m.ToString("MMM yy", System.Globalization.CultureInfo.InvariantCulture),
                    salesByMonth?.GetValueOrDefault((m.Year, m.Month)), purchasesByMonth?.GetValueOrDefault((m.Year, m.Month))));
        }

        var inventory = actor.Has(Permissions.InventoryView) ? await InventoryAsync(actor, to, branchId, ct) : null;
        var tax = actor.Has(Permissions.TaxView) ? await TaxAsync(actor, to, branchId, ct) : null;
        var approvals = await ApprovalsAsync(actor, branches, branchId, disabled, ct);

        // Budget versus actual, where an approved budget covers the period: whole months of the financial year that contains 'to'.
        BudgetSection? budget = null;
        if (actor.Has(Permissions.BudgetView) && actor.Has(Permissions.ReportsView))
        {
            var fy = await db.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == actor.CompanyId && f.StartDate <= to && f.EndDate >= to, ct);
            if (fy is not null)
            {
                var start = from > fy.StartDate ? new DateOnly(from.Year, from.Month, 1) : new DateOnly(fy.StartDate.Year, fy.StartDate.Month, 1);
                var r = await budgets.VersusActualAsync(actor, fy.Id, start, new DateOnly(to.Year, to.Month, 1), branchId, ct);
                if (r.Budgets.Count > 0)
                {
                    budget = new BudgetSection(fy.Id, fy.Code, r.From, r.To, r.Basis, r.IncomeBudget, r.IncomeActual, r.ExpenseBudget, r.ExpenseActual, r.NetBudget, r.NetActual);
                    if (r.From != from || r.To != to) notes.Add($"Budget figures compare whole months: {r.From:dd MMM yyyy} to {r.To:dd MMM yyyy}.");
                }
            }
        }

        List<BranchPerformance>? perf = null;
        if (actor.Has(Permissions.ReportsView) && branchId is null)
        {
            var list = await db.Branches.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).OrderBy(x => x.Code).ToListAsync(ct);
            if (actor.BranchScope is { } scope) list = list.Where(x => scope.Contains(x.Id)).ToList();
            if (list.Count > 1)
            {
                perf = [];
                foreach (var br in list)
                {
                    var p = await reports.ProfitAndLossAsync(actor, from, to, br.Id, ct);
                    decimal? netSales = actor.Has(Permissions.SalesView)
                        ? (await SalesDocsAsync(actor.CompanyId, [br.Id], from, to, ct)).Sum(d => d.Taxable) : null;
                    perf.Add(new BranchPerformance(br.Id, br.Code, br.Name, p.TotalIncome, p.TotalExpenses, p.NetProfit, netSales));
                }
            }
        }

        var opsFrom = to.DayNumber - from.DayNumber > 366 ? to.AddDays(-366) : from;
        var scopedActor = branchId is { } sb ? actor with { BranchScope = [sb] } : actor;
        var manufacturing = !disabled.Contains("PP") && actor.Has(Permissions.InventoryView)
            ? await ManufacturingAsync(actor, branches, from, opsFrom, to, branchId, ct) : null;
        var qualitySection = !disabled.Contains("QM") && actor.Has(Permissions.QualityView)
            ? await QualityAsync(scopedActor, from, to, ct) : null;
        var maintenanceSection = !disabled.Contains("PM") && actor.Has(Permissions.MaintenanceView)
            ? await MaintenanceAsync(scopedActor, opsFrom, to, ct) : null;
        if (opsFrom != from && (manufacturing is not null || maintenanceSection is not null))
            notes.Add($"Shop-floor and maintenance period metrics cover {opsFrom:dd MMM yyyy} to {to:dd MMM yyyy} (at most one year).");

        return new ExecutiveDashboard(from, to, branchId, prevFrom, prevTo, finance, sales, purchases, trade, inventory, tax, budget, approvals, perf, notes,
            manufacturing, qualitySection, maintenanceSection, DateTimeOffset.UtcNow);
    }

    /// <summary>Null means every branch of the company.</summary>
    private static IReadOnlyCollection<Guid>? BranchFilter(Actor actor, Guid? branchId) =>
        branchId is { } b ? [b] : actor.BranchScope;

    private async Task<FinanceSection> FinanceAsync(Actor actor, DateOnly from, DateOnly to, DateOnly prevFrom, DateOnly prevTo, Guid? branchId, CancellationToken ct)
    {
        var dash = await reports.DashboardAsync(actor, from, to, branchId, ct);
        var prev = await reports.ProfitAndLossAsync(actor, prevFrom, prevTo, branchId, ct);
        var cashAccounts = await db.Accounts.AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && !a.IsGroup && (a.Subtype == AccountSubtype.Cash || a.Subtype == AccountSubtype.Bank))
            .OrderBy(a => a.Code).ToListAsync(ct);
        var ids = cashAccounts.Select(a => a.Id).ToList();
        var balances = await LedgerBalancesAsync(actor, branchId, to, ids, ct);
        var rows = cashAccounts.Select(a => new AccountBalance(a.Id, a.Code, a.Name, balances.GetValueOrDefault(a.Id)))
            .Where(r => r.Balance != 0 || cashAccounts.Count <= 6).ToList();
        return new FinanceSection(rows, balances.Values.Sum(), dash.Receivables, dash.Payables, dash.Income, dash.Expenses, dash.NetProfit,
            prev.TotalIncome, prev.TotalExpenses, prev.NetProfit, dash.Trend, dash.TopExpenses, dash.Drafts, dash.Recent);
    }

    /// <summary>Debit-positive balances up to a date, from posted ledger lines, for the given accounts.</summary>
    private async Task<Dictionary<Guid, decimal>> LedgerBalancesAsync(Actor actor, Guid? branchId, DateOnly asOf, List<Guid> accountIds, CancellationToken ct)
    {
        var journals = db.Journals.Where(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status) && j.JournalDate <= asOf);
        if (branchId is { } b) journals = journals.Where(j => j.BranchId == b);
        else if (actor.BranchScope is { } scope) journals = journals.Where(j => scope.Contains(j.BranchId));
        return await (from l in db.JournalLines join j in journals on l.JournalId equals j.Id
                      where accountIds.Contains(l.AccountId)
                      group l by l.AccountId into g
                      select new { g.Key, Net = g.Sum(x => x.Debit - x.Credit) }).ToDictionaryAsync(x => x.Key, x => x.Net, ct);
    }

    private sealed record Doc(string Kind, DateOnly Date, Guid PartyId, decimal Taxable, decimal Tax, decimal Total);

    /// <summary>Posted invoices plus debit notes less credit notes, by document date — the same rows as the sales register.</summary>
    private async Task<List<Doc>> SalesDocsAsync(Guid companyId, IReadOnlyCollection<Guid>? branches, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var inv = db.SalesInvoices.AsNoTracking().Where(i => i.CompanyId == companyId && i.Status == SalesInvoiceStatus.Posted && i.InvoiceDate >= from && i.InvoiceDate <= to);
        var notes = db.CustomerNotes.AsNoTracking().Where(n => n.CompanyId == companyId && n.Status == NoteStatus.Posted && n.NoteDate >= from && n.NoteDate <= to);
        if (branches is not null) { inv = inv.Where(i => branches.Contains(i.BranchId)); notes = notes.Where(n => branches.Contains(n.BranchId)); }
        var a = await inv.Select(i => new Doc("Invoice", i.InvoiceDate, i.CustomerId, i.TaxableAmount, i.Cgst + i.Sgst + i.Igst, i.TotalAmount)).ToListAsync(ct);
        var n = await notes.Select(x => new { x.Kind, x.NoteDate, x.CustomerId, x.TaxableAmount, Tax = x.Cgst + x.Sgst + x.Igst, x.TotalAmount }).ToListAsync(ct);
        a.AddRange(n.Select(x =>
        {
            var s = x.Kind == NoteKind.CreditNote ? -1 : 1;
            return new Doc(x.Kind.ToString(), x.NoteDate, x.CustomerId, s * x.TaxableAmount, s * x.Tax, s * x.TotalAmount);
        }));
        return a;
    }

    /// <summary>Posted supplier bills by posting date (the date of their journal).</summary>
    private async Task<List<Doc>> BillsAsync(Guid companyId, IReadOnlyCollection<Guid>? branches, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var q = db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == companyId && i.Status == SupplierInvoiceStatus.Posted && i.PostingDate >= from && i.PostingDate <= to);
        if (branches is not null) q = q.Where(i => branches.Contains(i.BranchId));
        return await q.Select(i => new Doc("Bill", i.PostingDate, i.SupplierId, i.TaxableAmount, i.Cgst + i.Sgst + i.Igst, i.TotalAmount)).ToListAsync(ct);
    }

    /// <summary>Stock value from movements up to the date in the user's warehouses (of the branch, if one is chosen); low stock as on the
    /// availability report — current on-hand less approved-order reservations at or below the item's reorder level, across those warehouses.</summary>
    internal async Task<InventorySection> InventoryAsync(Actor actor, DateOnly asOf, Guid? branchId, CancellationToken ct)
    {
        var wq = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == actor.CompanyId);
        if (branchId is { } b) wq = wq.Where(w => w.BranchId == b);
        else if (actor.BranchScope is { } scope) wq = wq.Where(w => scope.Contains(w.BranchId));
        var whIds = await wq.Select(w => w.Id).ToListAsync(ct);
        var branchIds = await wq.Select(w => w.BranchId).Distinct().ToListAsync(ct);
        var stock = await db.StockMovements.AsNoTracking()
            .Where(m => m.CompanyId == actor.CompanyId && m.MovementDate <= asOf && whIds.Contains(m.WarehouseId))
            .GroupBy(m => m.ItemId).Select(g => new { ItemId = g.Key, Q = g.Sum(m => m.Quantity), V = g.Sum(m => m.Value) }).ToListAsync(ct);

        var onHand = await db.StockBalances.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId && whIds.Contains(x.WarehouseId))
            .GroupBy(x => x.ItemId).Select(g => new { ItemId = g.Key, Q = g.Sum(x => x.Quantity - x.QualityQuantity - x.BlockedQuantity) }).ToDictionaryAsync(x => x.ItemId, x => x.Q, ct);
        var reserved = await (from l in db.SalesOrderLines
                              join o in db.SalesOrders on l.SalesOrderId equals o.Id
                              where o.CompanyId == actor.CompanyId && o.Status == SalesOrderStatus.Approved && l.ItemId != null && branchIds.Contains(o.BranchId)
                              group l by l.ItemId into g
                              select new { ItemId = g.Key!.Value, Q = g.Sum(x => x.Quantity - x.DeliveredQuantity) }).ToDictionaryAsync(x => x.ItemId, x => x.Q, ct);
        var items = await db.Items.AsNoTracking()
            .Where(i => i.CompanyId == actor.CompanyId && i.Type == ItemType.Stock && i.IsActive && i.ReorderLevel > 0).OrderBy(i => i.Code).ToListAsync(ct);
        var low = items.Select(i => new { i, Avail = onHand.GetValueOrDefault(i.Id) - Math.Max(0, reserved.GetValueOrDefault(i.Id)) })
            .Where(x => x.Avail <= x.i.ReorderLevel)
            .Select(x => new LowStockItem(x.i.Id, x.i.Code, x.i.Name, x.Avail, x.i.ReorderLevel, x.i.ReorderQuantity)).ToList();
        return new InventorySection(asOf, stock.Sum(s => s.V), stock.Count(s => s.Q != 0), low.Count, low.OrderBy(l => l.OnHand - l.ReorderLevel).Take(10).ToList());
    }

    private static readonly AccountSubtype[] OutputGst = [AccountSubtype.OutputCgst, AccountSubtype.OutputSgst, AccountSubtype.OutputIgst, AccountSubtype.TaxOutput];
    private static readonly AccountSubtype[] InputGst = [AccountSubtype.InputCgst, AccountSubtype.InputSgst, AccountSubtype.InputIgst, AccountSubtype.TaxInput];

    /// <summary>Tax ledger balances at the date: output GST (credit), input GST (debit), net GST before set-off rules, TDS payable and receivable.</summary>
    private async Task<TaxSection> TaxAsync(Actor actor, DateOnly asOf, Guid? branchId, CancellationToken ct)
    {
        var heads = OutputGst.Concat(InputGst).Append(AccountSubtype.TdsPayable).Append(AccountSubtype.TdsReceivable).ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && !a.IsGroup && heads.Contains(a.Subtype))
            .Select(a => new { a.Id, a.Subtype }).ToListAsync(ct);
        var bal = await LedgerBalancesAsync(actor, branchId, asOf, accounts.Select(a => a.Id).ToList(), ct);
        decimal Sum(IEnumerable<AccountSubtype> st) => accounts.Where(a => st.Contains(a.Subtype)).Sum(a => bal.GetValueOrDefault(a.Id));
        var output = -Sum(OutputGst);
        var input = Sum(InputGst);
        return new TaxSection(asOf, output, input, output - input, -Sum([AccountSubtype.TdsPayable]), Sum([AccountSubtype.TdsReceivable]));
    }

    private async Task<ManufacturingOverviewSection> ManufacturingAsync(Actor actor, IReadOnlyCollection<Guid>? branches, DateOnly from, DateOnly opsFrom, DateOnly to,
        Guid? branchId, CancellationToken ct)
    {
        var orders = db.ProductionOrders.AsNoTracking().Where(o => o.CompanyId == actor.CompanyId);
        if (branches is not null) orders = orders.Where(o => branches.Contains(o.BranchId));
        var open = await orders
            .Where(o => o.Status == ProductionOrderStatus.Draft || o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress)
            .Select(o => new { o.Status, o.OnHold, o.ActualMaterialCost })
            .ToListAsync(ct);
        var completedInPeriod = await orders.CountAsync(o => o.Status == ProductionOrderStatus.Completed && o.CompletedDate >= from && o.CompletedDate <= to, ct);
        var sf = await shopFloor.PerformanceAsync(actor, opsFrom, to, branchId, ct);
        var good = sf.WorkCentres.Sum(w => w.GoodQuantity);
        var scrap = sf.WorkCentres.Sum(w => w.ScrapQuantity);
        decimal? yieldPct = good + scrap == 0 ? null : decimal.Round(good * 100m / (good + scrap), 1);
        var downtime = sf.WorkCentres.Sum(w => w.DowntimeMinutes);
        var oees = sf.WorkCentres.Where(w => w.OeePercent.HasValue).Select(w => w.OeePercent!.Value).ToList();
        decimal? avgOee = oees.Count == 0 ? null : decimal.Round(oees.Average(), 1);
        var openWip = open.Where(o => o.Status == ProductionOrderStatus.InProgress).Sum(o => o.ActualMaterialCost);
        return new ManufacturingOverviewSection(
            open.Count(o => o.Status == ProductionOrderStatus.Draft),
            open.Count(o => o.Status == ProductionOrderStatus.Released),
            open.Count(o => o.Status == ProductionOrderStatus.InProgress),
            open.Count(o => o.OnHold && (o.Status == ProductionOrderStatus.Released || o.Status == ProductionOrderStatus.InProgress)),
            completedInPeriod, good, scrap, yieldPct, downtime, avgOee, openWip);
    }

    private async Task<QualityOverviewSection> QualityAsync(Actor scopedActor, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var summary = await quality.SummaryAsync(scopedActor, from, to, ct);
        var wq = db.Warehouses.AsNoTracking().Where(w => w.CompanyId == scopedActor.CompanyId);
        if (scopedActor.BranchScope is { } scope) wq = wq.Where(w => scope.Contains(w.BranchId));
        var whIds = await wq.Select(w => w.Id).ToListAsync(ct);
        decimal qualityHeld = 0m, blocked = 0m;
        if (whIds.Count > 0)
        {
            var sb = db.StockBalances.AsNoTracking().Where(x => x.CompanyId == scopedActor.CompanyId && whIds.Contains(x.WarehouseId));
            qualityHeld = await sb.SumAsync(x => (decimal?)x.QualityQuantity, ct) ?? 0m;
            blocked = await sb.SumAsync(x => (decimal?)x.BlockedQuantity, ct) ?? 0m;
        }
        return new QualityOverviewSection(summary.OpenLots, summary.LotsDecided, summary.AcceptancePercent, summary.OpenNcrs, summary.OverdueActions,
            summary.GaugesDue, qualityHeld, blocked);
    }

    private async Task<MaintenanceOverviewSection> MaintenanceAsync(Actor scopedActor, DateOnly opsFrom, DateOnly to, CancellationToken ct)
    {
        var report = await maintenance.ReportAsync(scopedActor, opsFrom, to, ct);
        return new MaintenanceOverviewSection(
            report.OpenWorkOrders,
            report.OverdueWorkOrders,
            report.PlansDue,
            report.Equipment.Sum(e => e.Breakdowns),
            report.Equipment.Sum(e => e.DowntimeHours),
            report.PreventiveShare);
    }

    /// <summary>Documents waiting for a decision, for the kinds the user may approve, in the user's branches.
    /// Company-wide queues (supplier bank accounts, standard costs, year-end closings, payroll and depreciation runs) are counted only without a branch filter.</summary>
    private async Task<List<ApprovalCount>> ApprovalsAsync(Actor actor, IReadOnlyCollection<Guid>? br, Guid? branchId, IReadOnlySet<string> disabled, CancellationToken ct)
    {
        var c = actor.CompanyId;
        var list = new List<ApprovalCount>();
        async Task Add(string permission, string kind, string label, Func<Task<int>> count)
        {
            if (actor.Has(permission)) list.Add(new ApprovalCount(kind, label, await count()));
        }

        await Add(Permissions.JournalApprove, "journals", "Journals", () =>
            db.Journals.CountAsync(x => x.CompanyId == c && x.Status == JournalStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "purchase-requisitions", "Purchase requisitions", () =>
            db.PurchaseRequisitions.CountAsync(x => x.CompanyId == c && x.Status == RequisitionStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "purchase-orders", "Purchase orders", () =>
            db.PurchaseOrders.CountAsync(x => x.CompanyId == c && x.Status == PurchaseOrderStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "po-amendments", "Purchase order amendments", () =>
            (from a in db.PurchaseOrderAmendments join po in db.PurchaseOrders on a.PurchaseOrderId equals po.Id
             where a.CompanyId == c && a.Status == PurchaseOrderAmendmentStatus.PendingApproval && (br == null || br.Contains(po.BranchId)) select a).CountAsync(ct));
        await Add(Permissions.PurchaseApprove, "supplier-invoices", "Supplier bills (match exceptions)", () =>
            db.SupplierInvoices.CountAsync(x => x.CompanyId == c && x.Status == SupplierInvoiceStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "supplier-payments", "Supplier payments", () =>
            db.SupplierPayments.CountAsync(x => x.CompanyId == c && x.Status == PaymentStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "payment-proposals", "Payment proposals", () =>
            db.PaymentProposals.CountAsync(x => x.CompanyId == c && x.Status == PaymentProposalStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "tds-challans", "TDS challans", () =>
            db.TdsChallans.CountAsync(x => x.CompanyId == c && x.Status == TdsChallanStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "sales-orders", "Sales orders", () =>
            db.SalesOrders.CountAsync(x => x.CompanyId == c && x.Status == SalesOrderStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "sales-invoices", "Sales invoices (credit limit)", () =>
            db.SalesInvoices.CountAsync(x => x.CompanyId == c && x.Status == SalesInvoiceStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.SalesApprove, "customer-notes", "Credit and debit notes", () =>
            db.CustomerNotes.CountAsync(x => x.CompanyId == c && x.Status == NoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PurchaseApprove, "supplier-debit-notes", "Supplier debit notes", () =>
            db.SupplierDebitNotes.CountAsync(x => x.CompanyId == c && x.Status == DebitNoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "contra-vouchers", "Contra vouchers", () =>
            db.ContraVouchers.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Banking.ContraStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PaymentsApprove, "customer-refunds", "Customer refunds", () =>
            db.CustomerRefunds.CountAsync(x => x.CompanyId == c && x.Status == RefundStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.InventoryApprove, "stock-adjustments", "Stock adjustments", () =>
            db.StockAdjustments.CountAsync(x => x.CompanyId == c && x.Status == StockAdjustmentStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct));
        if (!disabled.Contains("PLM"))
        {
            await Add(Permissions.PlmApprove, "engineering-changes", "Engineering changes", () =>
                db.EngineeringChanges.CountAsync(x => x.CompanyId == c && x.Status == EngineeringChangeStatus.Submitted && (br == null || br.Contains(x.BranchId)), ct));
        }
        await Add(Permissions.HrApprove, "leave", "Leave applications", () =>
            (from l in db.LeaveApplications join e in db.Employees on l.EmployeeId equals e.Id
             where l.CompanyId == c && l.Status == LeaveStatus.Pending && (br == null || br.Contains(e.BranchId)) select l).CountAsync(ct));
        await Add(Permissions.PayrollApprove, "advances", "Employee advances", () =>
            db.EmployeeAdvances.CountAsync(x => x.CompanyId == c && x.Status == AdvanceStatus.Pending && (br == null || br.Contains(x.BranchId)), ct));
        await Add(Permissions.PayrollApprove, "reimbursements", "Reimbursement claims", () =>
            (from r in db.Reimbursements join e in db.Employees on r.EmployeeId equals e.Id
             where r.CompanyId == c && r.Status == ReimbursementStatus.Pending && (br == null || br.Contains(e.BranchId)) select r).CountAsync(ct));
        await Add(Permissions.AssetsApprove, "asset-transactions", "Asset transactions", () =>
            (from t in db.AssetTransactions join a in db.FixedAssets on t.AssetId equals a.Id
             where t.CompanyId == c && t.Status == AssetTransactionStatus.Pending && (br == null || br.Contains(a.BranchId)) select t).CountAsync(ct));
        await Add(Permissions.BudgetApprove, "budgets", "Budgets", () =>
            db.Budgets.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Planning.BudgetStatus.PendingApproval
                                       && (br == null || (x.BranchId != null && br.Contains(x.BranchId.Value))), ct));
        if (branchId is null)
        {
            await Add(Permissions.PaymentsApprove, "supplier-banks", "Supplier bank accounts", () =>
                db.SupplierBankAccounts.CountAsync(x => x.CompanyId == c && x.Status == SupplierBankStatus.Pending, ct));
            await Add(Permissions.InventoryApprove, "standard-costs", "Standard costs to release", () =>
                db.StandardCosts.CountAsync(x => x.CompanyId == c && x.Status == StandardCostStatus.Draft, ct));
        }
        if (branchId is null && actor.BranchScope is null)
        {
            await Add(Permissions.JournalApprove, "year-end", "Year-end closings", () =>
                db.YearEndClosings.CountAsync(x => x.CompanyId == c && x.Status == YearEndClosingStatus.PendingApproval, ct));
            await Add(Permissions.PayrollApprove, "payroll", "Payroll runs", () =>
                db.PayrollRuns.CountAsync(x => x.CompanyId == c && x.Status == PayrollRunStatus.PendingApproval, ct));
            await Add(Permissions.AssetsApprove, "depreciation", "Depreciation runs to post", () =>
                db.DepreciationRuns.CountAsync(x => x.CompanyId == c && x.Status == DepreciationRunStatus.Draft, ct));
        }
        return list;
    }

    /// <summary>Fills an omitted (or default 0001-01-01) from/to with the company's current financial year, falling back to the latest
    /// financial year and then to an April–March year containing today.</summary>
    private async Task<(DateOnly From, DateOnly To)> ResolvePeriodAsync(Guid companyId, DateOnly? from, DateOnly? to, CancellationToken ct)
    {
        var hasFrom = from is { } f && f != default;
        var hasTo = to is { } t && t != default;
        if (hasFrom && hasTo) return (from!.Value, to!.Value);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var fy = await db.FinancialYears.AsNoTracking()
                     .Where(y => y.CompanyId == companyId && y.StartDate <= today && today <= y.EndDate)
                     .OrderByDescending(y => y.StartDate)
                     .Select(y => new { y.StartDate, y.EndDate })
                     .FirstOrDefaultAsync(ct)
                 ?? await db.FinancialYears.AsNoTracking()
                     .Where(y => y.CompanyId == companyId)
                     .OrderByDescending(y => y.StartDate)
                     .Select(y => new { y.StartDate, y.EndDate })
                     .FirstOrDefaultAsync(ct);
        var defaultFrom = fy?.StartDate ?? new DateOnly(today.Month >= 4 ? today.Year : today.Year - 1, 4, 1);
        var defaultTo = fy?.EndDate ?? defaultFrom.AddYears(1).AddDays(-1);
        return (hasFrom ? from!.Value : defaultFrom, hasTo ? to!.Value : defaultTo);
    }
}
