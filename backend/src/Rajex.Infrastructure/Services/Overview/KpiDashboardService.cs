using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Domain.Reporting;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Overview;

/// <summary>One KPI on a dashboard. Key is "&lt;source&gt;.&lt;overview key&gt;", for example "sales.revenue".</summary>
public record KpiTile(string Key, string Source, string SourceLabel, Kpi Kpi);
public record KpiCatalogueEntry(string Key, string Source, string SourceLabel, string Label, string Unit);
public record KpiBoardView(OverviewPeriod Period, IReadOnlyList<KpiTile> Tiles, bool IsDefault);
public record KpiBoardInput([Required, MaxLength(KpiDashboardService.MaxKeys)] List<string> Keys);

/// <summary>
/// 1.12 KPI dashboards: each person picks KPIs from the module overviews they are allowed to open. The figures are not stored; they are
/// worked out on opening by the overview calculations themselves, so a KPI here always equals the same KPI on its module overview. A KPI
/// from an overview the person may no longer open (role changed, module switched off) is left out of the board, never shown.
/// </summary>
public class KpiDashboardService(RajexDbContext db, FinanceOverviewService finance, ProcurementOverviewService procurement,
    InventoryOverviewService inventory, SalesOverviewService sales, ProductionOverviewService production, HrOverviewService hr,
    CrmOverviewService crm, AuditWriter audit)
{
    public const int MaxKeys = 24;
    private const int DefaultPerSource = 2;

    private sealed record Source(string Name, string Label, Func<Actor, string?, CancellationToken, Task<(OverviewPeriod, IReadOnlyList<Kpi>)>> Load);

    private IReadOnlyList<Source> All =>
    [
        new("finance", "Finance", async (a, m, ct) => { var o = await finance.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("procurement", "Procurement", async (a, m, ct) => { var o = await procurement.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("inventory", "Inventory", async (a, m, ct) => { var o = await inventory.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("sales", "Sales", async (a, m, ct) => { var o = await sales.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("production", "Production", async (a, m, ct) => { var o = await production.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("hr", "HR", async (a, m, ct) => { var o = await hr.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
        new("crm", "CRM", async (a, m, ct) => { var o = await crm.GetAsync(a, m, ct); return (o.Period, o.Kpis); }),
    ];

    /// <summary>The overviews this person may open: the same permission each overview checks, and the production module switched on.</summary>
    private async Task<IReadOnlyList<Source>> VisibleAsync(Actor actor, CancellationToken ct)
    {
        var disabled = ModuleSwitches.Parse(await db.Companies.AsNoTracking().Where(c => c.Id == actor.CompanyId).Select(c => c.DisabledModules).FirstAsync(ct));
        return All.Where(s => s.Name switch
        {
            "finance" => actor.Has(Permissions.ReportsView),
            "procurement" => actor.Has(Permissions.PurchaseView),
            "inventory" => actor.Has(Permissions.InventoryView),
            "sales" => actor.Has(Permissions.SalesView),
            "production" => actor.Has(Permissions.InventoryView) && !disabled.Contains("PP"),
            "hr" => actor.Has(Permissions.HrView),
            "crm" => actor.Has(Permissions.SalesView) && !disabled.Contains("CRM"),
            _ => false,
        }).ToList();
    }

    public async Task<IReadOnlyList<KpiCatalogueEntry>> CatalogueAsync(Actor actor, CancellationToken ct = default)
    {
        var list = new List<KpiCatalogueEntry>();
        foreach (var s in await VisibleAsync(actor, ct))
        {
            var (_, kpis) = await s.Load(actor, null, ct);
            list.AddRange(kpis.Select(k => new KpiCatalogueEntry($"{s.Name}.{k.Key}", s.Name, s.Label, k.Label, k.Unit)));
        }
        return list;
    }

    public async Task<KpiBoardView> GetAsync(Actor actor, string? month, CancellationToken ct = default)
    {
        var period = OverviewSupport.Period(month, DateOnly.FromDateTime(DateTime.UtcNow));
        var visible = await VisibleAsync(actor, ct);
        var saved = await db.KpiBoards.AsNoTracking().Where(b => b.CompanyId == actor.CompanyId && b.UserId == actor.UserId).Select(b => b.Keys).FirstOrDefaultAsync(ct);
        var tiles = new List<KpiTile>();
        if (saved is { Count: > 0 })
        {
            var wanted = saved.Select(k => k.Split('.', 2)[0]).ToHashSet();
            var bySource = new Dictionary<string, (Source S, IReadOnlyList<Kpi> Kpis)>();
            foreach (var s in visible.Where(s => wanted.Contains(s.Name)))
                bySource[s.Name] = (s, (await s.Load(actor, month, ct)).Item2);
            foreach (var key in saved)
            {
                var parts = key.Split('.', 2);
                if (parts.Length != 2 || !bySource.TryGetValue(parts[0], out var src)) continue;
                if (src.Kpis.FirstOrDefault(k => k.Key == parts[1]) is { } kpi) tiles.Add(new KpiTile(key, src.S.Name, src.S.Label, kpi));
            }
            return new KpiBoardView(period, tiles, false);
        }
        foreach (var s in visible)
        {
            var (_, kpis) = await s.Load(actor, month, ct);
            tiles.AddRange(kpis.Take(DefaultPerSource).Select(k => new KpiTile($"{s.Name}.{k.Key}", s.Name, s.Label, k)));
        }
        return new KpiBoardView(period, tiles, true);
    }

    /// <summary>Saves the person's KPI choice and order. An empty list goes back to the default board.</summary>
    public async Task<KpiBoardView> SaveAsync(Actor actor, KpiBoardInput input, CancellationToken ct = default)
    {
        var keys = (input.Keys ?? []).Select(k => k?.Trim() ?? "").ToList();
        if (keys.Count > MaxKeys) throw new BusinessRuleException("kpi_board.too_many", $"Choose at most {MaxKeys} KPIs.");
        if (keys.Distinct(StringComparer.Ordinal).Count() != keys.Count) throw new BusinessRuleException("kpi_board.duplicate", "Each KPI can be on the board once.");
        if (keys.Count > 0)
        {
            var allowed = (await CatalogueAsync(actor, ct)).Select(e => e.Key).ToHashSet(StringComparer.Ordinal);
            if (keys.FirstOrDefault(k => !allowed.Contains(k)) is { } bad)
                throw new BusinessRuleException("kpi_board.unknown", $"\"{PurchasingSupport.Clean(bad, 60)}\" is not a KPI you can see.");
        }
        var board = await db.KpiBoards.FirstOrDefaultAsync(b => b.CompanyId == actor.CompanyId && b.UserId == actor.UserId, ct);
        if (keys.Count == 0)
        {
            if (board is not null) db.KpiBoards.Remove(board);
        }
        else if (board is null)
            db.KpiBoards.Add(board = new KpiBoard { CompanyId = actor.CompanyId, UserId = actor.UserId, Keys = keys });
        else
        {
            board.Keys = keys; board.UpdatedAt = DateTimeOffset.UtcNow; board.UpdatedBy = actor.UserId;
        }
        audit.Add(actor.CompanyId, "kpi_board.saved", nameof(KpiBoard), board?.Id ?? Guid.Empty, new { Count = keys.Count });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            // Two saves at once from the same person: the other one created the board first; write these keys over it.
            db.ChangeTracker.Clear();
            var existing = await db.KpiBoards.FirstAsync(b => b.CompanyId == actor.CompanyId && b.UserId == actor.UserId, ct);
            existing.Keys = keys; existing.UpdatedAt = DateTimeOffset.UtcNow; existing.UpdatedBy = actor.UserId;
            await db.SaveChangesAsync(ct);
        }
        return await GetAsync(actor, null, ct);
    }
}
