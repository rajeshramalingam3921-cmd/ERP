using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Inventory;

public record UnitInput([Required, MaxLength(20)] string Code, [Required, MaxLength(100)] string Name, bool AllowsFraction, bool IsActive = true);
public record CategoryInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, bool IsActive = true);
public record WarehouseInput(Guid BranchId, [Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, [MaxLength(1000)] string? Address, bool IsActive = true);
public record ItemInput([Required, MaxLength(40)] string Code, [MaxLength(50)] string? Barcode, [Required, MaxLength(200)] string Name, [MaxLength(1000)] string? Description,
    Guid? CategoryId, Guid UnitId, ItemType Type, [MaxLength(10)] string? HsnCode, decimal GstRate, decimal? SalesRate, decimal? PurchaseRate,
    bool TrackBatch, bool TrackExpiry, decimal ReorderLevel, decimal ReorderQuantity, Guid? InventoryAccountId, Guid? CogsAccountId,
    Guid? IncomeAccountId, Guid? ExpenseAccountId, bool IsActive = true, bool TrackSerial = false, List<ItemUnitInput>? AlternateUnits = null,
    bool InspectionRequired = false);
/// <summary>One <c>UnitId</c> = <c>Factor</c> stock units, e.g. BOX = 12 when the item is stocked in NOS.</summary>
public record ItemUnitInput(Guid UnitId, decimal Factor);
public record ItemUnitView(Guid UnitId, string UnitCode, decimal Factor, bool AllowsFraction);

public record UnitView(Guid Id, string Code, string Name, bool AllowsFraction, bool IsActive);
public record CategoryView(Guid Id, string Code, string Name, bool IsActive);
public record WarehouseView(Guid Id, Guid BranchId, string BranchCode, string Code, string Name, string? Address, bool IsActive);
public record ItemView(Guid Id, string Code, string? Barcode, string Name, string? Description, Guid? CategoryId, string? CategoryName, Guid UnitId,
    string UnitCode, bool AllowsFraction, ItemType Type, string? HsnCode, decimal GstRate, decimal? SalesRate, decimal? PurchaseRate, bool TrackBatch,
    bool TrackExpiry, decimal ReorderLevel, decimal ReorderQuantity, Guid? InventoryAccountId, Guid? CogsAccountId, Guid? IncomeAccountId,
    Guid? ExpenseAccountId, bool IsActive, decimal OnHand, decimal StockValue, bool HasMovements, bool TrackSerial = false,
    IReadOnlyList<ItemUnitView>? AlternateUnits = null, bool InspectionRequired = false, decimal QualityQuantity = 0, decimal BlockedQuantity = 0);

/// <summary>Item, unit, category and warehouse masters.</summary>
public class ItemService(RajexDbContext db, PurchasingSupport purchasing, AuditWriter audit)
{
    /// <summary>Item lists are needed by anyone who raises purchase, sales or stock documents.</summary>
    private static void RequireLookup(Actor actor)
    {
        if (!actor.Has(Permissions.InventoryView) && !actor.Has(Permissions.PurchaseView) && !actor.Has(Permissions.SalesView))
            throw new ForbiddenException($"Missing permission '{Permissions.InventoryView}'.");
    }

    // ------------------------------------------------------------------ units

    public async Task<List<UnitView>> UnitsAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        return await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId).OrderBy(u => u.Code)
            .Select(u => new UnitView(u.Id, u.Code, u.Name, u.AllowsFraction, u.IsActive)).ToListAsync(ct);
    }

    public async Task<UnitView> SaveUnitAsync(Actor actor, Guid? id, UnitInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var code = Code(input.Code, 20, "unit");
        var u = id is { } x ? await db.Units.FirstOrDefaultAsync(v => v.Id == x && v.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Unit not found.")
            : db.Units.Add(new Unit { CompanyId = actor.CompanyId }).Entity;
        if (await db.Units.AnyAsync(v => v.CompanyId == actor.CompanyId && v.Code == code && v.Id != u.Id, ct))
            throw new ConflictException("unit.duplicate", $"Unit {code} already exists.");
        if (id is not null && (u.Code != code || u.AllowsFraction != input.AllowsFraction) && await db.Items.AnyAsync(i => i.UnitId == u.Id, ct))
            throw new BusinessRuleException("unit.in_use", "The code and fraction setting of a unit cannot change once items use it.");
        u.Code = code; u.Name = Required(input.Name, 100, "Name"); u.AllowsFraction = input.AllowsFraction; u.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "unit.created" : "unit.updated", nameof(Unit), u.Id, new { u.Code, u.AllowsFraction });
        await db.SaveChangesAsync(ct);
        return new UnitView(u.Id, u.Code, u.Name, u.AllowsFraction, u.IsActive);
    }

    // ------------------------------------------------------------------ categories

    public async Task<List<CategoryView>> CategoriesAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        return await db.ItemCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code)
            .Select(c => new CategoryView(c.Id, c.Code, c.Name, c.IsActive)).ToListAsync(ct);
    }

    public async Task<CategoryView> SaveCategoryAsync(Actor actor, Guid? id, CategoryInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var code = Code(input.Code, 20, "category");
        var c = id is { } x ? await db.ItemCategories.FirstOrDefaultAsync(v => v.Id == x && v.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Category not found.")
            : db.ItemCategories.Add(new ItemCategory { CompanyId = actor.CompanyId }).Entity;
        if (await db.ItemCategories.AnyAsync(v => v.CompanyId == actor.CompanyId && v.Code == code && v.Id != c.Id, ct))
            throw new ConflictException("category.duplicate", $"Category {code} already exists.");
        c.Code = code; c.Name = Required(input.Name, 200, "Name"); c.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "item_category.created" : "item_category.updated", nameof(ItemCategory), c.Id, new { c.Code });
        await db.SaveChangesAsync(ct);
        return new CategoryView(c.Id, c.Code, c.Name, c.IsActive);
    }

    // ------------------------------------------------------------------ warehouses

    public async Task<List<WarehouseView>> WarehousesAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var q = from w in db.Warehouses.AsNoTracking()
                join b in db.Branches.AsNoTracking() on w.BranchId equals b.Id
                where w.CompanyId == actor.CompanyId
                orderby w.Code
                select new WarehouseView(w.Id, w.BranchId, b.Code, w.Code, w.Name, w.Address, w.IsActive);
        var list = await q.ToListAsync(ct);
        return actor.BranchScope is { } scope ? list.Where(w => scope.Contains(w.BranchId)).ToList() : list;
    }

    public async Task<WarehouseView> SaveWarehouseAsync(Actor actor, Guid? id, WarehouseInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var branch = await purchasing.BranchAsync(actor, input.BranchId, ct);
        var code = Code(input.Code, 20, "warehouse");
        var w = id is { } x ? await db.Warehouses.FirstOrDefaultAsync(v => v.Id == x && v.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Warehouse not found.")
            : db.Warehouses.Add(new Warehouse { CompanyId = actor.CompanyId, BranchId = branch.Id }).Entity;
        if (id is not null) actor.RequireBranch(w.BranchId);
        if (await db.Warehouses.AnyAsync(v => v.CompanyId == actor.CompanyId && v.Code == code && v.Id != w.Id, ct))
            throw new ConflictException("warehouse.duplicate", $"Warehouse {code} already exists.");
        if (id is not null && w.BranchId != branch.Id && await db.StockMovements.AnyAsync(m => m.WarehouseId == w.Id, ct))
            throw new BusinessRuleException("warehouse.in_use", "A warehouse that has held stock cannot move to another branch.");
        if (id is not null && !input.IsActive && w.IsActive && await db.StockBalances.AnyAsync(b => b.WarehouseId == w.Id && b.Quantity != 0, ct))
            throw new BusinessRuleException("warehouse.has_stock", "Transfer or adjust out the stock before deactivating this warehouse.");
        w.BranchId = branch.Id; w.Code = code; w.Name = Required(input.Name, 200, "Name"); w.Address = PurchasingSupport.Clean(input.Address, 1000); w.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "warehouse.created" : "warehouse.updated", nameof(Warehouse), w.Id, new { w.Code, branch = branch.Code, w.IsActive });
        await db.SaveChangesAsync(ct);
        return new WarehouseView(w.Id, w.BranchId, branch.Code, w.Code, w.Name, w.Address, w.IsActive);
    }

    // ------------------------------------------------------------------ items

    public async Task<Paged<ItemView>> ListAsync(Actor actor, string? search, ItemType? type, Guid? categoryId, bool? activeOnly, PageRequest page, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var q = db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var s = search.Trim().ToLower();
            q = q.Where(i => i.Code.ToLower().Contains(s) || i.Name.ToLower().Contains(s) || (i.Barcode != null && i.Barcode == search.Trim()));
        }
        if (type is { } t) q = q.Where(i => i.Type == t);
        if (categoryId is { } c) q = q.Where(i => i.CategoryId == c);
        if (activeOnly == true) q = q.Where(i => i.IsActive);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(i => i.Code).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<ItemView>(await ViewsAsync(actor, items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<ItemView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var i = await db.Items.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Item not found.");
        return (await ViewsAsync(actor, [i], ct))[0];
    }

    public async Task<ItemView> SaveAsync(Actor actor, Guid? id, ItemInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.ItemsManage);
        var item = id is { } x ? await db.Items.FirstOrDefaultAsync(v => v.Id == x && v.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Item not found.")
            : db.Items.Add(new Item { CompanyId = actor.CompanyId }).Entity;
        var code = Code(input.Code, 40, "item");
        if (await db.Items.AnyAsync(v => v.CompanyId == actor.CompanyId && v.Code == code && v.Id != item.Id, ct))
            throw new ConflictException("item.duplicate", $"An item with SKU {code} already exists.");
        var barcode = PurchasingSupport.Clean(input.Barcode, 50);
        if (barcode is not null && await db.Items.AnyAsync(v => v.CompanyId == actor.CompanyId && v.Barcode == barcode && v.Id != item.Id, ct))
            throw new ConflictException("item.duplicate_barcode", $"Barcode {barcode} is already used by another item.");
        if (!Enum.IsDefined(input.Type)) throw new BusinessRuleException("item.type", "Unknown item type.");
        var unit = await db.Units.AsNoTracking().FirstOrDefaultAsync(u => u.Id == input.UnitId && u.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("item.unit", "Unit not found.");
        if (!unit.IsActive && unit.Id != item.UnitId) throw new BusinessRuleException("item.unit", $"Unit {unit.Code} is inactive.");
        if (input.CategoryId is { } cid && !await db.ItemCategories.AnyAsync(c => c.Id == cid && c.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("item.category", "Category not found.");
        var hsn = PurchasingSupport.Clean(input.HsnCode, 10);
        if (hsn is not null && (hsn.Length is < 4 or > 8 || !hsn.All(char.IsDigit))) throw new BusinessRuleException("item.hsn", "HSN/SAC code must be 4 to 8 digits.");
        if (!PurchaseRules.StandardGstRates.Contains(input.GstRate) && (input.GstRate < 0 || input.GstRate > 100 || decimal.Round(input.GstRate, 2) != input.GstRate))
            throw new BusinessRuleException("gst.rate", "GST rate must be between 0 and 100.");
        if (input.SalesRate < 0 || input.PurchaseRate < 0) throw new BusinessRuleException("item.rate", "Rates cannot be negative.");
        if (input.ReorderLevel < 0 || input.ReorderQuantity < 0) throw new BusinessRuleException("item.reorder", "Reorder level and quantity cannot be negative.");
        if (input.TrackExpiry && !input.TrackBatch) throw new BusinessRuleException("item.expiry", "Expiry dates are tracked per batch; turn on batch tracking too.");
        if (input.TrackSerial)
        {
            if (input.Type != ItemType.Stock) throw new BusinessRuleException("item.serial", "Only stock items can be serial-tracked.");
            if (input.TrackBatch) throw new BusinessRuleException("item.serial", "An item is tracked either by batch or by serial number, not both.");
            if (unit.AllowsFraction) throw new BusinessRuleException("item.serial", $"Serial-tracked items need a whole-number stock unit; {unit.Code} allows fractions.");
        }
        var altUnits = await AlternateUnitsAsync(actor.CompanyId, unit, input.AlternateUnits, ct);

        var stock = input.Type == ItemType.Stock;
        Guid? inventoryAcc = null, cogsAcc = null, expenseAcc = null;
        if (stock)
        {
            inventoryAcc = input.InventoryAccountId ?? await FirstLedgerAsync(actor.CompanyId, AccountSubtype.Inventory, ct);
            cogsAcc = input.CogsAccountId ?? await FirstLedgerAsync(actor.CompanyId, AccountSubtype.CostOfGoodsSold, ct);
            await CheckAccountAsync(actor.CompanyId, inventoryAcc, a => a.Subtype == AccountSubtype.Inventory, "Inventory account must be an active inventory ledger.", ct);
            await CheckAccountAsync(actor.CompanyId, cogsAcc, a => a.Type == AccountType.Expense && a.Subtype is AccountSubtype.CostOfGoodsSold or AccountSubtype.None,
                "Cost of goods sold account must be an active expense ledger.", ct);
        }
        else
        {
            if (input.TrackBatch || input.ReorderLevel > 0 || input.ReorderQuantity > 0)
                throw new BusinessRuleException("item.service", "Service items hold no stock: batch tracking and reorder levels do not apply.");
            expenseAcc = input.ExpenseAccountId;
            if (expenseAcc is not null) await purchasing.PurchaseAccountsAsync(actor.CompanyId, [expenseAcc.Value], ct);
        }
        if (input.IncomeAccountId is { } inc)
            await CheckAccountAsync(actor.CompanyId, inc, a => a.Type == AccountType.Income, "Income account must be an active income ledger.", ct);

        if (id is not null && (item.Type != input.Type || item.UnitId != unit.Id || item.TrackBatch != input.TrackBatch || item.TrackSerial != input.TrackSerial
                || item.InventoryAccountId != inventoryAcc)
            && await db.StockMovements.AnyAsync(m => m.ItemId == item.Id, ct))
            throw new BusinessRuleException("item.locked", "Type, unit, batch/serial tracking and inventory account cannot change once the item has stock movements.");
        if (id is not null && !input.IsActive && item.IsActive && await db.StockBalances.AnyAsync(b => b.ItemId == item.Id && b.Quantity != 0, ct))
            throw new BusinessRuleException("item.has_stock", "Issue or adjust out the remaining stock before deactivating this item.");

        item.Code = code; item.Barcode = barcode; item.Name = Required(input.Name, 200, "Name"); item.Description = PurchasingSupport.Clean(input.Description, 1000);
        item.CategoryId = input.CategoryId; item.UnitId = unit.Id; item.Type = input.Type; item.HsnCode = hsn; item.GstRate = input.GstRate;
        item.SalesRate = input.SalesRate; item.PurchaseRate = input.PurchaseRate; item.TrackBatch = stock && input.TrackBatch; item.TrackExpiry = stock && input.TrackExpiry;
        item.TrackSerial = stock && input.TrackSerial;
        item.InspectionRequired = stock && input.InspectionRequired;
        item.ReorderLevel = stock ? input.ReorderLevel : 0; item.ReorderQuantity = stock ? input.ReorderQuantity : 0;
        item.InventoryAccountId = inventoryAcc; item.CogsAccountId = cogsAcc; item.IncomeAccountId = input.IncomeAccountId; item.ExpenseAccountId = expenseAcc;
        item.IsActive = input.IsActive;
        if (altUnits is not null)
        {
            db.ItemUnits.RemoveRange(await db.ItemUnits.Where(x => x.ItemId == item.Id).ToListAsync(ct));
            foreach (var (uid, factor) in altUnits) db.ItemUnits.Add(new ItemUnit { CompanyId = actor.CompanyId, ItemId = item.Id, UnitId = uid, Factor = factor });
        }
        audit.Add(actor.CompanyId, id is null ? "item.created" : "item.updated", nameof(Item), item.Id,
            new { item.Code, item.Type, item.TrackBatch, item.TrackSerial, item.InspectionRequired, item.IsActive, alternateUnits = altUnits?.Select(a => new { a.UnitId, a.Factor }) });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex)) { throw new ConflictException("item.duplicate", $"An item with SKU {code} or that barcode already exists."); }
        return (await ViewsAsync(actor, [item], ct))[0];
    }

    /// <summary>Validates the alternate units of an item (null = leave them unchanged).</summary>
    private async Task<List<(Guid UnitId, decimal Factor)>?> AlternateUnitsAsync(Guid companyId, Unit stockUnit, List<ItemUnitInput>? input, CancellationToken ct)
    {
        if (input is null) return null;
        if (input.Count > 20) throw new BusinessRuleException("item.unit_factor", "An item can have at most 20 alternate units.");
        var ids = input.Select(x => x.UnitId).ToList();
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == companyId && ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var result = new List<(Guid, decimal)>();
        foreach (var a in input)
        {
            if (!units.TryGetValue(a.UnitId, out var u)) throw new BusinessRuleException("item.unit", "Alternate unit not found.");
            if (u.Id == stockUnit.Id) throw new BusinessRuleException("item.unit", $"{u.Code} is the stock unit; alternate units must be different.");
            if (result.Any(r => r.Item1 == u.Id)) throw new BusinessRuleException("item.unit", $"{u.Code} is listed twice.");
            InventoryRules.ValidateFactor(a.Factor, u.Code);
            result.Add((u.Id, a.Factor));
        }
        return result;
    }

    private async Task<Guid> FirstLedgerAsync(Guid companyId, AccountSubtype subtype, CancellationToken ct) =>
        await db.Accounts.Where(a => a.CompanyId == companyId && a.Subtype == subtype && !a.IsGroup && a.IsActive).OrderBy(a => a.Code).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct)
        ?? throw new BusinessRuleException("item.account", $"No active {subtype} ledger exists; choose the account explicitly.");

    private async Task CheckAccountAsync(Guid companyId, Guid? id, Func<Account, bool> ok, string message, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == companyId, ct);
        if (a is null || a.IsGroup || !a.IsActive || !ok(a)) throw new BusinessRuleException("item.account", message);
    }

    private async Task<List<ItemView>> ViewsAsync(Actor actor, IReadOnlyList<Item> items, CancellationToken ct)
    {
        var ids = items.Select(i => i.Id).ToList();
        var unitIds = items.Select(i => i.UnitId).Distinct().ToList();
        var units = await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, ct);
        var cats = await db.ItemCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        var balQ = db.StockBalances.AsNoTracking().Where(b => ids.Contains(b.ItemId));
        if (actor.BranchScope is { } scope) balQ = balQ.Where(b => db.Warehouses.Any(w => w.Id == b.WarehouseId && scope.Contains(w.BranchId)));
        var bal = await balQ.GroupBy(b => b.ItemId).Select(g => new { g.Key, Q = g.Sum(b => b.Quantity), V = g.Sum(b => b.Value),
            QQ = g.Sum(b => b.QualityQuantity), BQ = g.Sum(b => b.BlockedQuantity) }).ToDictionaryAsync(x => x.Key, ct);
        var moved = await db.StockMovements.AsNoTracking().Where(m => ids.Contains(m.ItemId)).Select(m => m.ItemId).Distinct().ToListAsync(ct);
        var alts = (await (from a in db.ItemUnits.AsNoTracking() join u in db.Units.AsNoTracking() on a.UnitId equals u.Id
                           where ids.Contains(a.ItemId) select new { a.ItemId, View = new ItemUnitView(u.Id, u.Code, a.Factor, u.AllowsFraction) }).ToListAsync(ct))
            .GroupBy(x => x.ItemId).ToDictionary(g => g.Key, g => g.Select(x => x.View).OrderBy(x => x.UnitCode).ToList());
        return items.Select(i => new ItemView(i.Id, i.Code, i.Barcode, i.Name, i.Description, i.CategoryId, i.CategoryId is { } c ? cats.GetValueOrDefault(c) : null,
            i.UnitId, units[i.UnitId].Code, units[i.UnitId].AllowsFraction, i.Type, i.HsnCode, i.GstRate, i.SalesRate, i.PurchaseRate, i.TrackBatch, i.TrackExpiry,
            i.ReorderLevel, i.ReorderQuantity, i.InventoryAccountId, i.CogsAccountId, i.IncomeAccountId, i.ExpenseAccountId, i.IsActive,
            bal.TryGetValue(i.Id, out var b) ? b.Q : 0, bal.TryGetValue(i.Id, out var b2) ? b2.V : 0, moved.Contains(i.Id), i.TrackSerial,
            alts.GetValueOrDefault(i.Id) ?? [], i.InspectionRequired, bal.TryGetValue(i.Id, out var b3) ? b3.QQ : 0, bal.TryGetValue(i.Id, out var b4) ? b4.BQ : 0)).ToList();
    }

    private static string Code(string? s, int max, string what)
    {
        var c = s?.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(c) || c.Length > max || !c.All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '/' or '.'))
            throw new BusinessRuleException($"{what}.code", $"The {what} code is required: up to {max} letters, digits, '-', '_', '/' or '.'.");
        return c;
    }

    private static string Required(string? s, int max, string field) =>
        PurchasingSupport.Clean(s, max) ?? throw new BusinessRuleException("field.required", $"{field} is required.");
}
