using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Domain.Maintenance;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Crm;
using Rajex.Infrastructure.Services.Logistics;
using Rajex.Infrastructure.Services.Maintenance;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Assistant;

public record AssistantQuestion([Required, MaxLength(500)] string Question);
public record AssistantFact(string Label, string Value);
public record AssistantRow(string Label, string? Detail, string? Value, string? Link);
public record AssistantAction(string Id, string Label, string Explanation);
public record AssistantAnswer(string Intent, string Title, string Summary, IReadOnlyList<AssistantFact> Facts, IReadOnlyList<AssistantRow> Rows, string? Link,
    IReadOnlyList<AssistantAction> Actions, bool Denied, string Source);
public record AssistantTopic(string Intent, string Example, bool Available);
public record DraftRequisitionInput(Guid BranchId);

public record AssistantStatus(bool AiConfigured, string AiProvider, bool SupportsPdfImageOcr, bool SupportsStructuredJson);

/// <summary>
/// Business assistant. Answers known business topics locally from permission-checked ERP services. When an approved external AI provider
/// (Gemini or OpenAI-compatible) is configured on the server, free-form questions are answered strictly from the user's own permitted ERP
/// snapshot, and supplier invoice PDFs/images can be extracted into reviewable drafts (human-in-the-loop: never auto-posted).
/// </summary>
public class AssistantService(RajexDbContext db, MisService mis, ApprovalInboxService approvals, ServiceContractService contracts,
    TransportService transport, MaintenanceService maintenance, RequisitionService requisitions, AuditWriter audit, IAiProvider ai)
{
    private record Topic(string Intent, string Example, string[] Keywords, string? Permission, string? Module);

    // Order matters: the first topic with a matching keyword wins, so the more specific ones come first.
    private static readonly Topic[] Topics =
    [
        new("approvals", "What is waiting for my approval?", ["approv", "pending", "waiting for me", "inbox"], null, null),
        new("payables", "How much do we owe suppliers that is overdue?", ["payable", "creditor", "supplier", "we owe", "bills due"], Permissions.PurchaseView, null),
        new("receivables", "Which customers are overdue?", ["receivable", "debtor", "overdue", "collect", "outstanding", "customer"], Permissions.SalesView, null),
        new("low_stock", "Which items are below reorder level?", ["reorder", "low stock", "stock", "shortage", "inventory", "out of"], Permissions.InventoryView, null),
        new("cash", "What is our cash and bank balance?", ["cash", "bank", "balance", "liquidity"], Permissions.ReportsView, null),
        new("profit", "What is the profit this month?", ["profit", "loss", "expense", "income", "margin"], Permissions.ReportsView, null),
        new("sales", "How are sales this month?", ["sales", "revenue", "turnover", "sold"], Permissions.SalesView, null),
        new("contracts", "Which AMC or warranty contracts expire soon?", ["contract", "amc", "warranty", "renew", "expir"], Permissions.SalesView, "CRM"),
        new("shipments", "Which shipments are in transit?", ["shipment", "transit", "transport", "lorry", "vehicle", "dispatch"], Permissions.SalesView, "TM"),
        new("maintenance", "Which maintenance work orders are open?", ["maintenance", "breakdown", "work order", "machine down", "repair"], Permissions.MaintenanceView, "PM"),
    ];

    private static readonly CultureInfo India = CultureInfo.GetCultureInfo("en-IN");
    private static string Money(decimal v) => "₹" + v.ToString("#,##0.00", India);
    private static string Date(DateOnly d) => ServerText.Say("{0:date}", d.ToString("dd MMM yyyy", CultureInfo.InvariantCulture));

    public AssistantStatus Status(Actor actor)
    {
        actor.Require(Permissions.CompanyView);
        return new(ai.IsConfigured, ai.Name, ai.IsConfigured, true);
    }

    public async Task<IReadOnlyList<AssistantTopic>> TopicsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var off = await DisabledAsync(actor, ct);
        return Topics.Select(t => new AssistantTopic(t.Intent, t.Example, (t.Permission is null || actor.Has(t.Permission)) && (t.Module is null || !off.Contains(t.Module))))
            .ToList();
    }

    public async Task<AssistantAnswer> AskAsync(Actor actor, string question, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var raw = (question ?? "").Trim();
        var q = raw.ToLowerInvariant();
        if (q.Length is 0 or > 500) throw new BusinessRuleException("assistant.question", "Ask a question of up to 500 characters.");
        var topic = Topics.FirstOrDefault(t => t.Keywords.Any(q.Contains));
        // Only the topic is logged, never the question text or the figures returned.
        audit.Add(actor.CompanyId, "assistant.asked", "Assistant", null, new { intent = topic?.Intent ?? (ai.IsConfigured ? "ai_freeform" : "unknown") });
        await db.SaveChangesAsync(ct);
        if (topic is null)
        {
            if (ai.IsConfigured)
            {
                var todayAi = DateOnly.FromDateTime(DateTime.UtcNow);
                var dash = await mis.ExecutiveAsync(actor, new DateOnly(todayAi.Year, todayAi.Month, 1), todayAi, null, ct);
                var snapshot = System.Text.Json.JsonSerializer.Serialize(new
                {
                    dash.From, dash.To, dash.Finance, dash.Sales, dash.Purchases, dash.Inventory,
                    dash.Manufacturing, dash.Quality, dash.Maintenance, dash.Approvals,
                });
                var answerText = await ai.AnswerQuestionAsync(raw, snapshot, ct);
                return new("ai_freeform", "Assistant answer", answerText, [], [], "dashboard", [], false, ai.Name);
            }
            return new("unknown", "I can't answer that yet", ServerText.Say("I answer a fixed set of business questions from your own data. Try one of these: {0}.",
                string.Join("; ", Topics.Select(t => t.Example))), [], [], null, [], false, "No data was read.");
        }
        if (topic.Permission is { } p && !actor.Has(p))
            return Denied(topic, "Your role does not include access to this information. Ask an administrator if you need it.");
        if (topic.Module is { } m && (await DisabledAsync(actor, ct)).Contains(m))
            return Denied(topic, "That module is switched off for this company.");

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        return topic.Intent switch
        {
            "approvals" => await ApprovalsAsync(actor, ct),
            "payables" or "receivables" or "low_stock" or "cash" or "profit" or "sales" => await FromDashboardAsync(actor, topic, monthStart, today, ct),
            "contracts" => await ContractsAsync(actor, today, ct),
            "shipments" => await ShipmentsAsync(actor, ct),
            "maintenance" => await MaintenanceAsync(actor, ct),
            _ => throw new InvalidOperationException(topic.Intent),
        };
    }

    /// <summary>Extracts supplier invoice fields from an Indian e-Invoice JSON, plain-text file, or (when an AI provider is configured) PDF/image.</summary>
    public async Task<ExtractedInvoiceDraft> ExtractInvoiceAsync(Actor actor, byte[] bytes, string contentType, string fileName, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        if (bytes.Length == 0 || bytes.Length > 10 * 1024 * 1024)
            throw new BusinessRuleException("assistant.file_size", "Upload a file between 1 byte and 10 MB.");
        var ext = Path.GetExtension(fileName ?? "").ToLowerInvariant();
        ExtractedInvoiceDraft draft;
        if (ext == ".json" || contentType.Contains("json", StringComparison.OrdinalIgnoreCase))
        {
            try { draft = InvoiceDocumentParser.ParseStructuredJson(System.Text.Encoding.UTF8.GetString(bytes)); }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException) { throw new BusinessRuleException("assistant.invalid_json", "The uploaded JSON file could not be read as an invoice."); }
        }
        else if (ext == ".txt" || contentType.StartsWith("text/", StringComparison.OrdinalIgnoreCase))
        {
            draft = InvoiceDocumentParser.ParsePlainText(System.Text.Encoding.UTF8.GetString(bytes));
        }
        else if (ext is ".pdf" or ".png" or ".jpg" or ".jpeg" or ".webp")
        {
            if (!ai.IsConfigured)
                throw new BusinessRuleException("ai.not_configured", "No AI provider is configured on this server for PDF or image extraction.");
            var mime = ext switch { ".pdf" => "application/pdf", ".png" => "image/png", ".webp" => "image/webp", _ => "image/jpeg" };
            draft = await ai.ExtractInvoiceAsync(bytes, mime, fileName ?? "invoice", ct);
        }
        else
        {
            throw new BusinessRuleException("assistant.file_type", "Upload a PDF, PNG, JPEG, WebP, JSON or text invoice file.");
        }

        // Match extracted supplier against the company's Suppliers master (by GSTIN first, then name)
        Guid? matchedId = null;
        string? matchedName = null;
        if (!string.IsNullOrWhiteSpace(draft.SupplierGstin))
        {
            var g = draft.SupplierGstin.Trim().ToUpperInvariant();
            var sup = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.Gstin == g, ct);
            if (sup is not null) { matchedId = sup.Id; matchedName = sup.Name; }
        }
        if (matchedId is null && !string.IsNullOrWhiteSpace(draft.SupplierName))
        {
            var n = draft.SupplierName.Trim().ToLowerInvariant();
            var sup = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.CompanyId == actor.CompanyId && s.Name.ToLower() == n, ct);
            if (sup is not null) { matchedId = sup.Id; matchedName = sup.Name; }
        }

        audit.Add(actor.CompanyId, "assistant.extracted_invoice", "Assistant", null, new { file = Path.GetFileName(fileName), method = draft.ExtractionMethod, matched = matchedId is not null });
        await db.SaveChangesAsync(ct);
        return draft with { MatchedSupplierId = matchedId, MatchedSupplierName = matchedName };
    }

    /// <summary>
    /// Drafts one purchase requisition for the items below their reorder level (the ten furthest below, as on the dashboard).
    /// It is left in Draft: a person checks quantities and rates, submits it, and the normal approval applies.
    /// </summary>
    public async Task<(RequisitionView View, bool Replayed)> DraftRequisitionAsync(Actor actor, DraftRequisitionInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PurchaseCreate);
        actor.Require(Permissions.InventoryView);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var dash = await mis.ExecutiveAsync(actor, new DateOnly(today.Year, today.Month, 1), today, null, ct);
        var low = dash.Inventory?.LowStock ?? [];
        if (low.Count == 0) throw new BusinessRuleException("assistant.nothing_low", "No item is below its reorder level.");
        var ids = low.Select(l => l.ItemId).ToList();
        var items = await db.Items.AsNoTracking().Where(i => ids.Contains(i.Id)).ToDictionaryAsync(i => i.Id, ct);
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId).ToDictionaryAsync(u => u.Id, u => u.Code, ct);
        var lines = low.Select(l =>
        {
            var item = items[l.ItemId];
            var qty = l.ReorderQuantity > 0 ? l.ReorderQuantity : Math.Max(l.ReorderLevel - l.OnHand, 0);
            qty = Math.Ceiling(Math.Max(qty, 0.001m) * 1000m) / 1000m;
            return new RequisitionLineInput($"{item.Code} {item.Name}".Truncate(500), qty, units.GetValueOrDefault(item.UnitId), item.PurchaseRate ?? 0m, null);
        }).ToList();
        var result = await requisitions.CreateAsync(actor, new RequisitionInput(input.BranchId, today, null,
            "Drafted by the assistant from items below reorder level. Check quantities and rates before submitting.", lines), key, ct);
        audit.Add(actor.CompanyId, "assistant.drafted_requisition", "PurchaseRequisition", result.View.Id, new { result.View.Number, lines = lines.Count });
        await db.SaveChangesAsync(ct);
        return result;
    }

    private static AssistantAnswer Denied(Topic t, string why) => new(t.Intent, "Not available to you", why, [], [], null, [], true, "No data was read.");

    private async Task<IReadOnlySet<string>> DisabledAsync(Actor actor, CancellationToken ct) =>
        ModuleSwitches.Parse(await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.DisabledModules).FirstAsync(ct));

    private async Task<AssistantAnswer> ApprovalsAsync(Actor actor, CancellationToken ct)
    {
        var inbox = await approvals.ListAsync(actor, null, ct);
        var rows = inbox.Items.Take(15).Select(i => new AssistantRow($"{ServerText.Word(i.KindLabel)} {i.Reference}", i.Title, i.Amount is { } a ? Money(a) : null, "notifications")).ToList();
        var extra = inbox.WebOnly.Sum(w => w.Count);
        var summary = inbox.Items.Count == 0 && extra == 0 ? "Nothing is waiting for your approval."
            : extra > 0 ? ServerText.Say("{0} item(s) are waiting for your approval, plus {1} that are approved on their own pages.", $"{inbox.Items.Count}{(inbox.Truncated ? "+" : "")}", extra)
            : ServerText.Say("{0} item(s) are waiting for your approval.", $"{inbox.Items.Count}{(inbox.Truncated ? "+" : "")}");
        return new("approvals", "Waiting for your approval", summary, [], rows, "notifications", [], false,
            "Approvals inbox: only documents you are allowed to approve, and never ones you created.");
    }

    private async Task<AssistantAnswer> FromDashboardAsync(Actor actor, Topic topic, DateOnly from, DateOnly to, CancellationToken ct)
    {
        var d = await mis.ExecutiveAsync(actor, from, to, null, ct);
        var period = ServerText.Say("{0:date} to {1:date}", $"{from:dd MMM}", $"{to:dd MMM yyyy}");
        switch (topic.Intent)
        {
            case "receivables" when d.Sales?.Receivables is { } r:
                return new(topic.Intent, "Customer receivables", ServerText.Say("{0} is overdue, of which {1} is more than 90 days old.", Money(r.Overdue), Money(r.Over90)),
                    [new("Not yet due", Money(r.NotDue)), new("Overdue", Money(r.Overdue)), new("Over 90 days", Money(r.Over90)), new("As of", Date(r.AsOf))],
                    [], "reports/customer-aging", [], false, "Receivables aging report (posted invoices less receipts and notes).");
            case "payables" when d.Purchases?.Payables is { } p:
                return new(topic.Intent, "Supplier payables", ServerText.Say("{0} owed to suppliers is overdue, {1} of it by more than 90 days.", Money(p.Overdue), Money(p.Over90)),
                    [new("Not yet due", Money(p.NotDue)), new("Overdue", Money(p.Overdue)), new("Over 90 days", Money(p.Over90)), new("As of", Date(p.AsOf))],
                    [], "reports/supplier-aging", [], false, "Payables aging report (posted supplier bills less payments and debit notes).");
            case "low_stock" when d.Inventory is { } inv:
                var actions = inv.BelowReorder > 0 && actor.Has(Permissions.PurchaseCreate)
                    ? new List<AssistantAction> { new("draft-requisition", "Draft a purchase requisition for these items",
                        "Creates a draft only. You check quantities and rates, submit it, and the normal purchase approval applies.") }
                    : [];
                return new(topic.Intent, "Items below reorder level",
                    inv.BelowReorder == 0 ? "No item is below its reorder level." : ServerText.Say("{0} item(s) are at or below their reorder level.", inv.BelowReorder),
                    [new("Stock value", Money(inv.StockValue)), new("Items in stock", inv.ItemsInStock.ToString(India))],
                    inv.LowStock.Select(l => new AssistantRow($"{l.Code} {l.Name}", ServerText.Say("available {0}, reorder at {1}", $"{l.OnHand:0.###}", $"{l.ReorderLevel:0.###}"),
                        l.ReorderQuantity > 0 ? ServerText.Say("order {0}", $"{l.ReorderQuantity:0.###}") : null, null)).ToList(),
                    "supply-chain", actions, false, "Stock on hand less open sales-order reservations, against each item's reorder level.");
            case "cash" when d.Finance is { } f:
                return new(topic.Intent, "Cash and bank", ServerText.Say("Cash and bank balances total {0}.", Money(f.CashAndBankTotal)),
                    [new("Receivables", Money(f.Receivables)), new("Payables", Money(f.Payables))],
                    f.CashAndBank.Select(a => new AssistantRow($"{a.Code} {a.Name}", null, Money(a.Balance), null)).ToList(),
                    "reports/cash-flow", [], false, "General ledger balances from posted journals.");
            case "profit" when d.Finance is { } f:
                return new(topic.Intent, "Profit this month", ServerText.Say("Net profit for {0} is {1} (previous period {2}).", period, Money(f.NetProfit), Money(f.PreviousNetProfit)),
                    [new("Income", Money(f.Income)), new("Expenses", Money(f.Expenses)), new("Previous income", Money(f.PreviousIncome)), new("Previous expenses", Money(f.PreviousExpenses))],
                    f.TopExpenses.Take(5).Select(e => new AssistantRow(e.Name, null, Money(e.Amount), null)).ToList(),
                    "reports/profit-and-loss", [], false, "Profit and loss from posted journals.");
            case "sales" when d.Sales is { } s:
                return new(topic.Intent, "Sales this month", ServerText.Say("Net sales for {0} are {1} from {2} invoice(s) (previous period {3}).", period, Money(s.NetSales), s.Invoices, Money(s.PreviousNetSales)),
                    [new("Tax", Money(s.TaxAmount)), new("Invoiced total", Money(s.TotalAmount))],
                    s.TopCustomers.Select(c => new AssistantRow(c.Name, null, Money(c.Amount), null)).ToList(),
                    "reports/sales-register", [], false, "Sales register: posted invoices and notes by document date.");
            default:
                return Denied(topic, "Your role does not include access to this information. Ask an administrator if you need it.");
        }
    }

    private async Task<AssistantAnswer> ContractsAsync(Actor actor, DateOnly today, CancellationToken ct)
    {
        var list = await contracts.ListAsync(actor, null, null, today.AddDays(60), ct);
        return new("contracts", "Contracts expiring in 60 days",
            list.Count == 0 ? "No active warranty or AMC contract expires in the next 60 days." : ServerText.Say("{0} contract(s) expire in the next 60 days.", list.Count),
            [], list.Take(15).Select(c => new AssistantRow($"{c.Number} {c.CustomerName}", ServerText.Say("ends {0:date} ({1} days)", $"{c.EndDate:dd MMM yyyy}", c.DaysToExpiry),
                Money(c.ContractValue), $"service-contracts/{c.Id}")).ToList(), "service-contracts", [], false, "Active service contracts by end date.");
    }

    private async Task<AssistantAnswer> ShipmentsAsync(Actor actor, CancellationToken ct)
    {
        var page = await transport.ListAsync(actor, ShipmentStatus.InTransit, null, new PageRequest(1, 50), ct);
        var late = page.Items.Count(s => s.Late);
        return new("shipments", "Shipments in transit",
            page.Total == 0 ? "No shipment is in transit." : late > 0 ? ServerText.Say("{0} shipment(s) are in transit; {1} are past their expected delivery date.", page.Total, late)
                : ServerText.Say("{0} shipment(s) are in transit.", page.Total),
            [], page.Items.Take(15).Select(s => new AssistantRow($"{s.Number} {s.CarrierName}", ServerText.Say(s.Late ? "expected {0:date} (late)" : "expected {0:date}", $"{s.ExpectedDeliveryDate:dd MMM yyyy}"),
                s.VehicleNumber ?? s.LrNumber, $"shipments/{s.Id}")).ToList(), "shipments", [], false, "Shipments dispatched and not yet delivered.");
    }

    private async Task<AssistantAnswer> MaintenanceAsync(Actor actor, CancellationToken ct)
    {
        var open = await maintenance.WorkOrdersAsync(actor, MaintenanceStatus.Open, null, new PageRequest(1, 50), ct);
        var moving = await maintenance.WorkOrdersAsync(actor, MaintenanceStatus.InProgress, null, new PageRequest(1, 50), ct);
        var all = open.Items.Concat(moving.Items).ToList();
        var breakdowns = all.Count(w => w.Type == MaintenanceType.Breakdown);
        return new("maintenance", "Open maintenance work orders",
            all.Count == 0 ? "No maintenance work order is open." : ServerText.Say("{0} work order(s) are open or in progress, {1} of them breakdowns.", open.Total + moving.Total, breakdowns),
            [], all.Take(15).Select(w => new AssistantRow($"{w.Number} {w.EquipmentCode}", ServerText.Say("{0:word}, {1:word}, planned {2:date}", w.Type, w.Priority, $"{w.PlannedDate:dd MMM yyyy}"), ServerText.Word(w.Status),
                $"maintenance-orders/{w.Id}")).ToList(), "maintenance-orders", [], false, "Maintenance work orders recorded in Vornlo (no machine data).");
    }
}
