using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Admin;

// ───────────────────────────── Localization ─────────────────────────────

public record LocalizationInput([Required, MaxLength(64)] string TimeZone, DateDisplayFormat DateFormat, NumberGrouping NumberGrouping, [MaxLength(10)] string? Language = null);
public record LocalizationView(string TimeZone, DateDisplayFormat DateFormat, NumberGrouping NumberGrouping, string Language, bool Customised,
    IReadOnlyList<string> TimeZones, IReadOnlyList<string> Languages);

/// <summary>
/// How dates, times and numbers are shown to the company's users (12), and which day is "today" for them (CompanyClock). Amounts, tax and
/// what is in the books already are not changed by it. The company's default screen language is kept here too; each user may pick another on
/// their own device.
/// </summary>
public class LocalizationService(RajexDbContext db, AuditWriter audit, CompanyLanguages companyLanguages, CompanyTimeZones zones)
{
    /// <summary>Time zones offered. A fixed list, so the setting never depends on the server's time-zone database.</summary>
    public static readonly string[] TimeZones =
    [
        "Asia/Kolkata", "Asia/Dubai", "Asia/Singapore", "Asia/Colombo", "Asia/Dhaka", "Asia/Kathmandu",
        "Europe/London", "Europe/Berlin", "America/New_York", "America/Chicago", "America/Los_Angeles", "Australia/Sydney", "UTC",
    ];
    /// <summary>Languages the web app and the server's own messages have catalogues for (codes).</summary>
    public static readonly string[] Languages = ServerText.Languages;

    public async Task<LocalizationView> GetAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var row = await db.CompanyLocalizations.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct);
        return View(row);
    }

    public async Task<LocalizationView> SaveAsync(Actor actor, LocalizationInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var zone = TimeZones.FirstOrDefault(z => string.Equals(z, input.TimeZone?.Trim(), StringComparison.Ordinal))
                   ?? throw new BusinessRuleException("localization.time_zone", $"Choose one of: {string.Join(", ", TimeZones)}.");
        if (!Enum.IsDefined(input.DateFormat) || !Enum.IsDefined(input.NumberGrouping))
            throw new BusinessRuleException("validation", "Unknown date or number format.");
        var language = input.Language is null ? null : Languages.FirstOrDefault(l => l == input.Language.Trim())
            ?? throw new BusinessRuleException("localization.language", $"Choose one of: {string.Join(", ", Languages)}.");
        var row = await db.CompanyLocalizations.FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId, ct);
        if (row is null) { row = new CompanyLocalization { CompanyId = actor.CompanyId }; db.CompanyLocalizations.Add(row); }
        var before = new { row.TimeZone, row.DateFormat, row.NumberGrouping, row.Language };
        row.TimeZone = zone; row.DateFormat = input.DateFormat; row.NumberGrouping = input.NumberGrouping;
        if (language is not null) row.Language = language;
        audit.Add(actor.CompanyId, "localization.saved", nameof(CompanyLocalization), row.Id, new { before, after = new { zone, input.DateFormat, input.NumberGrouping, row.Language } });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            throw new ConflictException("localization.concurrent", "Someone else saved these settings at the same time; reload and try again.");
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("localization.concurrent", "Someone else saved these settings at the same time; reload and try again.");
        }
        companyLanguages.Changed(actor.CompanyId);
        zones.Changed(actor.CompanyId);
        return View(row);
    }

    private static LocalizationView View(CompanyLocalization? r) =>
        new(r?.TimeZone ?? CompanyClock.DefaultZone, r?.DateFormat ?? DateDisplayFormat.DayMonthNameYear, r?.NumberGrouping ?? NumberGrouping.Indian,
            r?.Language ?? "en", r is not null, TimeZones, Languages);
}

// ───────────────────────────── Master data quality ─────────────────────────────

public record DataIssue(string Area, Guid Id, string Code, string Name, [property: ServerText] string Problem, string Rule);
public record DataQualityView(DateTimeOffset CheckedAt, int Customers, int Suppliers, int Items, int IssueCount,
    IReadOnlyDictionary<string, int> ByRule, IReadOnlyList<DataIssue> Issues);

/// <summary>
/// Master data governance (12): a read-only check of customers, suppliers and items for problems that break GST returns or create
/// duplicates. It changes nothing; each row says what to fix. Needs <c>company.manage</c> or <c>reports.view</c>.
/// </summary>
public class MasterDataQualityService(RajexDbContext db)
{
    private const int MaxIssues = 1000;

    public async Task<DataQualityView> CheckAsync(Actor actor, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.CompanyManage) && !actor.Has(Permissions.ReportsView))
            throw new ForbiddenException("You need company management or report access for the data quality check.");
        var co = actor.CompanyId;
        var issues = new List<DataIssue>();

        var customers = await db.Customers.AsNoTracking().Where(c => c.CompanyId == co && c.IsActive)
            .Select(c => new Party(c.Id, c.Code, c.Name, c.Gstin, c.Pan, c.StateCode, c.Email, c.Phone)).ToListAsync(ct);
        var suppliers = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == co && s.IsActive)
            .Select(s => new Party(s.Id, s.Code, s.Name, s.Gstin, s.Pan, s.StateCode, s.Email, s.Phone)).ToListAsync(ct);
        CheckParties("Customer", customers, issues);
        CheckParties("Supplier", suppliers, issues);

        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == co && i.IsActive)
            .Select(i => new { i.Id, i.Code, i.Name, i.HsnCode, i.Type }).ToListAsync(ct);
        foreach (var i in items)
        {
            var hsn = i.HsnCode?.Trim();
            if (string.IsNullOrEmpty(hsn)) issues.Add(new("Item", i.Id, i.Code, i.Name, "No HSN/SAC code; it is needed on GST invoices.", "item.hsn_missing"));
            else if (!hsn.All(char.IsAsciiDigit) || hsn.Length is not (4 or 6 or 8))
                issues.Add(new("Item", i.Id, i.Code, i.Name, $"HSN/SAC \"{hsn}\" is not 4, 6 or 8 digits.", "item.hsn_format"));
        }
        foreach (var g in items.GroupBy(i => Norm(i.Name)).Where(g => g.Key.Length > 0 && g.Count() > 1))
            foreach (var i in g)
                issues.Add(new("Item", i.Id, i.Code, i.Name, $"Same name as {string.Join(", ", g.Where(x => x.Id != i.Id).Select(x => x.Code))}.", "item.duplicate_name"));

        var byRule = issues.GroupBy(x => x.Rule).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => g.Count());
        return new DataQualityView(DateTimeOffset.UtcNow, customers.Count, suppliers.Count, items.Count, issues.Count, byRule,
            issues.OrderBy(x => x.Area).ThenBy(x => x.Code).Take(MaxIssues).ToList());
    }

    private record Party(Guid Id, string Code, string Name, string? Gstin, string? Pan, string? StateCode, string? Email, string? Phone);

    private static void CheckParties(string area, List<Party> rows, List<DataIssue> issues)
    {
        var a = area.ToLowerInvariant();
        foreach (var p in rows)
        {
            var gstin = p.Gstin?.Trim().ToUpperInvariant();
            if (string.IsNullOrWhiteSpace(p.StateCode))
                issues.Add(new(area, p.Id, p.Code, p.Name, "No state code; GST place of supply cannot be worked out.", $"{a}.state_missing"));
            if (!string.IsNullOrEmpty(gstin))
            {
                if (gstin.Length != 15)
                    issues.Add(new(area, p.Id, p.Code, p.Name, $"GSTIN \"{gstin}\" is not 15 characters.", $"{a}.gstin_format"));
                else
                {
                    if (!string.IsNullOrWhiteSpace(p.StateCode) && gstin[..2] != p.StateCode.Trim().PadLeft(2, '0'))
                        issues.Add(new(area, p.Id, p.Code, p.Name, $"GSTIN starts with state {gstin[..2]} but the state code is {p.StateCode}.", $"{a}.gstin_state"));
                    if (!string.IsNullOrWhiteSpace(p.Pan) && gstin.Substring(2, 10) != p.Pan.Trim().ToUpperInvariant())
                        issues.Add(new(area, p.Id, p.Code, p.Name, "The PAN inside the GSTIN does not match the PAN.", $"{a}.gstin_pan"));
                }
            }
            if (string.IsNullOrWhiteSpace(p.Email) && string.IsNullOrWhiteSpace(p.Phone))
                issues.Add(new(area, p.Id, p.Code, p.Name, "No e-mail or phone.", $"{a}.contact_missing"));
        }
        Duplicates(area, rows, p => p.Gstin?.Trim().ToUpperInvariant() ?? "", "GSTIN", $"{a}.duplicate_gstin", issues);
        Duplicates(area, rows, p => p.Pan?.Trim().ToUpperInvariant() ?? "", "PAN", $"{a}.duplicate_pan", issues, skipWhenGstinDiffers: true);
        Duplicates(area, rows, p => Norm(p.Name), "name", $"{a}.duplicate_name", issues);
    }

    private static void Duplicates(string area, List<Party> rows, Func<Party, string> key, string what, string rule, List<DataIssue> issues,
        bool skipWhenGstinDiffers = false)
    {
        foreach (var g in rows.GroupBy(key).Where(g => g.Key.Length > 0 && g.Count() > 1))
        {
            // One PAN may hold a GSTIN in each state; those are separate registrations, not duplicates.
            if (skipWhenGstinDiffers && g.Select(p => p.Gstin?.Trim().ToUpperInvariant()).Distinct().Count() == g.Count() && g.All(p => !string.IsNullOrWhiteSpace(p.Gstin)))
                continue;
            foreach (var p in g)
                issues.Add(new(area, p.Id, p.Code, p.Name, $"Same {what} as {string.Join(", ", g.Where(x => x.Id != p.Id).Select(x => x.Code))}.", rule));
        }
    }

    private static string Norm(string? s) =>
        new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}

// ───────────────────────────── API keys ─────────────────────────────

public record ApiKeyInput([Required, MaxLength(100)] string Name, [Required] List<string> Scopes, DateOnly ExpiresOn);
public record ApiKeyView(Guid Id, string Name, string Prefix, IReadOnlyList<string> Scopes, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt,
    DateTimeOffset? RevokedAt, DateTimeOffset? LastUsedAt, long UseCount, string Status);
public record ApiKeyCreated(ApiKeyView Key, string Secret);
public record IntegrationStatusView(bool EmailConfigured, string EmailProvider, int ActiveApiKeys, IReadOnlyDictionary<string, string> Scopes,
    IReadOnlyList<string> NotAvailable,
    string StorageProvider = "Local directory", bool StorageConfigured = true,
    string GstPortalProvider = "none", bool GstPortalConfigured = false,
    string AiProvider = "Not configured", bool AiConfigured = false);

/// <summary>
/// Read-only API keys for other systems (12). A key is shown once; only its SHA-256 hash is stored. Keys always expire (at most a year),
/// can be revoked, and only give the scopes listed — each scope needs the creator to hold the matching view permission, and keys are
/// company-wide, so the creator must not be limited to some branches.
/// </summary>
public class ApiKeyService(RajexDbContext db, AuditWriter audit, IEmailSender email,
    Attachments.IFileStorage storage, Tax.IGstPortalProvider gstPortal, Assistant.IAiProvider ai)
{
    public static readonly IReadOnlyDictionary<string, (string Permission, string Description)> ScopeSpecs = new Dictionary<string, (string, string)>
    {
        ["items.read"] = (Permissions.InventoryView, "Items: code, name, unit, type, HSN, GST rate (no prices)"),
        ["customers.read"] = (Permissions.CustomersView, "Customers: code, name, GSTIN, state (no contacts, no balances)"),
        ["suppliers.read"] = (Permissions.SuppliersView, "Suppliers: code, name, GSTIN, state (no contacts, no bank details)"),
        ["stock.read"] = (Permissions.InventoryView, "Stock on hand by item and warehouse (quantity only, no value)"),
    };

    public async Task<List<ApiKeyView>> ListAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var rows = await db.ApiKeys.AsNoTracking().Where(k => k.CompanyId == actor.CompanyId).OrderByDescending(k => k.CreatedAt).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        return rows.Select(k => View(k, now)).ToList();
    }

    public async Task<ApiKeyCreated> CreateAsync(Actor actor, ApiKeyInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        if (actor.BranchScope is not null)
            throw new ForbiddenException("API keys see the whole company; only a user without a branch limit can create them.");
        var name = PurchasingSupport.Clean(input.Name, 100) ?? throw new BusinessRuleException("validation", "Name the key after the system that will use it.");
        var scopes = (input.Scopes ?? []).Select(s => s.Trim()).Where(s => s.Length > 0).Distinct().Order(StringComparer.Ordinal).ToList();
        if (scopes.Count == 0) throw new BusinessRuleException("api_key.scopes", "Choose at least one scope.");
        foreach (var s in scopes)
        {
            if (!ScopeSpecs.TryGetValue(s, out var spec)) throw new BusinessRuleException("api_key.scopes", $"Unknown scope {s}.");
            if (!actor.Has(spec.Permission)) throw new ForbiddenException($"You cannot give the {s} scope: you do not have {spec.Permission} yourself.");
        }
        var now = DateTimeOffset.UtcNow;
        var today = CompanyClock.DateOf(now);
        if (input.ExpiresOn <= today) throw new BusinessRuleException("api_key.expiry", "The expiry date must be in the future.");
        if (input.ExpiresOn > today.AddYears(1)) throw new BusinessRuleException("api_key.expiry", "A key may last at most one year.");

        var prefix = Convert.ToHexString(RandomNumberGenerator.GetBytes(4)).ToLowerInvariant();
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var full = $"vk_{prefix}_{secret}";
        var key = new ApiKey
        {
            CompanyId = actor.CompanyId, Name = name, Prefix = prefix, KeyHash = Hash(full), Scopes = string.Join(',', scopes),
            ExpiresAt = CompanyClock.At(input.ExpiresOn, new TimeOnly(23, 59, 59)),
        };
        db.ApiKeys.Add(key);
        audit.Add(actor.CompanyId, "api_key.created", nameof(ApiKey), key.Id, new { name, prefix, scopes, key.ExpiresAt });
        await db.SaveChangesAsync(ct);
        return new ApiKeyCreated(View(key, now), full);
    }

    public async Task<ApiKeyView> RevokeAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.Id == id && k.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("API key not found.");
        if (key.RevokedAt is null)
        {
            key.RevokedAt = DateTimeOffset.UtcNow; key.RevokedBy = actor.UserId;
            audit.Add(actor.CompanyId, "api_key.revoked", nameof(ApiKey), key.Id, new { key.Name, key.Prefix });
            await db.SaveChangesAsync(ct);
        }
        return View(key, DateTimeOffset.UtcNow);
    }

    public async Task<IntegrationStatusView> StatusAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var now = DateTimeOffset.UtcNow;
        var active = await db.ApiKeys.CountAsync(k => k.CompanyId == actor.CompanyId && k.RevokedAt == null && k.ExpiresAt > now, ct);
        return new IntegrationStatusView(email.IsConfigured, email.Name, active, ScopeSpecs.ToDictionary(kv => kv.Key, kv => kv.Value.Description),
        [
            "Write access through API keys: not offered; keys are read-only.",
        ],
        storage.Name, storage.IsConfigured, gstPortal.Name, gstPortal.IsConfigured, ai.Name, ai.IsConfigured);
    }

    /// <summary>Checks a presented key. Returns null for anything that is not a live key with the scope; never says which part failed.</summary>
    public async Task<ApiKey?> AuthenticateAsync(string? presented, string scope, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(presented) || presented.Length > 200 || !presented.StartsWith("vk_", StringComparison.Ordinal)) return null;
        var parts = presented.Split('_', 3);
        if (parts.Length != 3 || parts[1].Length != 8) return null;
        var hash = Hash(presented);
        var key = await db.ApiKeys.FirstOrDefaultAsync(k => k.Prefix == parts[1] && k.KeyHash == hash, ct);
        if (key is null || !CryptographicOperations.FixedTimeEquals(key.KeyHash, hash)) return null;
        var now = DateTimeOffset.UtcNow;
        if (key.RevokedAt is not null || key.ExpiresAt <= now) return null;
        if (!key.Scopes.Split(',').Contains(scope, StringComparer.Ordinal)) return null;
        // Is the company still allowed to use it? A key never outlives a removed company.
        if (!await db.Companies.AnyAsync(c => c.Id == key.CompanyId, ct)) return null;
        await db.ApiKeys.Where(k => k.Id == key.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(k => k.LastUsedAt, now).SetProperty(k => k.UseCount, k => k.UseCount + 1), ct);
        return key;
    }

    public static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));



    private static ApiKeyView View(ApiKey k, DateTimeOffset now) =>
        new(k.Id, k.Name, k.Prefix, k.Scopes.Split(',', StringSplitOptions.RemoveEmptyEntries), k.CreatedAt, k.ExpiresAt, k.RevokedAt, k.LastUsedAt, k.UseCount,
            k.RevokedAt is not null ? "Revoked" : k.ExpiresAt <= now ? "Expired" : "Active");
}

// ───────────────────────────── Integration read API ─────────────────────────────

public record IntegrationItem(string Code, string Name, string Unit, string Type, string? Hsn, decimal GstRate, bool IsActive);
public record IntegrationParty(string Code, string Name, string? Gstin, string? StateCode, bool IsActive);
public record IntegrationStock(string ItemCode, string WarehouseCode, decimal Quantity);
public record IntegrationPage<T>(int Page, int PageSize, int Total, IReadOnlyList<T> Rows);

/// <summary>What an API key can read. Narrow, read-only shapes: no prices, values, balances, contacts or bank details.</summary>
public class IntegrationReadService(RajexDbContext db)
{
    public const int MaxPageSize = 500;

    public async Task<IntegrationPage<IntegrationItem>> ItemsAsync(Guid company, int page, int size, CancellationToken ct)
    {
        (page, size) = Paging(page, size);
        var q = from i in db.Items.AsNoTracking() where i.CompanyId == company
                join u in db.Units.AsNoTracking() on i.UnitId equals u.Id
                orderby i.Code
                select new { i.Code, i.Name, Unit = u.Code, i.Type, i.HsnCode, i.GstRate, i.IsActive };
        var total = await q.CountAsync(ct);
        var rows = await q.Skip((page - 1) * size).Take(size).ToListAsync(ct);
        return new(page, size, total, rows.Select(r => new IntegrationItem(r.Code, r.Name, r.Unit, r.Type.ToString(), r.HsnCode, r.GstRate, r.IsActive)).ToList());
    }

    public async Task<IntegrationPage<IntegrationParty>> CustomersAsync(Guid company, int page, int size, CancellationToken ct)
    {
        (page, size) = Paging(page, size);
        var q = db.Customers.AsNoTracking().Where(c => c.CompanyId == company).OrderBy(c => c.Code)
            .Select(c => new IntegrationParty(c.Code, c.Name, c.Gstin, c.StateCode, c.IsActive));
        return new(page, size, await q.CountAsync(ct), await q.Skip((page - 1) * size).Take(size).ToListAsync(ct));
    }

    public async Task<IntegrationPage<IntegrationParty>> SuppliersAsync(Guid company, int page, int size, CancellationToken ct)
    {
        (page, size) = Paging(page, size);
        var q = db.Suppliers.AsNoTracking().Where(c => c.CompanyId == company).OrderBy(c => c.Code)
            .Select(c => new IntegrationParty(c.Code, c.Name, c.Gstin, c.StateCode, c.IsActive));
        return new(page, size, await q.CountAsync(ct), await q.Skip((page - 1) * size).Take(size).ToListAsync(ct));
    }

    public async Task<IntegrationPage<IntegrationStock>> StockAsync(Guid company, int page, int size, CancellationToken ct)
    {
        (page, size) = Paging(page, size);
        var q = from b in db.StockBalances.AsNoTracking() where b.CompanyId == company && b.Quantity != 0
                join i in db.Items.AsNoTracking() on b.ItemId equals i.Id
                join w in db.Warehouses.AsNoTracking() on b.WarehouseId equals w.Id
                orderby i.Code, w.Code
                select new IntegrationStock(i.Code, w.Code, b.Quantity);
        return new(page, size, await q.CountAsync(ct), await q.Skip((page - 1) * size).Take(size).ToListAsync(ct));
    }

    private static (int, int) Paging(int page, int size) => (Math.Max(1, page), size <= 0 ? 100 : Math.Min(size, MaxPageSize));
}
