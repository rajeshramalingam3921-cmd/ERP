using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Audit;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Notifications;
using Rajex.Domain.Planning;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Notifications;

/// <summary>Settings under <c>Notifications</c>.</summary>
public sealed class NotificationOptions
{
    /// <summary>Run the background worker (processing, condition checks, e-mail). Tests switch it off and call the steps directly.</summary>
    public bool WorkerEnabled { get; set; } = true;
    public int PollSeconds { get; set; } = 15;
    public int ConditionScanMinutes { get; set; } = 60;
    /// <summary>For how long after a start nobody is warned about backups: the backup service first makes up for what it missed while the server was off.</summary>
    public int BackupGraceMinutes { get; set; } = 120;
    /// <summary>How far back unprocessed audit entries are picked up. Longer than any transaction can run.</summary>
    public int LookbackMinutes { get; set; } = 15;
    /// <summary>Public address of the web app, used for links in e-mails (e.g. https://erp.example.com). No link without it.</summary>
    public string? AppBaseUrl { get; set; }
    /// <summary>The start of a link into the web app, or null. A setting that is there but empty (as Compose hands it on) is none.</summary>
    public string? LinkBase => string.IsNullOrWhiteSpace(AppBaseUrl) ? null : AppBaseUrl.Trim().TrimEnd('/');
}

/// <summary>What the processor needs to know about a document named in an audit entry, read as it is now.</summary>
internal sealed record DocInfo(string Label, Guid? BranchId, bool Pending, Guid? Submitter, string Link, decimal? Amount, string? Detail);

/// <param name="Permission">Who is asked. Where an approval chain decides, the people of its next step instead; null: only those.</param>
internal sealed record RequestRule(string? Permission, bool LimitApplies, NotificationKind Kind = NotificationKind.ApprovalRequest, string? Headline = null);

/// <summary>
/// Turns audit entries into notifications. Every change that matters is already written to the audit log in the same
/// transaction as the change, so the log is a reliable outbox: the processor reads entries of the last few minutes it has not
/// seen, works out who should hear about them from the document's current state, and records the entry as processed in
/// the same transaction as the notifications. A global advisory lock keeps two API instances from doing the same work.
/// </summary>
public class NotificationProcessor(RajexDbContext db, PermissionService permissions, IEmailSender email, Microsoft.Extensions.Options.IOptions<NotificationOptions> options,
    CompanyLanguages languages, CompanyTimeZones zones, Admin.BackupMonitor backups, WorkflowService workflow)
{
    private static readonly Dictionary<string, RequestRule> Requests = new()
    {
        ["journal.submitted"] = new(Permissions.JournalApprove, true),
        ["requisition.submitted"] = new(Permissions.PurchaseApprove, false),
        ["purchase_order.submitted"] = new(Permissions.PurchaseApprove, true),
        ["purchase_order.amendment_requested"] = new(Permissions.PurchaseApprove, true),
        ["supplier_invoice.submitted"] = new(Permissions.PurchaseApprove, true),
        ["supplier_invoice.match_exception"] = new(Permissions.PurchaseApprove, true, NotificationKind.Exception, "does not match its order or receipt and needs approval"),
        ["supplier_payment.submitted"] = new(Permissions.PaymentsApprove, true),
        ["tds_challan.submitted"] = new(Permissions.PaymentsApprove, true),
        ["sales_order.submitted"] = new(Permissions.SalesApprove, true),
        ["sales_invoice.credit_hold"] = new(Permissions.SalesApprove, true, NotificationKind.Exception, "is on credit hold and needs approval"),
        ["customer_note.submitted"] = new(Permissions.SalesApprove, true),
        ["stock_adjustment.submitted"] = new(Permissions.InventoryApprove, true),
        ["production_order.submitted"] = new(Permissions.InventoryApprove, true),
        ["budget.submitted"] = new(Permissions.BudgetApprove, false),
        ["year_end.requested"] = new(Permissions.JournalApprove, false),
        ["payroll.submitted"] = new(Permissions.PayrollApprove, false),
        ["leave.applied"] = new(Permissions.HrApprove, false),
        ["advance.created"] = new(Permissions.PayrollApprove, false),
        ["reimbursement.created"] = new(Permissions.PayrollApprove, false),
        ["asset_transaction.requested"] = new(Permissions.AssetsApprove, false),
        ["depreciation.prepared"] = new(Permissions.AssetsApprove, false, Headline: "is ready to be posted"),
        [WorkflowService.StepApproved] = new(null, true),
    };

    private static readonly Dictionary<string, string> Decisions = new()
    {
        ["journal.posted"] = "approved and posted", ["journal.rejected"] = "rejected",
        ["requisition.approved"] = "approved", ["requisition.rejected"] = "rejected",
        ["purchase_order.approved"] = "approved", ["purchase_order.rejected"] = "rejected",
        ["purchase_order.amended"] = "approved", ["purchase_order.amendment_rejected"] = "rejected",
        ["supplier_invoice.approved"] = "approved and posted", ["supplier_invoice.rejected"] = "rejected",
        ["supplier_payment.posted"] = "approved and posted", ["supplier_payment.rejected"] = "rejected",
        ["tds_challan.posted"] = "approved and posted", ["tds_challan.rejected"] = "rejected",
        ["sales_order.approved"] = "approved", ["sales_order.rejected"] = "rejected",
        ["sales_invoice.approved"] = "approved and posted", ["sales_invoice.rejected"] = "rejected",
        ["customer_note.approved"] = "approved and posted", ["customer_note.rejected"] = "rejected",
        ["stock_adjustment.posted"] = "approved and posted", ["stock_adjustment.rejected"] = "rejected",
        ["production_order.approved"] = "approved", ["production_order.rejected"] = "rejected",
        ["budget.approved"] = "approved", ["budget.returned"] = "returned for changes",
        ["year_end.posted"] = "approved and posted", ["year_end.rejected"] = "rejected",
        ["payroll.approved"] = "approved and posted", ["payroll.rejected"] = "rejected",
        ["leave.approved"] = "approved", ["leave.rejected"] = "rejected",
        ["advance.approved"] = "approved and paid", ["advance.rejected"] = "rejected",
        ["reimbursement.approved"] = "approved", ["reimbursement.rejected"] = "rejected",
        ["asset_transaction.posted"] = "approved and posted", ["asset_transaction.rejected"] = "rejected",
        ["depreciation.posted"] = "posted",
    };

    private readonly Dictionary<(Guid User, Guid Company), Actor?> actors = [];
    private readonly Dictionary<Guid, (string Name, Dictionary<Rajex.Domain.Organization.NotificationTemplateKey, Rajex.Domain.Organization.NotificationTemplate> Templates)> wording = [];

    /// <summary>
    /// The company's own wording for a notification (Administration → Notification templates), or the built-in wording when it has none.
    /// </summary>
    private async Task<(string Title, string? Body)> WordingAsync(Guid company, Rajex.Domain.Organization.NotificationTemplateKey key,
        Dictionary<string, string?> values, string title, string? body, CancellationToken ct)
    {
        if (!wording.TryGetValue(company, out var w))
        {
            var name = await db.Companies.AsNoTracking().Where(c => c.Id == company).Select(c => c.Name).FirstOrDefaultAsync(ct) ?? "";
            var list = await db.NotificationTemplates.AsNoTracking().Where(t => t.CompanyId == company && t.IsActive).ToListAsync(ct);
            wording[company] = w = (name, list.ToDictionary(t => t.Key));
        }
        if (!w.Templates.TryGetValue(key, out var t)) return (title, body);
        values["company"] = w.Name;
        var newTitle = Admin.NotificationTemplateService.Render(t.TitleTemplate, values);
        var newBody = t.BodyTemplate is null ? null : Admin.NotificationTemplateService.Render(t.BodyTemplate, values);
        return (newTitle.Length == 0 ? title : Trim(newTitle, 300), string.IsNullOrEmpty(newBody) ? null : Trim(newBody, 1000));
    }
    private readonly Dictionary<Guid, List<Guid>> members = [];

    /// <summary>Processes audit entries not seen yet. Returns the number of notifications created.</summary>
    public async Task<int> RunOnceAsync(CancellationToken ct = default)
    {
        var o = options.Value;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('rajex_notifications'), 1)", ct);
        var now = DateTimeOffset.UtcNow;
        var since = now.AddMinutes(-Math.Max(1, o.LookbackMinutes));
        var entries = await db.AuditLogs.AsNoTracking()
            .Where(a => a.Timestamp > since && a.CompanyId != null && !db.NotificationSources.Any(s => s.AuditLogId == a.Id))
            .OrderBy(a => a.Id).Take(1000).ToListAsync(ct);
        var created = new List<Notification>();
        var about = entries.ToDictionary(a => a.Id, Subject);
        // Who is asked follows from how the document stands now, so only its latest request counts.
        var latest = entries.Where(a => about[a.Id] is not null && Requests.ContainsKey(a.Action)).GroupBy(a => about[a.Id]!.Value).ToDictionary(g => g.Key, g => g.Max(a => a.Id));
        foreach (var a in entries)
        {
            db.NotificationSources.Add(new NotificationSourceEntry { AuditLogId = a.Id, ProcessedAt = now });
            if (about[a.Id] is not { } doc) continue;
            if (Requests.TryGetValue(a.Action, out var rule))
            {
                if (latest[doc] == a.Id) created.AddRange(await RequestAsync(a, doc.Type, doc.Id, rule, now, ct));
            }
            else if (Decisions.TryGetValue(a.Action, out var verb)) created.AddRange(await DecisionAsync(a, doc.Type, doc.Id, verb, now, ct));
        }

        // Requests about documents that are no longer waiting (approved, rejected, cancelled) are resolved, and so are those a later request replaces.
        var touched = about.Values.Where(d => d is not null).Select(d => d!.Value).Distinct().ToList();
        if (touched.Count > 0)
        {
            var ids = touched.Select(t => t.Id).ToList();
            var open = await db.Notifications.Where(n => n.ResolvedAt == null && n.Kind != NotificationKind.Decision && n.EntityId != null && ids.Contains(n.EntityId.Value))
                .ToListAsync(ct);
            foreach (var g in open.GroupBy(n => (n.EntityType, n.EntityId!.Value, n.CompanyId)))
            {
                var doc = await LoadAsync(g.Key.EntityType!, g.Key.Value, g.Key.CompanyId, ct);
                var replacedBy = latest.GetValueOrDefault((g.Key.EntityType!, g.Key.Value));
                foreach (var n in g) if (doc is null || !doc.Pending || n.AuditLogId < replacedBy) n.ResolvedAt = now;
            }
        }

        await db.NotificationSources.Where(s => s.ProcessedAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        await QueueEmailsAsync(created, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return created.Count;
    }

    /// <summary>
    /// Condition checks that no single event announces: active stock items whose available quantity (on hand less open approved
    /// sales orders, all warehouses) is at or below the reorder level. Each item has one open notification per user until it recovers.
    /// </summary>
    public async Task<int> ScanConditionsAsync(Guid? companyId = null, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('rajex_notifications'), 2)", ct);
        var now = DateTimeOffset.UtcNow;
        var companies = await db.Companies.AsNoTracking().Where(c => c.IsActive && (companyId == null || c.Id == companyId)).Select(c => c.Id).ToListAsync(ct);
        var created = new List<Notification>();
        foreach (var c in companies)
        {
            var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == c && i.Type == ItemType.Stock && i.IsActive && i.ReorderLevel > 0).ToListAsync(ct);
            var open = await db.Notifications.Where(n => n.CompanyId == c && n.Event == "stock.low" && n.ResolvedAt == null).ToListAsync(ct);
            if (items.Count == 0 && open.Count == 0) continue;
            var onHand = await db.StockBalances.AsNoTracking().Where(x => x.CompanyId == c)
                .GroupBy(x => x.ItemId).Select(g => new { ItemId = g.Key, Q = g.Sum(x => x.Quantity - x.BlockedQuantity) }).ToDictionaryAsync(x => x.ItemId, x => x.Q, ct);
            var reserved = await (from l in db.SalesOrderLines join so in db.SalesOrders on l.SalesOrderId equals so.Id
                                  where so.CompanyId == c && so.Status == SalesOrderStatus.Approved && l.ItemId != null
                                  group l by l.ItemId into g
                                  select new { ItemId = g.Key!.Value, Q = g.Sum(x => x.Quantity - x.DeliveredQuantity) }).ToDictionaryAsync(x => x.ItemId, x => x.Q, ct);
            var low = items.Select(i => (Item: i, Avail: onHand.GetValueOrDefault(i.Id) - Math.Max(0, reserved.GetValueOrDefault(i.Id))))
                .Where(x => x.Avail <= x.Item.ReorderLevel).ToDictionary(x => x.Item.Id);

            foreach (var n in open.Where(n => n.EntityId is null || !low.ContainsKey(n.EntityId.Value))) n.ResolvedAt = now;
            if (low.Count == 0) continue;
            var recipients = new List<Guid>();
            foreach (var u in await MembersAsync(c, ct))
                if (await ActorAsync(u, c, ct) is { } a && a.Has(Permissions.InventoryView) && a.BranchScope is null) recipients.Add(u);
            var have = open.Where(n => n.ResolvedAt == null).Select(n => (n.UserId, n.DedupKey)).ToHashSet();
            foreach (var (id, x) in low)
            foreach (var u in recipients)
            {
                var key = $"stock.low:{id}";
                if (have.Contains((u, key))) continue;
                var (title, body) = await WordingAsync(c, Rajex.Domain.Organization.NotificationTemplateKey.LowStock,
                    new() { ["item"] = $"{x.Item.Code} {x.Item.Name}", ["available"] = Qty(x.Avail), ["reorderLevel"] = Qty(x.Item.ReorderLevel),
                        ["reorderQuantity"] = x.Item.ReorderQuantity > 0 ? Qty(x.Item.ReorderQuantity) : null },
                    $"Low stock: {x.Item.Code} {x.Item.Name}",
                    $"Available {Qty(x.Avail)} is at or below the reorder level of {Qty(x.Item.ReorderLevel)}." +
                        (x.Item.ReorderQuantity > 0 ? $" Suggested reorder quantity {Qty(x.Item.ReorderQuantity)}." : ""), ct);
                var n = new Notification
                {
                    CompanyId = c, UserId = u, Kind = NotificationKind.Exception, Event = "stock.low", DedupKey = key, CreatedAt = now,
                    Title = title,
                    Body = body,
                    Link = "inventory/availability", EntityType = nameof(Item), EntityId = id,
                };
                db.Notifications.Add(n);
                created.Add(n);
            }
        }
        await QueueEmailsAsync(created, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return created.Count;
    }

    /// <summary>
    /// Tells everyone who may open System health when backups, their copies outside the server or restore drills stop. Each problem has one
    /// open notification per person and company until it is solved, and counts as new again after a week. Only where the backup service
    /// reports to this server.
    /// </summary>
    /// <param name="warn">False shortly after a start: then only what is solved is cleared away.</param>
    /// <param name="only">These companies; all of them when null.</param>
    public async Task<int> ScanBackupsAsync(bool warn, IReadOnlyCollection<Guid>? only = null, CancellationToken ct = default)
    {
        var problems = backups.Read().Problems;
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(hashtext('rajex_notifications'), 2)", ct);
        var now = DateTimeOffset.UtcNow;
        var open = await db.Notifications.Where(n => n.Event.StartsWith("backup.") && n.ResolvedAt == null && (only == null || only.Contains(n.CompanyId))).ToListAsync(ct);
        foreach (var n in open.Where(n => problems.All(p => p.Event != n.Event))) n.ResolvedAt = now;
        var created = new List<Notification>();
        if (warn && problems.Count > 0)
            foreach (var c in await db.Companies.AsNoTracking().Where(c => c.IsActive && (only == null || only.Contains(c.Id))).Select(c => c.Id).ToListAsync(ct))
            foreach (var u in await MembersAsync(c, ct))
            {
                if (await ActorAsync(u, c, ct) is not { } a || !a.Has(Permissions.CompanyManage)) continue;
                foreach (var p in problems)
                {
                    var n = open.Find(n => n.UserId == u && n.CompanyId == c && n.Event == p.Event);
                    if (n is null)
                        db.Notifications.Add(n = new Notification
                        {
                            CompanyId = c, UserId = u, Kind = NotificationKind.Exception, Event = p.Event, DedupKey = $"{p.Event}:{c}", CreatedAt = now,
                            Title = p.Title, Body = p.Body, Link = "system-health",
                        });
                    else if (n.CreatedAt > now.AddDays(-7)) continue;
                    else (n.CreatedAt, n.ReadAt) = (now, null);
                    created.Add(n);
                }
            }
        // All companies are on the same server: one e-mail for each person, not one for each of their companies.
        await QueueEmailsAsync(created.DistinctBy(n => (n.UserId, n.Event)).ToList(), ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return created.Count;
    }

    /// <summary>The document an entry is about. What happens to a purchase order amendment is logged on its order, with the amendment in the data.</summary>
    private static (string Type, Guid Id)? Subject(AuditLog a) =>
        a.Action.StartsWith("purchase_order.amend", StringComparison.Ordinal) ? Guid.TryParse(Field(a.Data, "amendmentId"), out var amendment) ? (nameof(PurchaseOrderAmendment), amendment) : null
        : Guid.TryParse(a.EntityId, out var id) ? (a.EntityType, id) : null;

    private async Task<List<Notification>> RequestAsync(AuditLog a, string type, Guid entityId, RequestRule rule, DateTimeOffset now, CancellationToken ct)
    {
        var company = a.CompanyId!.Value;
        var doc = await LoadAsync(type, entityId, company, ct);
        if (doc is null || !doc.Pending) return [];
        CompanyClock.Use(await zones.GetAsync(company, ct));   // a delegation counts from and to a day
        var turn = await workflow.TurnAsync(company, type, entityId, ct);
        if (turn is null && rule.Permission is null) return [];
        var needed = turn?.Permissions ?? [rule.Permission!];
        var limited = turn?.LimitApplies ?? rule.LimitApplies;
        var step = turn is null ? null : $"Step {turn.Number} of {turn.Of}: {turn.Label}";
        var list = new List<Notification>();
        foreach (var u in await MembersAsync(company, ct))
        {
            if (u == a.UserId || u == doc.Submitter) continue;          // the maker never approves their own document
            if (turn is not null && !turn.People.Contains(u)) continue;
            var actor = await ActorAsync(u, company, ct);
            if (actor is null || !needed.All(actor.Has)) continue;
            var reachable = doc.BranchId.HasValue ? actor.CanAccessBranch(doc.BranchId.Value) : actor.BranchScope is null;
            if (!reachable) continue;
            if (limited && doc.Amount is { } amt && !actor.HasUnlimitedApproval && (actor.ApprovalLimit is null || amt > actor.ApprovalLimit)) continue;
            var (title, body) = await WordingAsync(company,
                rule.Kind == NotificationKind.Exception ? Rajex.Domain.Organization.NotificationTemplateKey.Exception : Rajex.Domain.Organization.NotificationTemplateKey.ApprovalRequest,
                new() { ["document"] = doc.Label, ["headline"] = rule.Headline ?? "awaits your approval", ["amount"] = doc.Amount?.ToString("N2", CultureInfo.InvariantCulture), ["detail"] = Join(step, doc.Detail) },
                $"{doc.Label} {rule.Headline ?? "awaits your approval"}",
                Join(doc.Amount is { } x ? $"Amount ₹{x.ToString("N2", CultureInfo.InvariantCulture)}" : null, step, doc.Detail), ct);
            var n = new Notification
            {
                CompanyId = company, UserId = u, Kind = rule.Kind, Event = a.Action, DedupKey = $"audit:{a.Id}", CreatedAt = now, AuditLogId = a.Id,
                Title = title,
                Body = body,
                Link = doc.Link, EntityType = type, EntityId = entityId,
            };
            db.Notifications.Add(n);
            list.Add(n);
        }
        return list;
    }

    private async Task<List<Notification>> DecisionAsync(AuditLog a, string type, Guid entityId, string verb, DateTimeOffset now, CancellationToken ct)
    {
        var company = a.CompanyId!.Value;
        var doc = await LoadAsync(type, entityId, company, ct);
        if (doc?.Submitter is not { } to || to == a.UserId) return [];     // own action: nothing to tell
        if (await ActorAsync(to, company, ct) is null) return [];          // no longer a member
        var by = a.UserId is { } uid ? await db.Users.AsNoTracking().Where(x => x.Id == uid).Select(x => x.FullName).FirstOrDefaultAsync(ct) : null;
        var reason = (Field(a.Data, "reason") ?? Field(a.Data, "note")) is { } why ? Trim(why, 500) : null;
        var (title, body) = await WordingAsync(company, Rajex.Domain.Organization.NotificationTemplateKey.Decision,
            new() { ["document"] = doc.Label, ["action"] = verb, ["by"] = by, ["reason"] = reason },
            $"{doc.Label} was {verb}" + (by is null ? "" : $" by {by}"), reason is { } r ? $"Reason: {r}" : null, ct);
        var n = new Notification
        {
            CompanyId = company, UserId = to, Kind = NotificationKind.Decision, Event = a.Action, DedupKey = $"audit:{a.Id}", CreatedAt = now, AuditLogId = a.Id,
            Title = title,
            Body = body,
            Link = doc.Link, EntityType = type, EntityId = entityId,
        };
        db.Notifications.Add(n);
        return [n];
    }

    private async Task QueueEmailsAsync(List<Notification> created, CancellationToken ct)
    {
        if (created.Count == 0 || !email.IsConfigured) return;
        var userIds = created.Select(n => n.UserId).Distinct().ToList();
        var optedIn = await (from s in db.UserNotificationSettings join u in db.Users on s.UserId equals u.Id
                             where userIds.Contains(s.UserId) && s.EmailEnabled && u.IsActive
                             select new { u.Id, u.Email }).ToDictionaryAsync(x => x.Id, x => x.Email, ct);
        if (optedIn.Count == 0) return;
        var companyIds = created.Select(n => n.CompanyId).Distinct().ToList();
        var names = await db.Companies.AsNoTracking().Where(c => companyIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var baseUrl = options.Value.LinkBase;
        foreach (var n in created)
        {
            if (!optedIn.TryGetValue(n.UserId, out var to)) continue;
            var company = names.GetValueOrDefault(n.CompanyId, "Vornlo");
            var language = await languages.GetAsync(n.CompanyId, ct);
            var title = ServerText.TranslateNotice(n.Title, language);
            var body = string.Join("\n", new[]
            {
                title, n.Body is null ? null : ServerText.TranslateNotice(n.Body, language), "",
                baseUrl is not null && n.Link is not null ? ServerText.SayIn(language, "Open: {0}", $"{baseUrl}/c/{n.CompanyId}/{n.Link}") : null,
                ServerText.SayIn(language, "Company: {0}", company), "",
                ServerText.SayIn(language, "You receive this because e-mail notifications are on for your Vornlo account. Turn them off on the Notifications page."),
            }.Where(l => l is not null));
            db.EmailMessages.Add(new EmailMessage
            {
                CompanyId = n.CompanyId, UserId = n.UserId, NotificationId = n.Id, ToAddress = to, Status = EmailStatus.Pending,
                Subject = Trim($"[{company}] {title}", 250), Body = Trim(body, 4000), CreatedAt = n.CreatedAt, NextAttemptAt = n.CreatedAt,
            });
        }
    }

    internal async Task<DocInfo?> LoadAsync(string type, Guid id, Guid company, CancellationToken ct)
    {
        switch (type)
        {
            case nameof(Journal):
                return await db.Journals.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Journal " + (x.Number ?? "(draft)"), x.BranchId, x.Status == JournalStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "journals/" + x.Id, x.TotalDebit, x.Narration)).FirstOrDefaultAsync(ct);
            case nameof(PurchaseRequisition):
                return await db.PurchaseRequisitions.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Purchase requisition " + (x.Number ?? "(draft)"), x.BranchId, x.Status == RequisitionStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "purchase-requisitions/" + x.Id, null, null)).FirstOrDefaultAsync(ct);
            case nameof(PurchaseOrder):
                return await db.PurchaseOrders.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Purchase order " + (x.Number ?? "(draft)"), x.BranchId, x.Status == PurchaseOrderStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "purchase-orders/" + x.Id, x.TotalAmount, null)).FirstOrDefaultAsync(ct);
            case nameof(PurchaseOrderAmendment):
                return await (from x in db.PurchaseOrderAmendments join po in db.PurchaseOrders on x.PurchaseOrderId equals po.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo("Amendment " + x.AmendmentNo + " of purchase order " + po.Number, po.BranchId, x.Status == PurchaseOrderAmendmentStatus.PendingApproval,
                                  x.CreatedBy, "purchase-orders/" + po.Id, x.NewTotal > x.OldTotal ? x.NewTotal : x.OldTotal, x.Reason)).FirstOrDefaultAsync(ct);
            case nameof(SupplierInvoice):
                return await db.SupplierInvoices.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Supplier bill " + x.SupplierInvoiceNumber, x.BranchId, x.Status == SupplierInvoiceStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "supplier-invoices/" + x.Id, x.TotalAmount, x.MatchNotes)).FirstOrDefaultAsync(ct);
            case nameof(SupplierPayment):
                return await db.SupplierPayments.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Supplier payment " + (x.Number ?? "(draft)"), x.BranchId, x.Status == PaymentStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "supplier-payments/" + x.Id, x.Amount, null)).FirstOrDefaultAsync(ct);
            case nameof(TdsChallan):
                return await db.TdsChallans.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("TDS challan " + (x.Number ?? "(draft)"), x.BranchId, x.Status == TdsChallanStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "tds-challans/" + x.Id, x.Amount, null)).FirstOrDefaultAsync(ct);
            case nameof(SalesOrder):
                return await db.SalesOrders.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Sales order " + (x.Number ?? "(draft)"), x.BranchId, x.Status == SalesOrderStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "sales-orders/" + x.Id, x.TotalAmount, x.CreditHoldNote)).FirstOrDefaultAsync(ct);
            case nameof(SalesInvoice):
                return await db.SalesInvoices.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Sales invoice " + (x.Number ?? "(draft)"), x.BranchId, x.Status == SalesInvoiceStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "sales-invoices/" + x.Id, x.TotalAmount, x.CreditHoldNote)).FirstOrDefaultAsync(ct);
            case nameof(CustomerNote):
                return await db.CustomerNotes.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo((x.Kind == NoteKind.CreditNote ? "Credit note " : "Debit note ") + (x.Number ?? "(draft)"), x.BranchId,
                        x.Status == NoteStatus.PendingApproval, x.SubmittedBy ?? x.CreatedBy, "customer-notes/" + x.Id, x.TotalAmount, null)).FirstOrDefaultAsync(ct);
            case nameof(StockAdjustment):
                var worth = Inventory.StockAdjustmentWorth.Lines(db, company);
                return await db.StockAdjustments.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Stock adjustment " + (x.Number ?? "(draft)"), x.BranchId, x.Status == StockAdjustmentStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "stock-adjustments/" + x.Id, worth.Where(l => l.AdjustmentId == x.Id).Sum(l => l.Value), x.Reason)).FirstOrDefaultAsync(ct);
            case nameof(ProductionOrder):
                return await (from x in db.ProductionOrders join i in db.Items on x.FinishedItemId equals i.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo(x.Number == null ? "Production order for " + i.Code : "Production order " + x.Number, x.BranchId, x.Status == ProductionOrderStatus.PendingApproval,
                                  x.SubmittedBy ?? x.CreatedBy, "production-orders/" + x.Id, x.PlannedCost, x.Number == null ? i.Name : null)).FirstOrDefaultAsync(ct);
            case nameof(Budget):
                return await db.Budgets.AsNoTracking().Where(x => x.Id == id && x.CompanyId == company)
                    .Select(x => new DocInfo("Budget " + x.Name + " (revision " + x.Revision + ")", x.BranchId, x.Status == BudgetStatus.PendingApproval,
                        x.SubmittedBy ?? x.CreatedBy, "budgets/" + x.Id, null, null)).FirstOrDefaultAsync(ct);
            case nameof(YearEndClosing):
                return await (from x in db.YearEndClosings join fy in db.FinancialYears on x.FinancialYearId equals fy.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo("Year-end closing " + fy.Code, null, x.Status == YearEndClosingStatus.PendingApproval, x.CreatedBy,
                                  "year-end", x.Amount, null)).FirstOrDefaultAsync(ct);
            case nameof(PayrollRun):
            {
                var r = await db.PayrollRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company, ct);
                return r is null ? null : new DocInfo($"Payroll {r.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture)}", null,
                    r.Status == PayrollRunStatus.PendingApproval, r.SubmittedBy ?? r.CreatedBy, $"payroll/{r.Id}", r.Net, null);
            }
            case nameof(LeaveApplication):
                return await (from x in db.LeaveApplications join e in db.Employees on x.EmployeeId equals e.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo("Leave application of " + e.Name + " (" + e.Code + ")", e.BranchId, x.Status == LeaveStatus.Pending,
                                  x.CreatedBy, "attendance", null, null)).FirstOrDefaultAsync(ct);
            case nameof(EmployeeAdvance):
                return await (from x in db.EmployeeAdvances join e in db.Employees on x.EmployeeId equals e.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo("Salary advance to " + e.Name + " (" + e.Code + ")", x.BranchId, x.Status == AdvanceStatus.Pending,
                                  x.CreatedBy, "payroll", x.Amount, null)).FirstOrDefaultAsync(ct);
            case nameof(Reimbursement):
                return await (from x in db.Reimbursements join e in db.Employees on x.EmployeeId equals e.Id
                              where x.Id == id && x.CompanyId == company
                              select new DocInfo("Reimbursement claim of " + e.Name + " (" + e.Code + ")", e.BranchId, x.Status == ReimbursementStatus.Pending,
                                  x.CreatedBy, "payroll", x.Amount, x.Description)).FirstOrDefaultAsync(ct);
            case nameof(AssetTransaction):
            {
                var t = await (from x in db.AssetTransactions join fa in db.FixedAssets on x.AssetId equals fa.Id
                               where x.Id == id && x.CompanyId == company
                               select new { x.Type, x.Status, x.CreatedBy, x.Amount, x.AssetId, fa.Code, fa.BranchId }).FirstOrDefaultAsync(ct);
                return t is null ? null : new DocInfo($"Asset {t.Type.ToString().ToLowerInvariant()} for {t.Code}", t.BranchId,
                    t.Status == AssetTransactionStatus.Pending, t.CreatedBy, $"assets/{t.AssetId}", t.Amount == 0 ? null : t.Amount, null);
            }
            case nameof(DepreciationRun):
            {
                var r = await db.DepreciationRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == company, ct);
                return r is null ? null : new DocInfo($"Depreciation for {r.Month.ToString("MMM yyyy", CultureInfo.InvariantCulture)}", null,
                    r.Status == DepreciationRunStatus.Draft, r.CreatedBy, "depreciation", r.Total, null);
            }
            default:
                return null;
        }
    }

    private async Task<List<Guid>> MembersAsync(Guid company, CancellationToken ct)
    {
        if (!members.TryGetValue(company, out var list))
            members[company] = list = await db.UserCompanyRoles.AsNoTracking().Where(x => x.CompanyId == company).Select(x => x.UserId).Distinct().ToListAsync(ct);
        return list;
    }

    private async Task<Actor?> ActorAsync(Guid user, Guid company, CancellationToken ct)
    {
        if (!actors.TryGetValue((user, company), out var a)) actors[(user, company)] = a = await permissions.ResolveAsync(user, company, ct);
        return a;
    }

    /// <summary>A text in the data of an audit entry.</summary>
    private static string? Field(string? json, string name)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var d = JsonDocument.Parse(json);
            return d.RootElement.ValueKind == JsonValueKind.Object && d.RootElement.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;
        }
        catch (JsonException) { return null; }
    }

    private static string? Join(params string?[] parts)
    {
        var s = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return s.Length == 0 ? null : Trim(s, 1000);
    }

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    private static string Qty(decimal q) => q.ToString("0.###", CultureInfo.InvariantCulture);
}
