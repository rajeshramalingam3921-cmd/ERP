using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Overview;

public record RequisitionRow(Guid Id, string? Number, DateOnly Date, string Description, decimal Amount, RequisitionStatus Status);
public record RfqRow(Guid Id, string? Number, DateOnly Date, string Description, int SuppliersInvited, int QuotesReceived, RfqStatus Status);
/// <summary>State: Overdue (expected date passed), PartiallyReceived or Open.</summary>
public record OpenPoRow(Guid Id, string? Number, string Supplier, decimal Value, DateOnly? ExpectedDate, string State);
public record ReceiptRow(Guid Id, string? Number, string? PurchaseOrderNumber, string Supplier, DateOnly Date, decimal Value, ReceiptStatus Status);
public record ContractRow(Guid Id, string? Number, string Supplier, DateOnly ValidTo, int DaysLeft);
public record SupplierPerformanceRow(Guid SupplierId, string Name, decimal? OnTimePercent, decimal? ReturnPercent, decimal? Score, string Grade);
public record SpendCategory(string Name, decimal Amount);
public record ProcurementOverview(OverviewPeriod Period, IReadOnlyList<Kpi> Kpis, IReadOnlyList<RequisitionRow> Requisitions, IReadOnlyList<RfqRow> Rfqs,
    int OpenPurchaseOrders, int OverduePurchaseOrders, IReadOnlyList<OpenPoRow> OpenOrders, IReadOnlyList<ReceiptRow> Receipts,
    IReadOnlyList<ContractRow> Contracts, IReadOnlyList<SupplierPerformanceRow> Suppliers, DateOnly SupplierFrom, IReadOnlyList<SpendCategory> SpendByCategory);

/// <summary>
/// The procurement overview: values of requisitions, RFQs, orders, receipts and posted supplier bills by month, the open documents behind
/// them, contracts close to expiry, the supplier scorecard and the month's spend by item category. All before tax, from saved documents.
/// </summary>
public class ProcurementOverviewService(RajexDbContext db, PurchaseReportService purchaseReports)
{
    public async Task<ProcurementOverview> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var p = OverviewSupport.Period(month, today);
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        var start = p.MonthStarts[0];

        var reqs = await (from l in db.PurchaseRequisitionLines
                          join r in db.PurchaseRequisitions on l.RequisitionId equals r.Id
                          where r.CompanyId == c && r.RequisitionDate >= start && r.RequisitionDate <= p.To && (br == null || br.Contains(r.BranchId))
                                && (r.Status == RequisitionStatus.PendingApproval || r.Status == RequisitionStatus.Approved || r.Status == RequisitionStatus.Closed)
                          select new { r.RequisitionDate, Amount = l.Quantity * l.EstimatedRate }).ToListAsync(ct);
        var rfqs = await db.Rfqs.AsNoTracking().Where(r => r.CompanyId == c && r.RfqDate >= start && r.RfqDate <= p.To && (br == null || br.Contains(r.BranchId))
            && (r.Status == RfqStatus.Issued || r.Status == RfqStatus.Awarded)).Select(r => r.RfqDate).ToListAsync(ct);
        var pos = await db.PurchaseOrders.AsNoTracking().Where(o => o.CompanyId == c && o.OrderDate >= start && o.OrderDate <= p.To && (br == null || br.Contains(o.BranchId))
            && (o.Status == PurchaseOrderStatus.Approved || o.Status == PurchaseOrderStatus.Closed)).Select(o => new { o.OrderDate, o.TaxableAmount }).ToListAsync(ct);
        var grns = await db.GoodsReceipts.AsNoTracking().Where(g => g.CompanyId == c && g.ReceiptDate >= start && g.ReceiptDate <= p.To && (br == null || br.Contains(g.BranchId))
            && g.Status == ReceiptStatus.Posted).Select(g => new { g.ReceiptDate, g.TotalAmount }).ToListAsync(ct);
        var bills = await db.SupplierInvoices.AsNoTracking().Where(i => i.CompanyId == c && i.PostingDate >= start && i.PostingDate <= p.To && (br == null || br.Contains(i.BranchId))
            && i.Status == SupplierInvoiceStatus.Posted).Select(i => new { i.PostingDate, i.TaxableAmount }).ToListAsync(ct);

        var kpis = new List<Kpi>
        {
            OverviewSupport.FromTrend("pr-value", "Requisition value", "inr", OverviewSupport.Monthly(p, reqs.Select(r => (r.RequisitionDate, r.Amount))),
                "Submitted, approved or closed requisitions at estimated rates"),
            OverviewSupport.FromTrend("rfqs", "RFQs issued", "count", OverviewSupport.Monthly(p, rfqs.Select(d => (d, 1m)))),
            OverviewSupport.FromTrend("po-value", "PO value", "inr", OverviewSupport.Monthly(p, pos.Select(o => (o.OrderDate, o.TaxableAmount))), "Approved orders, before tax"),
            OverviewSupport.FromTrend("grn-value", "GRN value", "inr", OverviewSupport.Monthly(p, grns.Select(g => (g.ReceiptDate, g.TotalAmount))), "Posted goods receipts"),
            OverviewSupport.FromTrend("spend", "Total spend", "inr", OverviewSupport.Monthly(p, bills.Select(b => (b.PostingDate, b.TaxableAmount))), "Posted supplier bills, before tax"),
        };

        // Latest requisitions and RFQs.
        var recentReqs = await db.PurchaseRequisitions.AsNoTracking().Where(r => r.CompanyId == c && (br == null || br.Contains(r.BranchId)))
            .OrderByDescending(r => r.RequisitionDate).ThenByDescending(r => r.CreatedAt).Take(5)
            .Select(r => new RequisitionRow(r.Id, r.Number, r.RequisitionDate, r.Lines.OrderBy(l => l.LineNo).Select(l => l.Description).FirstOrDefault() ?? "",
                r.Lines.Sum(l => l.Quantity * l.EstimatedRate), r.Status)).ToListAsync(ct);
        var recentRfqs = await db.Rfqs.AsNoTracking().Where(r => r.CompanyId == c && (br == null || br.Contains(r.BranchId)))
            .OrderByDescending(r => r.RfqDate).ThenByDescending(r => r.CreatedAt).Take(5)
            .Select(r => new
            {
                r.Id, r.Number, r.RfqDate, r.RequisitionId, r.Status,
                Suppliers = r.Suppliers.Select(s => s.SupplierId).ToList(),
                Description = db.PurchaseRequisitionLines.Where(l => l.RequisitionId == r.RequisitionId).OrderBy(l => l.LineNo).Select(l => l.Description).FirstOrDefault(),
            }).ToListAsync(ct);
        var reqIds = recentRfqs.Select(r => r.RequisitionId).Distinct().ToList();
        var quotes = await db.SupplierQuotations.AsNoTracking().Where(q => q.CompanyId == c && reqIds.Contains(q.RequisitionId) && q.Status != SupplierQuotationStatus.Cancelled)
            .Select(q => new { q.RequisitionId, q.SupplierId }).ToListAsync(ct);
        var rfqRows = recentRfqs.Select(r => new RfqRow(r.Id, r.Number, r.RfqDate, r.Description ?? "", r.Suppliers.Count,
            quotes.Count(q => q.RequisitionId == r.RequisitionId && r.Suppliers.Contains(q.SupplierId)), r.Status)).ToList();

        // Approved orders with quantity still to receive.
        var open = await db.PurchaseOrders.AsNoTracking().Where(o => o.CompanyId == c && o.Status == PurchaseOrderStatus.Approved && (br == null || br.Contains(o.BranchId))
                && o.Lines.Any(l => l.ReceivedQuantity < l.Quantity))
            .Select(o => new { o.Id, o.Number, o.SupplierId, o.TaxableAmount, o.ExpectedDate, Partly = o.Lines.Any(l => l.ReceivedQuantity > 0) }).ToListAsync(ct);
        var supplierIds = open.Select(o => o.SupplierId).ToHashSet();
        var openRows = open.OrderBy(o => o.ExpectedDate ?? DateOnly.MaxValue).Take(5).ToList();

        var receipts = await db.GoodsReceipts.AsNoTracking().Where(g => g.CompanyId == c && (br == null || br.Contains(g.BranchId)) && g.Status != ReceiptStatus.Cancelled)
            .OrderByDescending(g => g.ReceiptDate).ThenByDescending(g => g.CreatedAt).Take(5)
            .Select(g => new { g.Id, g.Number, g.SupplierId, g.ReceiptDate, g.TotalAmount, g.Status,
                Po = db.PurchaseOrders.Where(o => o.Id == g.PurchaseOrderId).Select(o => o.Number).FirstOrDefault() }).ToListAsync(ct);
        supplierIds.UnionWith(receipts.Select(r => r.SupplierId));

        var contracts = await db.PurchaseContracts.AsNoTracking().Where(x => x.CompanyId == c && x.Status == PurchaseContractStatus.Active && (br == null || br.Contains(x.BranchId)))
            .OrderBy(x => x.ValidTo).Take(5).Select(x => new { x.Id, x.Number, x.SupplierId, x.ValidTo }).ToListAsync(ct);
        supplierIds.UnionWith(contracts.Select(x => x.SupplierId));
        var names = await db.Suppliers.AsNoTracking().Where(s => supplierIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Name, ct);

        // Supplier scorecard over the twelve months to the month end.
        var supplierFrom = p.From.AddMonths(-11);
        var card = await purchaseReports.SupplierScorecardAsync(actor, supplierFrom, p.To, ct);
        var suppliers = card.Rows.Where(r => r.Score is not null).Take(5)
            .Select(r => new SupplierPerformanceRow(r.SupplierId, r.Name, r.OnTimePercent, r.ReturnPercent, r.Score, r.Grade)).ToList();

        // The month's posted bills by item category: lines from a PO line take its item's category.
        var lines = await (from l in db.SupplierInvoiceLines
                           join i in db.SupplierInvoices on l.SupplierInvoiceId equals i.Id
                           where i.CompanyId == c && i.Status == SupplierInvoiceStatus.Posted && i.PostingDate >= p.From && i.PostingDate <= p.To
                                 && (br == null || br.Contains(i.BranchId))
                           select new
                           {
                               l.TaxableAmount,
                               ItemId = db.PurchaseOrderLines.Where(pl => pl.Id == l.PurchaseOrderLineId).Select(pl => pl.ItemId).FirstOrDefault(),
                           }).ToListAsync(ct);
        var itemIds = lines.Where(l => l.ItemId != null).Select(l => l.ItemId!.Value).Distinct().ToList();
        var itemCategory = await db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id)).ToDictionaryAsync(i => i.Id, i => i.CategoryId, ct);
        var categoryIds = itemCategory.Values.Where(v => v != null).Select(v => v!.Value).Distinct().ToList();
        var categoryNames = await db.ItemCategories.AsNoTracking().Where(x => categoryIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
        var spend = lines.GroupBy(l => l.ItemId is not { } id ? "Services and other (no item)"
                : itemCategory.GetValueOrDefault(id) is { } cat ? categoryNames.GetValueOrDefault(cat, "Uncategorised") : "Uncategorised")
            .Select(g => new SpendCategory(g.Key, g.Sum(x => x.TaxableAmount))).OrderByDescending(x => x.Amount).ToList();

        return new ProcurementOverview(p, kpis, recentReqs, rfqRows, open.Count, open.Count(o => o.ExpectedDate < today),
            openRows.Select(o => new OpenPoRow(o.Id, o.Number, names.GetValueOrDefault(o.SupplierId, ""), o.TaxableAmount, o.ExpectedDate,
                o.ExpectedDate < today ? "Overdue" : o.Partly ? "PartiallyReceived" : "Open")).ToList(),
            receipts.Select(r => new ReceiptRow(r.Id, r.Number, r.Po, names.GetValueOrDefault(r.SupplierId, ""), r.ReceiptDate, r.TotalAmount, r.Status)).ToList(),
            contracts.Select(x => new ContractRow(x.Id, x.Number, names.GetValueOrDefault(x.SupplierId, ""), x.ValidTo, x.ValidTo.DayNumber - today.DayNumber)).ToList(),
            suppliers, supplierFrom, spend);
    }
}
