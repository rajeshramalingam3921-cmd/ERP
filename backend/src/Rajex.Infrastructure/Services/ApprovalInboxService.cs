using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Assets;
using Rajex.Infrastructure.Services.Hr;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Manufacturing;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;
using Rajex.Infrastructure.Services.Tax;

namespace Rajex.Infrastructure.Services;

/// <summary>
/// A document waiting for the caller's decision. <see cref="AttachmentType"/> is set where the document takes attachments, <see cref="Step"/> while it
/// waits for a step of an approval chain, <see cref="PageId"/> where another document's page shows it (an amendment: its purchase order).
/// </summary>
public record ApprovalItem(string Kind, string KindLabel, Guid Id, string Reference, DateOnly Date, string Title, string? Subtitle, decimal? Amount,
    string Status, string? BranchCode, string? CreatedByName, DateTimeOffset CreatedAt, bool CreatedByMe, string? AttachmentType, ApprovalStep? Step = null,
    Guid? PageId = null);
public record ApprovalField(string Label, string Value);
public record ApprovalLine(string Description, string? Detail, decimal? Amount);
public record ApprovalDetail(ApprovalItem Item, IReadOnlyList<ApprovalField> Fields, IReadOnlyList<ApprovalLine> Lines);
/// <summary><see cref="WebOnly"/>: documents waiting that are decided in the web app (they need its full screens).</summary>
public record ApprovalInbox(IReadOnlyList<ApprovalItem> Items, IReadOnlyList<ApprovalCount> WebOnly, bool Truncated);
public record ApprovalDecision([System.ComponentModel.DataAnnotations.MaxLength(500)] string? Note);

/// <summary>
/// One inbox over every document type a user may approve, for the mobile app. It finds pending documents and then reads and
/// decides each one through its own service, so permissions, branch scope, maker-checker and posting rules are exactly those of
/// the web screens: this class adds no rules of its own. Documents under an approval chain are listed for those who decide their next
/// step, whether or not they hold the approval permission.
/// </summary>
public class ApprovalInboxService(RajexDbContext db, JournalService journals, RequisitionService requisitions, PurchaseOrderService purchaseOrders,
    SupplierInvoiceService supplierInvoices, SupplierPaymentService supplierPayments, TdsService tds, SalesOrderService salesOrders,
    SalesInvoiceService salesInvoices, CustomerNoteService customerNotes, StockAdjustmentService stockAdjustments, AttendanceService attendance,
    PayrollService payroll, AssetService assets, PurchaseOrderAmendmentService amendments, ManufacturingService manufacturing, PlannedCostService plannedCost,
    WorkflowService workflow)
{
    /// <summary>At most this many documents of one kind are listed (oldest first); <see cref="ApprovalInbox.Truncated"/> says when more wait.</summary>
    public const int PerKind = 50;

    /// <param name="Chain">The entity type, where approval chains decide on it (see <see cref="WorkflowService"/>).</param>
    /// <param name="Module">The optional module that owns the document: nothing of it can be read or decided while that is switched off.</param>
    private sealed record KindDef(string Kind, string Label, string Permission, bool CompanyWide = false, string? Chain = null, string? Module = null);

    private static readonly KindDef[] Kinds =
    [
        new("journals", "Journal", Permissions.JournalApprove, Chain: nameof(Journal)),
        new("purchase-requisitions", "Purchase requisition", Permissions.PurchaseApprove),
        new("purchase-orders", "Purchase order", Permissions.PurchaseApprove, Chain: nameof(PurchaseOrder)),
        new("po-amendments", "Purchase order amendment", Permissions.PurchaseApprove, Chain: nameof(PurchaseOrderAmendment)),
        new("supplier-invoices", "Supplier bill", Permissions.PurchaseApprove, Chain: nameof(SupplierInvoice)),
        new("supplier-payments", "Supplier payment", Permissions.PaymentsApprove),
        new("tds-challans", "TDS challan", Permissions.PaymentsApprove),
        new("sales-orders", "Sales order", Permissions.SalesApprove, Chain: nameof(SalesOrder)),
        new("sales-invoices", "Sales invoice", Permissions.SalesApprove),
        new("customer-notes", "Credit/debit note", Permissions.SalesApprove),
        new("stock-adjustments", "Stock adjustment", Permissions.InventoryApprove),
        new("production-orders", "Production order", Permissions.InventoryApprove, Chain: nameof(ProductionOrder), Module: "PP"),
        new("leave", "Leave application", Permissions.HrApprove),
        new("advances", "Employee advance", Permissions.PayrollApprove),
        new("reimbursements", "Reimbursement claim", Permissions.PayrollApprove),
        new("asset-transactions", "Asset transaction", Permissions.AssetsApprove),
        new("payroll", "Payroll run", Permissions.PayrollApprove, CompanyWide: true),
    ];

    public static IReadOnlyCollection<string> KindNames => Kinds.Select(k => k.Kind).ToList();

    private static KindDef Def(string kind) => Kinds.FirstOrDefault(k => k.Kind == kind) ?? throw new NotFoundException("Unknown approval type.");

    public async Task<ApprovalInbox> ListAsync(Actor actor, string? kind, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var items = new List<ApprovalItem>();
        var truncated = false;
        var off = await db.ModulesOffAsync(actor.CompanyId, ct);
        foreach (var k in Kinds.Where(k => (kind is null || k.Kind == kind) && (!k.CompanyWide || actor.BranchScope is null) && (k.Module is null || !off.Contains(k.Module))))
        {
            var waiting = k.Chain is { } type ? await workflow.WaitingAsync(actor, type, actor.BranchScope, ct)
                : actor.Has(k.Permission) ? (await PendingAsync(actor, k.Kind, ct)).Select(id => new WaitingDocument(id, null)).ToList() : [];
            truncated |= waiting.Count > PerKind;
            foreach (var w in waiting.Take(PerKind))
            {
                try { items.Add((await DetailAsync(actor, k.Kind, w.Id, ct)).Item with { Step = w.Step }); }
                catch (NotFoundException) { } // decided or hidden between the two reads
            }
        }
        var webOnly = new List<ApprovalCount>();
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        if (kind is null && actor.Has(Permissions.BudgetApprove))
        {
            var n = await db.Budgets.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Planning.BudgetStatus.PendingApproval
                                                     && (br == null || (x.BranchId != null && br.Contains(x.BranchId.Value))), ct);
            if (n > 0) webOnly.Add(new ApprovalCount("budgets", "Budgets", n));
        }
        if (kind is null && actor.Has(Permissions.AssetsApprove) && br is null)
        {
            var n = await db.DepreciationRuns.CountAsync(x => x.CompanyId == c && x.Status == DepreciationRunStatus.Draft, ct);
            if (n > 0) webOnly.Add(new ApprovalCount("depreciation", "Depreciation runs to post", n));
        }
        if (kind is null && actor.Has(Permissions.PurchaseApprove))
        {
            var n = await db.SupplierDebitNotes.CountAsync(x => x.CompanyId == c && x.Status == DebitNoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct);
            if (n > 0) webOnly.Add(new ApprovalCount("supplier-debit-notes", "Supplier debit notes", n));
        }
        if (kind is null && actor.Has(Permissions.PaymentsApprove))
        {
            var n = await db.ContraVouchers.CountAsync(x => x.CompanyId == c && x.Status == Rajex.Domain.Banking.ContraStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct);
            if (n > 0) webOnly.Add(new ApprovalCount("contra-vouchers", "Contra vouchers", n));
            var r = await db.CustomerRefunds.CountAsync(x => x.CompanyId == c && x.Status == RefundStatus.PendingApproval && (br == null || br.Contains(x.BranchId)), ct);
            if (r > 0) webOnly.Add(new ApprovalCount("customer-refunds", "Customer refunds", r));
        }
        if (kind is null && actor.Has(Permissions.JournalApprove) && br is null)
        {
            var n = await db.YearEndClosings.CountAsync(x => x.CompanyId == c && x.Status == YearEndClosingStatus.PendingApproval, ct);
            if (n > 0) webOnly.Add(new ApprovalCount("year-end", "Year-end closings", n));
        }
        return new ApprovalInbox(items.OrderBy(i => i.CreatedAt).ToList(), webOnly, truncated);
    }

    /// <summary>The kind of document, when the actor decides on such documents at all and its module is on.</summary>
    private async Task<KindDef> OpenAsync(Actor actor, string kind, CancellationToken ct)
    {
        var def = Def(kind);
        if (def.Chain is { } type) await workflow.RequireApproverAsync(actor, type, ct);
        else actor.Require(def.Permission);
        if (def.Module is { } module) await db.RequireModuleAsync(actor.CompanyId, module, ct);
        return def;
    }

    /// <summary>Ids of pending documents of a kind without approval chains, in the actor's branches, oldest first (one more than the page, to detect truncation).</summary>
    private async Task<List<Guid>> PendingAsync(Actor actor, string kind, CancellationToken ct)
    {
        var c = actor.CompanyId;
        var br = actor.BranchScope;
        IQueryable<Entity> source = kind switch
        {
            "purchase-requisitions" => db.PurchaseRequisitions.Where(x => x.CompanyId == c && x.Status == RequisitionStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "supplier-payments" => db.SupplierPayments.Where(x => x.CompanyId == c && x.Status == PaymentStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "tds-challans" => db.TdsChallans.Where(x => x.CompanyId == c && x.Status == TdsChallanStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "sales-invoices" => db.SalesInvoices.Where(x => x.CompanyId == c && x.Status == SalesInvoiceStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "customer-notes" => db.CustomerNotes.Where(x => x.CompanyId == c && x.Status == NoteStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "stock-adjustments" => db.StockAdjustments.Where(x => x.CompanyId == c && x.Status == StockAdjustmentStatus.PendingApproval && (br == null || br.Contains(x.BranchId))),
            "leave" => from l in db.LeaveApplications join e in db.Employees on l.EmployeeId equals e.Id
                       where l.CompanyId == c && l.Status == LeaveStatus.Pending && (br == null || br.Contains(e.BranchId)) select (Entity)l,
            "advances" => db.EmployeeAdvances.Where(x => x.CompanyId == c && x.Status == AdvanceStatus.Pending && (br == null || br.Contains(x.BranchId))),
            "reimbursements" => from r in db.Reimbursements join e in db.Employees on r.EmployeeId equals e.Id
                                where r.CompanyId == c && r.Status == ReimbursementStatus.Pending && (br == null || br.Contains(e.BranchId)) select (Entity)r,
            "asset-transactions" => from t in db.AssetTransactions join a in db.FixedAssets on t.AssetId equals a.Id
                                    where t.CompanyId == c && t.Status == AssetTransactionStatus.Pending && (br == null || br.Contains(a.BranchId)) select (Entity)t,
            "payroll" => db.PayrollRuns.Where(x => x.CompanyId == c && x.Status == PayrollRunStatus.PendingApproval),
            _ => throw new NotFoundException("Unknown approval type."),
        };
        return await source.OrderBy(x => x.CreatedAt).Select(x => x.Id).Take(PerKind + 1).ToListAsync(ct);
    }

    public async Task<ApprovalDetail> GetAsync(Actor actor, string kind, Guid id, CancellationToken ct = default)
    {
        var def = await OpenAsync(actor, kind, ct);
        return await WithStepAsync(actor, def, await DetailAsync(actor, kind, id, ct), ct);
    }

    /// <summary>Adds the step of the approval chain the document waits for.</summary>
    private async Task<ApprovalDetail> WithStepAsync(Actor actor, KindDef def, ApprovalDetail d, CancellationToken ct)
    {
        if (def.Chain is null || await workflow.StepAsync(actor, def.Chain, d.Item.Id, ct) is not { } s) return d;
        var field = new ApprovalField("Approval step", ServerText.Say("{0} of {1}: {2} ({3})", s.Number, s.Of, s.Label, s.RoleName));
        return d with { Item = d.Item with { Step = s }, Fields = [.. d.Fields, field] };
    }

    /// <summary>The kind of an entity that approval chains decide on, for the address of its decisions.</summary>
    public static string KindOf(string entityType) => Kinds.FirstOrDefault(k => k.Chain == entityType)?.Kind ?? throw new NotFoundException("Document not found.");

    /// <summary>Approves through the document's own service and returns the document as it now stands.</summary>
    public async Task<ApprovalDetail> ApproveAsync(Actor actor, string kind, Guid id, ApprovalDecision d, CancellationToken ct = default)
    {
        var def = await OpenAsync(actor, kind, ct);
        switch (kind)
        {
            case "journals": await journals.ApproveAsync(actor, id, d.Note, ct); break;
            case "purchase-requisitions": await requisitions.ApproveAsync(actor, id, ct); break;
            case "purchase-orders": await purchaseOrders.ApproveAsync(actor, id, d.Note, ct); break;
            case "po-amendments": await amendments.ApproveAsync(actor, await AmendedOrderAsync(actor, id, ct), id, d.Note, ct); break;
            case "supplier-invoices": await supplierInvoices.ApproveAsync(actor, id, d.Note, ct); break;
            case "supplier-payments": await supplierPayments.ApproveAsync(actor, id, ct); break;
            case "tds-challans": await tds.ApproveAsync(actor, id, ct); break;
            case "sales-orders": await salesOrders.ApproveAsync(actor, id, d.Note, ct); break;
            case "sales-invoices": await salesInvoices.ApproveAsync(actor, id, ct); break;
            case "customer-notes": await customerNotes.ApproveAsync(actor, id, ct); break;
            case "stock-adjustments": await stockAdjustments.ApproveAsync(actor, id, ct); break;
            case "production-orders": await manufacturing.ApproveAsync(actor, id, d.Note, ct); break;
            case "leave": await attendance.ApproveAsync(actor, id, new LeaveDecisionInput(d.Note), ct); break;
            case "advances": await payroll.ApproveAdvanceAsync(actor, id, new DecisionInput(d.Note), ct); break;
            case "reimbursements": await payroll.DecideReimbursementAsync(actor, id, true, new DecisionInput(d.Note), ct); break;
            case "asset-transactions": await assets.ApproveAsync(actor, id, new AssetDecisionInput(d.Note), ct); break;
            case "payroll": await payroll.ApproveAsync(actor, id, ct); break;
        }
        db.ChangeTracker.Clear();
        return await WithStepAsync(actor, def, await DetailAsync(actor, kind, id, ct), ct);
    }

    private async Task<Guid> AmendedOrderAsync(Actor actor, Guid amendment, CancellationToken ct) =>
        await db.PurchaseOrderAmendments.Where(a => a.Id == amendment && a.CompanyId == actor.CompanyId).Select(a => (Guid?)a.PurchaseOrderId).FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Amendment not found.");

    /// <summary>Rejects (returns to the preparer) with a reason, which every document type in the inbox requires.</summary>
    public async Task<ApprovalDetail> RejectAsync(Actor actor, string kind, Guid id, string? reason, CancellationToken ct = default)
    {
        await OpenAsync(actor, kind, ct);
        var r = reason?.Trim();
        if (string.IsNullOrEmpty(r)) throw new BusinessRuleException("approval.reason", "Give a reason for rejecting.");
        switch (kind)
        {
            case "journals": await journals.RejectAsync(actor, id, r, ct); break;
            case "purchase-requisitions": await requisitions.RejectAsync(actor, id, r, ct); break;
            case "purchase-orders": await purchaseOrders.RejectAsync(actor, id, r, ct); break;
            case "po-amendments": await amendments.RejectAsync(actor, await AmendedOrderAsync(actor, id, ct), id, r, ct); break;
            case "supplier-invoices": await supplierInvoices.RejectAsync(actor, id, r, ct); break;
            case "supplier-payments": await supplierPayments.RejectAsync(actor, id, r, ct); break;
            case "tds-challans": await tds.RejectAsync(actor, id, r, ct); break;
            case "sales-orders": await salesOrders.RejectAsync(actor, id, r, ct); break;
            case "sales-invoices": await salesInvoices.RejectAsync(actor, id, r, ct); break;
            case "customer-notes": await customerNotes.RejectAsync(actor, id, r, ct); break;
            case "stock-adjustments": await stockAdjustments.RejectAsync(actor, id, r, ct); break;
            case "production-orders": await manufacturing.RejectAsync(actor, id, r, ct); break;
            case "leave": await attendance.RejectAsync(actor, id, new LeaveDecisionInput(r), ct); break;
            case "advances": await payroll.RejectAdvanceAsync(actor, id, new DecisionInput(r), ct); break;
            case "reimbursements": await payroll.DecideReimbursementAsync(actor, id, false, new DecisionInput(r), ct); break;
            case "asset-transactions": await assets.RejectAsync(actor, id, new AssetDecisionInput(r), ct); break;
            case "payroll": await payroll.RejectAsync(actor, id, new CancelInput(r), ct); break;
        }
        db.ChangeTracker.Clear();
        return await DetailAsync(actor, kind, id, ct);
    }

    // ------------------------------------------------------------------ mapping

    private static readonly CultureInfo In = CultureInfo.GetCultureInfo("en-IN");
    private static string M(decimal v) => "₹" + v.ToString("#,##,##0.00", In);
    private static string D(DateOnly d) => Date(d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));
    private static string Month(DateOnly d) => Date(d.ToString("MMMM yyyy", CultureInfo.InvariantCulture));
    private static string Date(string date) => ServerText.Say("{0:date}", date);
    private static string? Hold(string? note) => note is null ? null : ServerText.ForReader(note);
    private static string Q(decimal v) => v.ToString("0.###", CultureInfo.InvariantCulture);

    private async Task<string?> UserNameAsync(Guid? id, CancellationToken ct) =>
        id is { } u ? await db.Users.Where(x => x.Id == u).Select(x => x.FullName).FirstOrDefaultAsync(ct) : null;

    private async Task<string?> BranchCodeAsync(Guid? id, CancellationToken ct) =>
        id is { } b ? await db.Branches.Where(x => x.Id == b).Select(x => x.Code).FirstOrDefaultAsync(ct) : null;

    private async Task<string> AccountAsync(Guid id, CancellationToken ct) =>
        await db.Accounts.Where(a => a.Id == id).Select(a => a.Code + " · " + a.Name).FirstOrDefaultAsync(ct) ?? "";

    private async Task<ApprovalItem> ItemAsync(Actor actor, string kind, Guid id, string? number, DateOnly date, string title, string? subtitle,
        decimal? amount, object status, Guid? branchId, Guid? createdBy, DateTimeOffset createdAt, string? attachmentType, CancellationToken ct)
    {
        var def = Def(kind);
        return new ApprovalItem(kind, def.Label, id, number ?? ServerText.Say("(not numbered yet)"), date, title, subtitle, amount, status.ToString()!,
            await BranchCodeAsync(branchId, ct), await UserNameAsync(createdBy, ct), createdAt, createdBy == actor.UserId, attachmentType);
    }

    private static void Add(List<ApprovalField> f, string label, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value)) f.Add(new ApprovalField(label, value));
    }

    private async Task<ApprovalDetail> DetailAsync(Actor actor, string kind, Guid id, CancellationToken ct)
    {
        var f = new List<ApprovalField>();
        var lines = new List<ApprovalLine>();
        ApprovalItem item;
        switch (kind)
        {
            case "journals":
            {
                var j = await journals.GetAsync(actor, id, ct);
                var accIds = j.Lines.Select(l => l.AccountId).Distinct().ToList();
                var acc = await db.Accounts.Where(a => accIds.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => a.Code + " · " + a.Name, ct);
                item = await ItemAsync(actor, kind, j.Id, j.Number, j.JournalDate, j.Narration, j.Reference, j.TotalDebit, j.Status, j.BranchId, j.CreatedBy, j.CreatedAt, "Journal", ct);
                Add(f, "Type", ServerText.Word(j.Type)); Add(f, "Reference", j.Reference); Add(f, "Total debit", M(j.TotalDebit)); Add(f, "Total credit", M(j.TotalCredit));
                Add(f, "Rejection reason", j.RejectionReason);
                lines.AddRange(j.Lines.OrderBy(l => l.LineNo).Select(l => new ApprovalLine(acc.GetValueOrDefault(l.AccountId, ""), l.Description,
                    l.Debit != 0 ? l.Debit : -l.Credit)));
                f.Add(new ApprovalField("Lines", ServerText.Say("Debits are positive, credits negative")));
                break;
            }
            case "purchase-requisitions":
            {
                var v = await requisitions.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.RequisitionDate, "Purchase requisition", v.Notes, v.EstimatedTotal, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "PurchaseRequisition", ct);
                Add(f, "Required by", v.RequiredBy is { } rb ? D(rb) : null); Add(f, "Estimated total", M(v.EstimatedTotal)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, $"{Q(l.Quantity)} {l.Uom} × {M(l.EstimatedRate)}", l.Quantity * l.EstimatedRate)));
                break;
            }
            case "purchase-orders":
            {
                var v = await purchaseOrders.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.OrderDate, v.SupplierName, v.Notes, v.TotalAmount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "PurchaseOrder", ct);
                Add(f, "Supplier", v.SupplierName); Add(f, "Expected", v.ExpectedDate is { } e ? D(e) : null); Add(f, "Taxable", M(v.TaxableAmount)); Add(f, "GST", M(v.TaxAmount));
                Add(f, "Total", M(v.TotalAmount)); Add(f, "Terms", v.Terms); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, $"{Q(l.Quantity)} {l.Uom} × {M(l.Rate)} + GST {Q(l.GstRate)}%", l.TaxableAmount + l.TaxAmount)));
                break;
            }
            case "po-amendments":
            {
                var orderId = await AmendedOrderAsync(actor, id, ct);
                var po = await purchaseOrders.GetAsync(actor, orderId, ct);
                var v = (await amendments.ListAsync(actor, orderId, ct)).First(a => a.Id == id);
                item = await ItemAsync(actor, kind, v.Id, po.Number, DateOnly.FromDateTime(v.CreatedAt.UtcDateTime), po.SupplierName, v.Reason, v.NewTotal, v.Status, po.BranchId, v.CreatedBy, v.CreatedAt, null, ct)
                    with { PageId = orderId };
                Add(f, "Supplier", po.SupplierName); Add(f, "Reason", v.Reason); Add(f, "Old total", M(v.OldTotal)); Add(f, "New total", M(v.NewTotal));
                if (v.NewExpectedDate != v.OldExpectedDate)
                {
                    Add(f, "Old expected date", v.OldExpectedDate is { } was ? D(was) : "—"); Add(f, "New expected date", v.NewExpectedDate is { } will ? D(will) : "—");
                }
                if (v.NewTerms != v.OldTerms) { Add(f, "Old terms", v.OldTerms ?? "—"); Add(f, "New terms", v.NewTerms ?? "—"); }
                Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, l.IsNew ? $"+ {Q(l.NewQuantity)} {l.Uom} × {M(l.NewRate)} + GST {Q(l.GstRate)}%"
                    : $"{Q(l.OldQuantity)} {l.Uom} × {M(l.OldRate)} → {Q(l.NewQuantity)} {l.Uom} × {M(l.NewRate)} + GST {Q(l.GstRate)}%", null)));
                break;
            }
            case "supplier-invoices":
            {
                var v = await supplierInvoices.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.InvoiceDate, v.SupplierName, ServerText.Say("Bill {0} · {1:word}", v.SupplierInvoiceNumber, v.MatchStatus), v.TotalAmount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "SupplierInvoice", ct);
                Add(f, "Supplier", v.SupplierName); Add(f, "Supplier's bill no.", v.SupplierInvoiceNumber); Add(f, "Due", D(v.DueDate)); Add(f, "Match", ServerText.Word(v.MatchStatus));
                Add(f, "Match notes", v.MatchNotes is { } notes ? ServerText.ForReader(notes) : null); Add(f, "Taxable", M(v.TaxableAmount)); Add(f, "GST", M(v.Cgst + v.Sgst + v.Igst)); Add(f, "Total", M(v.TotalAmount));
                if (v.TdsAmount != 0) Add(f, "TDS", $"{v.TdsSectionCode} {Q(v.TdsRate)}% = {M(v.TdsAmount)}");
                Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description,
                    $"{Q(l.Quantity)} × {M(l.Rate)}" + (l.PoRate is { } pr && pr != l.Rate ? $" ({ServerText.Say("PO rate {0}", M(pr))})" : "") + $" + GST {Q(l.GstRate)}%",
                    l.TaxableAmount + l.Cgst + l.Sgst + l.Igst)));
                break;
            }
            case "supplier-payments":
            {
                var v = await supplierPayments.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.PaymentDate, v.SupplierName, ServerText.Word(v.Mode) + (v.Reference is null ? "" : " · " + v.Reference), v.Amount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "SupplierPayment", ct);
                Add(f, "Supplier", v.SupplierName); Add(f, "Paid from", await AccountAsync(v.PaidFromAccountId, ct)); Add(f, "Mode", ServerText.Word(v.Mode)); Add(f, "Reference", v.Reference);
                Add(f, "Amount", M(v.Amount)); Add(f, "Allocated", M(v.AllocatedAmount)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Allocations.Select(a => new ApprovalLine(ServerText.Say("Bill {0}", a.SupplierInvoiceNumber), a.InvoiceNumber, a.Amount)));
                break;
            }
            case "tds-challans":
            {
                var v = await tds.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.ChallanDate, ServerText.Say("TDS for {0:date}", $"{v.PeriodMonth:MMM yyyy}"), v.BsrCode, v.Amount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "TdsChallan", ct);
                Add(f, "Period", Month(v.PeriodMonth)); Add(f, "Paid from", await AccountAsync(v.PaidFromAccountId, ct));
                Add(f, "BSR code", v.BsrCode); Add(f, "Challan serial", v.ChallanSerial); Add(f, "Amount", M(v.Amount)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(ServerText.Say("Section {0}", l.SectionCode), null, l.Amount)));
                break;
            }
            case "sales-orders":
            {
                var v = await salesOrders.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.OrderDate, v.CustomerName, Hold(v.CreditHoldNote), v.TotalAmount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "SalesOrder", ct);
                Add(f, "Customer", v.CustomerName); Add(f, "Customer PO", v.CustomerPoNumber); Add(f, "Credit check", Hold(v.CreditHoldNote)); Add(f, "Taxable", M(v.TaxableAmount));
                Add(f, "GST", M(v.Cgst + v.Sgst + v.Igst)); Add(f, "Total", M(v.TotalAmount)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, $"{Q(l.Quantity)} {l.Uom} × {M(l.Rate)} + GST {Q(l.GstRate)}%", l.Total)));
                break;
            }
            case "sales-invoices":
            {
                var v = await salesInvoices.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.InvoiceDate, v.CustomerName, Hold(v.CreditHoldNote), v.TotalAmount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "SalesInvoice", ct);
                Add(f, "Customer", v.CustomerName); Add(f, "Due", D(v.DueDate)); Add(f, "Credit check", Hold(v.CreditHoldNote)); Add(f, "Taxable", M(v.TaxableAmount));
                Add(f, "GST", M(v.Cgst + v.Sgst + v.Igst)); Add(f, "Total", M(v.TotalAmount)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, $"{Q(l.Quantity)} {l.Uom} × {M(l.Rate)} + GST {Q(l.GstRate)}%", l.Total)));
                break;
            }
            case "customer-notes":
            {
                var v = await customerNotes.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.NoteDate, v.CustomerName, ServerText.Say("{0:word} · {1:word}", v.Kind, v.Reason), v.TotalAmount, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "CustomerNote", ct);
                Add(f, "Customer", v.CustomerName); Add(f, "Note type", ServerText.Word(v.Kind)); Add(f, "Against invoice", v.InvoiceNumber); Add(f, "Reason", v.ReasonText ?? ServerText.Word(v.Reason));
                Add(f, "Taxable", M(v.TaxableAmount)); Add(f, "GST", M(v.Cgst + v.Sgst + v.Igst)); Add(f, "Total", M(v.TotalAmount)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine(l.Description, $"{Q(l.Quantity)} × {M(l.Rate)} + GST {Q(l.GstRate)}%", l.TaxableAmount + l.Cgst + l.Sgst + l.Igst)));
                break;
            }
            case "stock-adjustments":
            {
                var v = await stockAdjustments.GetAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.AdjustmentDate, ServerText.Say("{0:word} at {1}", v.Kind, v.WarehouseCode), v.Reason, v.TotalValue, v.Status, v.BranchId, v.CreatedBy, v.CreatedAt, "StockAdjustment", ct);
                Add(f, "Kind", ServerText.Word(v.Kind)); Add(f, "Warehouse", v.WarehouseCode); Add(f, "Reason", v.Reason); Add(f, "Value", M(v.TotalValue)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Lines.Select(l => new ApprovalLine($"{l.ItemCode} · {l.ItemName}",
                    $"{Q(l.Quantity)} {l.Unit}" + (l.BookQuantity is { } b ? $" ({ServerText.Say("book {0}", Q(b))})" : "") + (l.UnitCost is { } uc ? $" × {M(uc)}" : "") + (l.BatchNo is null ? "" : " · " + ServerText.Say("batch {0}", l.BatchNo)),
                    l.UnitCost is { } c2 ? Math.Round(l.Quantity * c2, 2) : null)));
                break;
            }
            case "production-orders":
            {
                var v = await manufacturing.GetOrderAsync(actor, id, ct);
                var cost = await plannedCost.ForAsync(actor.CompanyId, v.Id, ct);
                var unit = await (from i in db.Items join u in db.Units on i.UnitId equals u.Id where i.Id == v.FinishedItemId select u.Code).FirstAsync(ct);
                item = await ItemAsync(actor, kind, v.Id, v.Number, v.OrderDate, $"{v.FinishedCode} · {v.FinishedName}", $"{Q(v.PlannedQuantity)} {unit} · {v.BomCode}", v.PlannedCost ?? cost.Total, v.Status,
                    v.BranchId, v.CreatedBy, v.CreatedAt, null, ct);
                Add(f, "Item", $"{v.FinishedCode} · {v.FinishedName}"); Add(f, "Quantity", $"{Q(v.PlannedQuantity)} {unit}"); Add(f, "BOM", v.BomCode);
                Add(f, "Planned date", v.PlannedDate is { } due ? D(due) : null); Add(f, "Material from", v.SourceWarehouseCode); Add(f, "Goods to", v.TargetWarehouseCode);
                Add(f, "Planned cost", M(v.PlannedCost ?? cost.Total));
                if (v.PlannedCost is { } then && then != cost.Total) Add(f, "At today's cost", M(cost.Total));      // prices moved since it was submitted
                Add(f, "Overhead", M(cost.Overhead)); Add(f, "Notes", v.Notes); Add(f, "Rejection reason", v.RejectionReason);
                var unknown = cost.Lines.Where(l => l.UnitCost is null).Select(l => l.ItemCode).Distinct().ToList();
                if (unknown.Count > 0) Add(f, "Cost not known", string.Join(", ", unknown));
                lines.AddRange(cost.Lines.Select(l => new ApprovalLine($"{l.ItemCode} · {l.ItemName}", $"{Q(l.Quantity)} {l.Uom}" + (l.UnitCost is { } uc ? $" × {M(uc)}" : ""), l.Amount)));
                break;
            }
            case "leave":
            {
                var v = await attendance.GetApplicationAsync(actor, id, ct);
                var branch = await db.Employees.Where(e => e.Id == v.EmployeeId).Select(e => (Guid?)e.BranchId).FirstOrDefaultAsync(ct);
                item = await ItemAsync(actor, kind, v.Id, null, v.FromDate, v.EmployeeName, $"{v.LeaveTypeCode} · {ServerText.Say("{0} day(s)", Q(v.Days))}", null, v.Status, branch, v.CreatedBy, v.CreatedAt, null, ct);
                Add(f, "Employee", $"{v.EmployeeCode} · {v.EmployeeName}"); Add(f, "Leave type", $"{v.LeaveTypeCode} ({ServerText.Say(v.IsPaid ? "paid" : "unpaid")})");
                Add(f, "From", D(v.FromDate) + (v.HalfDayStart ? $" ({ServerText.Say("half day")})" : "")); Add(f, "To", D(v.ToDate) + (v.HalfDayEnd ? $" ({ServerText.Say("half day")})" : ""));
                Add(f, "Days", Q(v.Days)); Add(f, "Reason", v.Reason); Add(f, "Decision note", v.DecisionNote);
                item = item with { Reference = ServerText.Word("Leave") };
                break;
            }
            case "advances":
            {
                var v = await payroll.AdvanceAsync(actor, id, ct);
                var branch = await db.EmployeeAdvances.Where(a => a.Id == id).Select(a => (Guid?)a.BranchId).FirstOrDefaultAsync(ct);
                item = await ItemAsync(actor, kind, v.Id, null, v.AdvanceDate, v.EmployeeName, ServerText.Say("Recovery {0}/month from {1:date}", M(v.MonthlyRecovery), $"{v.RecoverFrom:MMM yyyy}"), v.Amount, v.Status, branch, v.CreatedBy, v.CreatedAt, null, ct);
                Add(f, "Employee", $"{v.EmployeeCode} · {v.EmployeeName}"); Add(f, "Amount", M(v.Amount)); Add(f, "Paid from", await AccountAsync(v.PaidFromAccountId, ct));
                Add(f, "Monthly recovery", M(v.MonthlyRecovery)); Add(f, "Recovery from", Month(v.RecoverFrom)); Add(f, "Notes", v.Notes); Add(f, "Decision note", v.DecisionNote);
                item = item with { Reference = ServerText.Word("Advance") };
                break;
            }
            case "reimbursements":
            {
                var v = (await payroll.ReimbursementsAsync(actor, null, null, ct)).FirstOrDefault(r => r.Id == id) ?? throw new NotFoundException("Claim not found.");
                var branch = await db.Employees.Where(e => e.Id == v.EmployeeId).Select(e => (Guid?)e.BranchId).FirstOrDefaultAsync(ct);
                item = await ItemAsync(actor, kind, v.Id, null, v.ClaimDate, v.EmployeeName, v.Description, v.Amount, v.Status, branch, v.CreatedBy, v.CreatedAt, null, ct);
                Add(f, "Employee", $"{v.EmployeeCode} · {v.EmployeeName}"); Add(f, "Claim", v.Description); Add(f, "Amount", M(v.Amount));
                Add(f, "Expense ledger", await AccountAsync(v.ExpenseAccountId, ct)); Add(f, "Decision note", v.DecisionNote);
                item = item with { Reference = ServerText.Word("Claim") };
                break;
            }
            case "asset-transactions":
            {
                var v = await assets.TransactionAsync(actor, id, ct);
                var branch = await db.FixedAssets.Where(a => a.Id == v.AssetId).Select(a => (Guid?)a.BranchId).FirstOrDefaultAsync(ct);
                item = await ItemAsync(actor, kind, v.Id, null, v.Date, $"{v.AssetCode} · {v.AssetName}", ServerText.Word(v.Type), v.Amount, v.Status, branch, v.CreatedBy, v.CreatedAt, null, ct);
                item = item with { Reference = ServerText.Word(v.Type) };
                Add(f, "Asset", $"{v.AssetCode} · {v.AssetName}"); Add(f, "Transaction", ServerText.Word(v.Type)); Add(f, "Amount", M(v.Amount));
                Add(f, "To location", v.ToLocation); Add(f, "Notes", v.Notes); Add(f, "Decision note", v.DecisionNote);
                break;
            }
            case "payroll":
            {
                var v = await payroll.RunAsync(actor, id, ct);
                item = await ItemAsync(actor, kind, v.Id, null, v.Month, ServerText.Say("Payroll {0:date}", $"{v.Month:MMMM yyyy}"), ServerText.Say("{0} employees", v.Payslips.Count), v.Net, v.Status, null, v.CreatedBy, v.CreatedAt, null, ct);
                item = item with { Reference = Date(v.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture)) };
                Add(f, "Gross", M(v.Gross)); Add(f, "Deductions", M(v.Deductions)); Add(f, "Advance recovery", M(v.AdvanceRecovery));
                Add(f, "Reimbursements", M(v.Reimbursements)); Add(f, "Net pay", M(v.Net)); Add(f, "Employer contributions", M(v.EmployerContributions)); Add(f, "Rejection reason", v.RejectionReason);
                lines.AddRange(v.Payslips.OrderBy(p => p.EmployeeCode).Select(p => new ApprovalLine($"{p.EmployeeCode} · {p.EmployeeName}", ServerText.Say("{0} days · gross {1}", Q(p.PayableDays), M(p.Gross)), p.Net)));
                break;
            }
            default: throw new NotFoundException("Unknown approval type.");
        }
        return new ApprovalDetail(item, f, lines);
    }
}
