using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Admin;

public record NotificationTemplateInput([Required, MaxLength(300)] string TitleTemplate, [MaxLength(1000)] string? BodyTemplate, bool IsActive);
public record NotificationTemplateView(NotificationTemplateKey Key, string Description, IReadOnlyList<string> Placeholders, string DefaultTitle, string? DefaultBody,
    bool Customised, bool IsActive, string? TitleTemplate, string? BodyTemplate, [property: ServerText(Notice = true)] string SampleTitle, [property: ServerText(Notice = true)] string? SampleBody);

/// <summary>
/// Company wording for notifications (12). Placeholders are written in braces, e.g. {document}; only the placeholders listed for a kind are
/// accepted. The rendered wording is used for the in-app notification and its e-mail. Needs <c>company.manage</c> to change; members with
/// <c>company.view</c> may read.
/// </summary>
public partial class NotificationTemplateService(RajexDbContext db, AuditWriter audit)
{
    public record Spec(string Description, string[] Placeholders, string DefaultTitle, string? DefaultBody, Dictionary<string, string> Sample);

    public static readonly IReadOnlyDictionary<NotificationTemplateKey, Spec> Specs = new Dictionary<NotificationTemplateKey, Spec>
    {
        [NotificationTemplateKey.ApprovalRequest] = new("A document waits for someone's approval.", ["document", "headline", "amount", "detail", "company"],
            "{document} {headline}", "Amount ₹{amount} · {detail}",
            new() { ["document"] = "Purchase order PO/HO/2026-27/000012", ["headline"] = "awaits your approval", ["amount"] = "1,18,000.00", ["detail"] = "Supplier Acme Steels", ["company"] = "Your company" }),
        [NotificationTemplateKey.Exception] = new("A document needs approval because a rule was broken (credit hold, invoice mismatch).", ["document", "headline", "amount", "detail", "company"],
            "{document} {headline}", "Amount ₹{amount} · {detail}",
            new() { ["document"] = "Sales invoice SI/HO/2026-27/000031", ["headline"] = "is on credit hold and needs approval", ["amount"] = "42,500.00", ["detail"] = "Customer Ravi Traders", ["company"] = "Your company" }),
        [NotificationTemplateKey.Decision] = new("Tells the maker that their document was approved, posted or rejected.", ["document", "action", "by", "reason", "company"],
            "{document} was {action} by {by}", "Reason: {reason}",
            new() { ["document"] = "Journal JV/HO/2026-27/000007", ["action"] = "approved and posted", ["by"] = "Anita (Accounts)", ["reason"] = "", ["company"] = "Your company" }),
        [NotificationTemplateKey.LowStock] = new("An item's available stock is at or below its reorder level.", ["item", "available", "reorderLevel", "reorderQuantity", "company"],
            "Low stock: {item}", "Available {available} is at or below the reorder level of {reorderLevel}.",
            new() { ["item"] = "BRG-6204 Ball bearing 6204", ["available"] = "8", ["reorderLevel"] = "20", ["reorderQuantity"] = "100", ["company"] = "Your company" }),
    };

    [GeneratedRegex(@"\{([A-Za-z]+)\}")] private static partial Regex Placeholder();
    [GeneratedRegex(@"[ \t]{2,}")] private static partial Regex Spaces();
    [GeneratedRegex(@"(^[\s·:,-]+)|([\s·:,-]+$)")] private static partial Regex Edges();

    /// <summary>Fills a template. Missing values become empty and the leftover separators at the ends are removed.</summary>
    public static string Render(string template, IReadOnlyDictionary<string, string?> values)
    {
        var s = Placeholder().Replace(template, m => values.TryGetValue(m.Groups[1].Value, out var v) ? v ?? "" : m.Value);
        s = Spaces().Replace(s, " ");
        return Edges().Replace(s.Trim(), "");
    }

    public async Task<List<NotificationTemplateView>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var rows = await db.NotificationTemplates.AsNoTracking().Where(t => t.CompanyId == actor.CompanyId).ToDictionaryAsync(t => t.Key, ct);
        return Specs.Select(kv => View(kv.Key, rows.GetValueOrDefault(kv.Key))).ToList();
    }

    public async Task<NotificationTemplateView> SaveAsync(Actor actor, NotificationTemplateKey key, NotificationTemplateInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        if (!Specs.TryGetValue(key, out var spec)) throw new BusinessRuleException("validation", "Unknown notification kind.");
        var title = PurchasingSupport.Clean(input.TitleTemplate, 300) ?? throw new BusinessRuleException("validation", "The title is required.");
        var body = PurchasingSupport.Clean(input.BodyTemplate, 1000);
        foreach (var text in new[] { title, body }.Where(t => t is not null))
            foreach (Match m in Placeholder().Matches(text!))
                if (!spec.Placeholders.Contains(m.Groups[1].Value))
                    throw new BusinessRuleException("template.placeholder",
                        $"{{{m.Groups[1].Value}}} is not available here. Use: {string.Join(", ", spec.Placeholders.Select(p => $"{{{p}}}"))}.");
        if (title.Contains('<') || (body?.Contains('<') ?? false))
            throw new BusinessRuleException("template.markup", "Templates are plain text; remove the < > markup.");
        var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.Key == key, ct);
        if (t is null) { t = new NotificationTemplate { CompanyId = actor.CompanyId, Key = key }; db.NotificationTemplates.Add(t); }
        t.TitleTemplate = title; t.BodyTemplate = body; t.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, "notification_template.saved", nameof(NotificationTemplate), t.Id, new { key, t.IsActive });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("template.concurrent", "Someone else saved this template at the same time; reload and try again.");
        }
        return View(key, t);
    }

    /// <summary>Back to the built-in wording (the saved template is removed; the change is in the audit log).</summary>
    public async Task<NotificationTemplateView> ResetAsync(Actor actor, NotificationTemplateKey key, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        if (!Specs.ContainsKey(key)) throw new BusinessRuleException("validation", "Unknown notification kind.");
        var t = await db.NotificationTemplates.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.Key == key, ct);
        if (t is not null)
        {
            audit.Add(actor.CompanyId, "notification_template.reset", nameof(NotificationTemplate), t.Id, new { key, t.TitleTemplate, t.BodyTemplate });
            db.NotificationTemplates.Remove(t);
            await db.SaveChangesAsync(ct);
        }
        return View(key, null);
    }

    private static NotificationTemplateView View(NotificationTemplateKey key, NotificationTemplate? t)
    {
        var spec = Specs[key];
        var sample = spec.Sample.ToDictionary(kv => kv.Key, kv => (string?)kv.Value);
        var active = t is { IsActive: true };
        var title = Render(active ? t!.TitleTemplate : spec.DefaultTitle, sample);
        var bodyTemplate = active ? t!.BodyTemplate : spec.DefaultBody;
        var body = bodyTemplate is null ? null : Render(bodyTemplate, sample);
        return new NotificationTemplateView(key, spec.Description, spec.Placeholders, spec.DefaultTitle, spec.DefaultBody, t is not null, t?.IsActive ?? false,
            t?.TitleTemplate, t?.BodyTemplate, title, string.IsNullOrEmpty(body) ? null : body);
    }
}
