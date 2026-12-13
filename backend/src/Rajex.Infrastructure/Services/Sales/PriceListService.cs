using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record PriceListItemInput(Guid ItemId, [Range(0, 999999999)] decimal MinQuantity, [Range(0, 999999999)] decimal Rate, [Range(0, 100)] decimal DiscountPercent);
public record PriceListInput([Required, MaxLength(40)] string Code, [Required, MaxLength(120)] string Name, PriceListKind Kind,
    DateOnly? ValidFrom, DateOnly? ValidTo, bool IsDefault, bool IsActive, [MaxLength(500)] string? Notes,
    [Required] List<PriceListItemInput> Items);

public record PriceListItemView(Guid Id, Guid ItemId, string ItemCode, string ItemName, decimal MinQuantity, decimal Rate, decimal DiscountPercent);
public record PriceListView(Guid Id, string Code, string Name, PriceListKind Kind, DateOnly? ValidFrom, DateOnly? ValidTo,
    bool IsDefault, bool IsActive, string? Notes, IReadOnlyList<PriceListItemView> Items);

public record ResolvedPrice(Guid ItemId, decimal Rate, decimal DiscountPercent, Guid? PriceListId, string? PriceListName, string Source);

/// <summary>Tally-style named price lists with effective date ranges and quantity-tier pricing.</summary>
public class PriceListService(RajexDbContext db, AuditWriter audit)
{
    public async Task<List<PriceListView>> ListAsync(Actor actor, PriceListKind? kind, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.SalesView) && !actor.Has(Permissions.PurchaseView))
            actor.Require(Permissions.SalesView);
        var q = db.PriceLists.AsNoTracking().Include(p => p.Items).Where(p => p.CompanyId == actor.CompanyId);
        if (kind is { } k) q = q.Where(p => p.Kind == k);
        var list = await q.OrderBy(p => p.Kind).ThenBy(p => p.Code).ToListAsync(ct);
        return await ViewsAsync(actor.CompanyId, list, ct);
    }

    public async Task<PriceListView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.SalesView) && !actor.Has(Permissions.PurchaseView))
            actor.Require(Permissions.SalesView);
        var pl = await db.PriceLists.AsNoTracking().Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Price list not found.");
        return (await ViewsAsync(actor.CompanyId, [pl], ct))[0];
    }

    public async Task<PriceListView> SaveAsync(Actor actor, Guid? id, PriceListInput input, CancellationToken ct = default)
    {
        actor.Require(input.Kind == PriceListKind.Sales ? Permissions.CustomersManage : Permissions.SuppliersManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(code)) throw new BusinessRuleException("price_list.code", "Code is required.");
        if (input.ValidFrom is { } vf && input.ValidTo is { } vt && vt < vf)
            throw new BusinessRuleException("price_list.dates", "Valid-to date cannot be before valid-from date.");

        var itemIds = input.Items.Select(x => x.ItemId).Distinct().ToList();
        var validCount = await db.Items.CountAsync(i => i.CompanyId == actor.CompanyId && itemIds.Contains(i.Id), ct);
        if (validCount != itemIds.Count) throw new BusinessRuleException("price_list.item", "One or more items were not found.");
        var dup = input.Items.GroupBy(x => (x.ItemId, x.MinQuantity)).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) throw new BusinessRuleException("price_list.duplicate_tier", "Duplicate item + minimum quantity tier in the same price list.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await db.PriceLists.AnyAsync(p => p.CompanyId == actor.CompanyId && p.Code == code && p.Id != id, ct))
            throw new BusinessRuleException("price_list.duplicate_code", $"Price list code '{code}' already exists.");

        if (input.IsDefault)
        {
            var others = await db.PriceLists.Where(p => p.CompanyId == actor.CompanyId && p.Kind == input.Kind && p.IsDefault && p.Id != id).ToListAsync(ct);
            foreach (var o in others) o.IsDefault = false;
        }

        PriceList pl;
        if (id is null)
        {
            pl = new PriceList { CompanyId = actor.CompanyId };
            db.PriceLists.Add(pl);
        }
        else
        {
            pl = await db.PriceLists.Include(p => p.Items).FirstOrDefaultAsync(p => p.Id == id && p.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Price list not found.");
            db.PriceListItems.RemoveRange(pl.Items);
            await db.SaveChangesAsync(ct);
            pl.Items.Clear();
        }

        pl.Code = code;
        pl.Name = input.Name.Trim();
        pl.Kind = input.Kind;
        pl.ValidFrom = input.ValidFrom;
        pl.ValidTo = input.ValidTo;
        pl.IsDefault = input.IsDefault;
        pl.IsActive = input.IsActive;
        pl.Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim();
        foreach (var l in input.Items)
            pl.Items.Add(new PriceListItem { PriceListId = pl.Id, ItemId = l.ItemId, MinQuantity = l.MinQuantity, Rate = l.Rate, DiscountPercent = l.DiscountPercent });

        audit.Add(actor.CompanyId, id is null ? "price_list.created" : "price_list.updated", nameof(PriceList), pl.Id, new { pl.Code, pl.Kind, items = pl.Items.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync(actor.CompanyId, [pl], ct))[0];
    }

    public async Task AssignToCustomerAsync(Actor actor, Guid customerId, Guid? priceListId, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersManage);
        var c = await db.Customers.FirstOrDefaultAsync(x => x.Id == customerId && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found.");
        if (priceListId is { } pid && !await db.PriceLists.AnyAsync(p => p.Id == pid && p.CompanyId == actor.CompanyId && p.Kind == PriceListKind.Sales, ct))
            throw new BusinessRuleException("price_list.not_found", "Sales price list not found.");
        c.PriceListId = priceListId;
        audit.Add(actor.CompanyId, "customer.price_list_assigned", nameof(Customer), c.Id, new { priceListId });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Resolves the effective rate and discount for an item on a given date and quantity.</summary>
    public async Task<ResolvedPrice> ResolveAsync(Actor actor, Guid itemId, Guid? customerId, Guid? priceListId,
        decimal quantity, DateOnly date, PriceListKind kind = PriceListKind.Sales, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.SalesView) && !actor.Has(Permissions.PurchaseView))
            actor.Require(Permissions.SalesView);
        var item = await db.Items.AsNoTracking().FirstOrDefaultAsync(i => i.Id == itemId && i.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Item not found.");

        Guid? targetListId = priceListId;
        if (targetListId is null && kind == PriceListKind.Sales && customerId is { } cid)
            targetListId = await db.Customers.AsNoTracking().Where(c => c.Id == cid && c.CompanyId == actor.CompanyId).Select(c => c.PriceListId).FirstOrDefaultAsync(ct);

        PriceList? pl = null;
        if (targetListId is { } pid)
        {
            pl = await db.PriceLists.AsNoTracking().Include(p => p.Items)
                .FirstOrDefaultAsync(p => p.Id == pid && p.CompanyId == actor.CompanyId && p.Kind == kind && p.IsActive
                    && (p.ValidFrom == null || p.ValidFrom <= date) && (p.ValidTo == null || p.ValidTo >= date), ct);
        }
        pl ??= await db.PriceLists.AsNoTracking().Include(p => p.Items)
            .FirstOrDefaultAsync(p => p.CompanyId == actor.CompanyId && p.Kind == kind && p.IsDefault && p.IsActive
                && (p.ValidFrom == null || p.ValidFrom <= date) && (p.ValidTo == null || p.ValidTo >= date), ct);

        if (pl is not null)
        {
            var tier = pl.Items.Where(i => i.ItemId == itemId && i.MinQuantity <= quantity)
                .OrderByDescending(i => i.MinQuantity)
                .FirstOrDefault();
            if (tier is not null)
                return new(itemId, tier.Rate, tier.DiscountPercent, pl.Id, pl.Name, "PriceList");
        }

        var fallback = kind == PriceListKind.Sales ? (item.SalesRate ?? 0m) : (item.PurchaseRate ?? 0m);
        return new(itemId, fallback, 0m, null, null, "ItemMaster");
    }

    private async Task<List<PriceListView>> ViewsAsync(Guid companyId, IReadOnlyList<PriceList> list, CancellationToken ct)
    {
        var itemIds = list.SelectMany(p => p.Items).Select(i => i.ItemId).Distinct().ToList();
        var items = await db.Items.AsNoTracking().Where(i => i.CompanyId == companyId && itemIds.Contains(i.Id))
            .ToDictionaryAsync(i => i.Id, i => (i.Code, i.Name), ct);
        return list.Select(p => new PriceListView(p.Id, p.Code, p.Name, p.Kind, p.ValidFrom, p.ValidTo, p.IsDefault, p.IsActive, p.Notes,
            p.Items.OrderBy(x => items.GetValueOrDefault(x.ItemId).Code).ThenBy(x => x.MinQuantity)
                .Select(x =>
                {
                    var it = items.GetValueOrDefault(x.ItemId);
                    return new PriceListItemView(x.Id, x.ItemId, it.Code ?? "", it.Name ?? "", x.MinQuantity, x.Rate, x.DiscountPercent);
                }).ToList())).ToList();
    }
}
