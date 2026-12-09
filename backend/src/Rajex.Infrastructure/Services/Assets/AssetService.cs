using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Assets;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Assets;

public record TaxRateInput(DateOnly EffectiveFrom, decimal Rate);
public record AssetCategoryInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, Guid AssetAccountId,
    Guid AccumulatedDepreciationAccountId, Guid DepreciationExpenseAccountId, Guid DisposalGainAccountId, Guid DisposalLossAccountId,
    DepreciationMethod DefaultMethod, int? DefaultUsefulLifeMonths, decimal? DefaultWdvRate, decimal DefaultResidualPercent,
    int? TaxHalfRateDaysThreshold, decimal TaxOpeningWdv, DateOnly? TaxOpeningYearStart, IReadOnlyList<TaxRateInput>? TaxRates, bool IsActive = true);
public record AssetCategoryView(Guid Id, string Code, string Name, Guid AssetAccountId, Guid AccumulatedDepreciationAccountId, Guid DepreciationExpenseAccountId,
    Guid DisposalGainAccountId, Guid DisposalLossAccountId, DepreciationMethod DefaultMethod, int? DefaultUsefulLifeMonths, decimal? DefaultWdvRate,
    decimal DefaultResidualPercent, int? TaxHalfRateDaysThreshold, decimal TaxOpeningWdv, DateOnly? TaxOpeningYearStart, IReadOnlyList<TaxRateInput> TaxRates,
    bool IsActive);

/// <summary>Depreciation settings left null take the category's defaults.</summary>
public record AssetInput(Guid BranchId, Guid CategoryId, [Required, MaxLength(30)] string Code, [Required, MaxLength(200)] string Name,
    [MaxLength(1000)] string? Description, [MaxLength(100)] string? SerialNumber, [MaxLength(200)] string? Location, Guid? CustodianId, Guid? SupplierId,
    DateOnly? AcquisitionDate, DepreciationMethod? Method, int? UsefulLifeMonths, decimal? WdvRate);
public record AssetView(Guid Id, Guid BranchId, string BranchName, Guid CategoryId, string CategoryCode, string Code, string Name, string? Description,
    string? SerialNumber, string? Location, Guid? CustodianId, string? CustodianName, Guid? SupplierId, DateOnly? AcquisitionDate, DateOnly? CapitalisationDate,
    decimal Cost, decimal AccumulatedDepreciation, decimal NetBookValue, decimal ResidualValue, DepreciationMethod Method, int? UsefulLifeMonths,
    decimal? WdvRate, DateOnly? DepreciatedTo, int MonthsDepreciated, AssetStatus Status, DateOnly? DisposalDate, Guid? PendingTransactionId,
    DateTimeOffset CreatedAt);

public record AssetTransactionInput(AssetTransactionType Type, DateOnly Date, decimal Amount, Guid? CreditAccountId, Guid? ProceedsAccountId,
    Guid? ExpenseAccountId, Guid? ClearingAccountId, PartyType? PartyType, Guid? PartyId, decimal OpeningAccumulated, DateOnly? OpeningDepreciatedTo,
    Guid? ToBranchId, [MaxLength(200)] string? ToLocation, Guid? ToCustodianId, bool ClearCustodian, DepreciationMethod? Method, int? UsefulLifeMonths,
    decimal? WdvRate, decimal? ResidualValue, [MaxLength(500)] string? Notes);
public record AssetTransactionView(Guid Id, Guid AssetId, string AssetCode, string AssetName, AssetTransactionType Type, AssetTransactionStatus Status,
    DateOnly Date, decimal Amount, Guid? CreditAccountId, Guid? ProceedsAccountId, Guid? ExpenseAccountId, Guid? ClearingAccountId, PartyType? PartyType,
    Guid? PartyId, decimal OpeningAccumulated, DateOnly? OpeningDepreciatedTo, Guid? ToBranchId, string? ToLocation, Guid? ToCustodianId, bool ClearCustodian,
    DepreciationMethod? Method, int? UsefulLifeMonths, decimal? WdvRate, decimal? ResidualValue, string? Notes, decimal DepreciationCharged, decimal GainLoss,
    IReadOnlyList<Guid> JournalIds, string? DecisionNote, Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? DecidedBy, DateTimeOffset? DecidedAt);
public record AssetDecisionInput([MaxLength(500)] string? Note);
public record AssetBookEntryView(DateOnly Date, AssetBookEntryKind Kind, decimal CostChange, decimal DepreciationChange, decimal ImpairmentChange,
    string SourceType, Guid SourceId);

/// <summary>
/// Asset categories, the asset master and asset transactions. A transaction is requested with assets.manage and posted when a different
/// user with assets.approve approves it; posting writes the journal(s) and the asset's book entries. Branch-restricted users reach only
/// their branches' assets.
/// </summary>
public class AssetService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    public const string TransactionSource = "AssetTransaction";
    private static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);
    private static bool Money(decimal v) => v > 0 && decimal.Round(v, 2) == v && v <= JournalRules.MaxLineAmount;
    private static DateOnly MonthOf(DateOnly d) => new(d.Year, d.Month, 1);

    // ------------------------------------------------------------------ categories

    public async Task<List<AssetCategoryView>> CategoriesAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        return (await db.AssetCategories.AsNoTracking().Include(c => c.TaxRates).Where(c => c.CompanyId == actor.CompanyId).OrderBy(c => c.Code).ToListAsync(ct))
            .Select(CategoryView).ToList();
    }

    private static AssetCategoryView CategoryView(AssetCategory c) => new(c.Id, c.Code, c.Name, c.AssetAccountId, c.AccumulatedDepreciationAccountId,
        c.DepreciationExpenseAccountId, c.DisposalGainAccountId, c.DisposalLossAccountId, c.DefaultMethod, c.DefaultUsefulLifeMonths, c.DefaultWdvRate,
        c.DefaultResidualPercent, c.TaxHalfRateDaysThreshold, c.TaxOpeningWdv, c.TaxOpeningYearStart,
        c.TaxRates.OrderBy(r => r.EffectiveFrom).Select(r => new TaxRateInput(r.EffectiveFrom, r.Rate)).ToList(), c.IsActive);

    public async Task<AssetCategoryView> SaveCategoryAsync(Actor actor, Guid? id, AssetCategoryInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        var code = Clean(input.Code, 20)?.ToUpperInvariant() ?? throw new BusinessRuleException("asset_category.required", "Code is required.");
        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("asset_category.required", "Name is required.");
        await LedgerAsync(actor, input.AssetAccountId, AccountType.Asset, "asset_category.asset_account", "asset", ct);
        await LedgerAsync(actor, input.AccumulatedDepreciationAccountId, AccountType.Asset, "asset_category.accumulated_account", "accumulated depreciation", ct);
        if (input.AssetAccountId == input.AccumulatedDepreciationAccountId)
            throw new BusinessRuleException("asset_category.accumulated_account", "Accumulated depreciation needs its own ledger, separate from the asset ledger.");
        await LedgerAsync(actor, input.DepreciationExpenseAccountId, AccountType.Expense, "asset_category.expense_account", "depreciation expense", ct);
        await LedgerAsync(actor, input.DisposalGainAccountId, AccountType.Income, "asset_category.gain_account", "gain on disposal", ct);
        await LedgerAsync(actor, input.DisposalLossAccountId, AccountType.Expense, "asset_category.loss_account", "loss on disposal", ct);
        ValidateMethod(input.DefaultMethod, input.DefaultUsefulLifeMonths, input.DefaultWdvRate, "asset_category.method");
        if (input.DefaultResidualPercent < 0 || input.DefaultResidualPercent >= 100 || decimal.Round(input.DefaultResidualPercent, 2) != input.DefaultResidualPercent)
            throw new BusinessRuleException("asset_category.residual", "The residual percentage must be from 0 to below 100.");
        if (input.TaxHalfRateDaysThreshold is { } th && (th < 1 || th > 366))
            throw new BusinessRuleException("asset_category.tax", "The half-rate threshold is a number of days in the tax year.");
        if (input.TaxOpeningWdv < 0 || decimal.Round(input.TaxOpeningWdv, 2) != input.TaxOpeningWdv || input.TaxOpeningWdv > 0 && input.TaxOpeningYearStart is null)
            throw new BusinessRuleException("asset_category.tax", "An opening tax written-down value needs the tax year it is at the start of.");
        var rates = input.TaxRates ?? [];
        if (rates.GroupBy(r => r.EffectiveFrom).Any(g => g.Count() > 1) || rates.Any(r => r.Rate < 0 || r.Rate > 100 || decimal.Round(r.Rate, 2) != r.Rate))
            throw new BusinessRuleException("asset_category.tax", "Tax rates are 0–100% with distinct effective dates.");

        AssetCategory c;
        if (id is null)
        {
            c = new AssetCategory { CompanyId = actor.CompanyId };
            db.AssetCategories.Add(c);
        }
        else
        {
            c = await db.AssetCategories.Include(x => x.TaxRates).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("Category not found.");
            var ledgersChanged = c.AssetAccountId != input.AssetAccountId || c.AccumulatedDepreciationAccountId != input.AccumulatedDepreciationAccountId;
            if (ledgersChanged && await db.FixedAssets.AnyAsync(a => a.CategoryId == c.Id && a.Status != AssetStatus.Draft, ct))
                throw new BusinessRuleException("asset_category.in_use", "Assets of this category are capitalised; its asset and accumulated depreciation ledgers cannot change.");
            db.AssetCategoryTaxRates.RemoveRange(c.TaxRates);
            c.TaxRates = [];
        }
        c.Code = code; c.Name = name; c.AssetAccountId = input.AssetAccountId; c.AccumulatedDepreciationAccountId = input.AccumulatedDepreciationAccountId;
        c.DepreciationExpenseAccountId = input.DepreciationExpenseAccountId; c.DisposalGainAccountId = input.DisposalGainAccountId;
        c.DisposalLossAccountId = input.DisposalLossAccountId; c.DefaultMethod = input.DefaultMethod;
        c.DefaultUsefulLifeMonths = input.DefaultMethod == DepreciationMethod.StraightLine ? input.DefaultUsefulLifeMonths : null;
        c.DefaultWdvRate = input.DefaultMethod == DepreciationMethod.WrittenDownValue ? input.DefaultWdvRate : null;
        c.DefaultResidualPercent = input.DefaultResidualPercent; c.TaxHalfRateDaysThreshold = input.TaxHalfRateDaysThreshold;
        c.TaxOpeningWdv = input.TaxOpeningWdv; c.TaxOpeningYearStart = input.TaxOpeningWdv > 0 ? input.TaxOpeningYearStart : null; c.IsActive = input.IsActive;
        foreach (var r in rates)
        {
            var x = new AssetCategoryTaxRate { AssetCategoryId = c.Id, EffectiveFrom = r.EffectiveFrom, Rate = r.Rate };
            c.TaxRates.Add(x); db.AssetCategoryTaxRates.Add(x);
        }
        audit.Add(actor.CompanyId, id is null ? "asset_category.created" : "asset_category.updated", nameof(AssetCategory), c.Id, input);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("asset_category.duplicate", $"Category code '{code}' is already used."); }
        return CategoryView(c);
    }

    private static void ValidateMethod(DepreciationMethod method, int? life, decimal? rate, string code)
    {
        if (!Enum.IsDefined(method)) throw new BusinessRuleException(code, "Unknown depreciation method.");
        if (method == DepreciationMethod.StraightLine && (life is not { } l || l < 1 || l > 1200))
            throw new BusinessRuleException(code, "Straight line needs a useful life of 1 to 1200 months.");
        if (method == DepreciationMethod.WrittenDownValue && (rate is not { } r || r <= 0 || r > 100 || decimal.Round(r, 2) != r))
            throw new BusinessRuleException(code, "Written-down value needs an annual rate above 0 and up to 100%.");
    }

    private async Task<Account> LedgerAsync(Actor actor, Guid id, AccountType type, string code, string label, CancellationToken ct)
    {
        var a = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (a is null || a.IsGroup || !a.IsActive || a.Type != type
            || a.Subtype is AccountSubtype.Payable or AccountSubtype.Receivable or AccountSubtype.Cash or AccountSubtype.Bank or AccountSubtype.Inventory)
            throw new BusinessRuleException(code, $"The {label} ledger must be an active {type.ToString().ToLowerInvariant()} ledger, not a group, control, cash or bank account.");
        return a;
    }

    // ------------------------------------------------------------------ assets

    public async Task<Paged<AssetView>> ListAsync(Actor actor, string? search, AssetStatus? status, Guid? categoryId, Guid? branchId, PageRequest page,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var q = Scoped(actor);
        if (Clean(search, 100) is { } s) q = q.Where(a => EF.Functions.ILike(a.Code, $"%{s}%") || EF.Functions.ILike(a.Name, $"%{s}%") || EF.Functions.ILike(a.SerialNumber!, $"%{s}%"));
        if (status is { } st) q = q.Where(a => a.Status == st);
        if (categoryId is { } c) q = q.Where(a => a.CategoryId == c);
        if (branchId is { } b) q = q.Where(a => a.BranchId == b);
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(a => a.Code).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<AssetView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var a = await Scoped(actor).FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Asset not found.");
        return (await ViewsAsync([a], ct))[0];
    }

    private IQueryable<FixedAsset> Scoped(Actor actor)
    {
        var q = db.FixedAssets.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(a => scope.Contains(a.BranchId));
        return q;
    }

    private async Task<List<AssetView>> ViewsAsync(List<FixedAsset> list, CancellationToken ct)
    {
        var ids = list.Select(a => a.Id).ToList();
        var branchIds = list.Select(a => a.BranchId).Distinct().ToList();
        var catIds = list.Select(a => a.CategoryId).Distinct().ToList();
        var custIds = list.Where(a => a.CustodianId != null).Select(a => a.CustodianId!.Value).Distinct().ToList();
        var branches = await db.Branches.AsNoTracking().Where(b => branchIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, ct);
        var cats = await db.AssetCategories.AsNoTracking().Where(c => catIds.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Code, ct);
        var custs = await db.Employees.AsNoTracking().Where(e => custIds.Contains(e.Id)).ToDictionaryAsync(e => e.Id, e => e.Name, ct);
        var pending = await db.AssetTransactions.AsNoTracking().Where(t => ids.Contains(t.AssetId) && t.Status == AssetTransactionStatus.Pending)
            .ToDictionaryAsync(t => t.AssetId, t => t.Id, ct);
        return list.Select(a => new AssetView(a.Id, a.BranchId, branches[a.BranchId], a.CategoryId, cats[a.CategoryId], a.Code, a.Name, a.Description,
            a.SerialNumber, a.Location, a.CustodianId, a.CustodianId is { } c ? custs.GetValueOrDefault(c) : null, a.SupplierId, a.AcquisitionDate,
            a.CapitalisationDate, a.Cost, a.AccumulatedDepreciation, a.Cost - a.AccumulatedDepreciation, a.ResidualValue, a.Method, a.UsefulLifeMonths,
            a.WdvRate, a.DepreciatedTo, a.MonthsDepreciated, a.Status, a.DisposalDate, pending.TryGetValue(a.Id, out var p) ? p : null, a.CreatedAt)).ToList();
    }

    /// <summary>Creates a draft asset, or edits one. Once capitalised only descriptive fields change here; the rest goes through transactions.</summary>
    public async Task<AssetView> SaveAsync(Actor actor, Guid? id, AssetInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        var code = Clean(input.Code, 30)?.ToUpperInvariant() ?? throw new BusinessRuleException("asset.required", "Code is required.");
        var name = Clean(input.Name, 200) ?? throw new BusinessRuleException("asset.required", "Name is required.");
        FixedAsset a;
        if (id is null)
        {
            a = new FixedAsset { CompanyId = actor.CompanyId, Status = AssetStatus.Draft };
            db.FixedAssets.Add(a);
        }
        else
        {
            a = await db.FixedAssets.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Asset not found.");
            if (!actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Asset not found.");
        }
        if (a.Status == AssetStatus.Draft)
        {
            actor.RequireBranch(input.BranchId);
            if (!await db.Branches.AnyAsync(b => b.Id == input.BranchId && b.CompanyId == actor.CompanyId, ct))
                throw new BusinessRuleException("asset.branch", "Branch not found.");
            var cat = await db.AssetCategories.AsNoTracking().FirstOrDefaultAsync(c => c.Id == input.CategoryId && c.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("asset.category", "Category not found.");
            if (!cat.IsActive) throw new BusinessRuleException("asset.category", $"Category {cat.Code} is inactive.");
            var method = input.Method ?? cat.DefaultMethod;
            var life = method == DepreciationMethod.StraightLine ? input.UsefulLifeMonths ?? cat.DefaultUsefulLifeMonths : null;
            var rate = method == DepreciationMethod.WrittenDownValue ? input.WdvRate ?? cat.DefaultWdvRate : null;
            ValidateMethod(method, life, rate, "asset.method");
            if (input.SupplierId is { } sid && !await db.Suppliers.AnyAsync(s => s.Id == sid && s.CompanyId == actor.CompanyId, ct))
                throw new BusinessRuleException("asset.supplier", "Supplier not found.");
            a.BranchId = input.BranchId; a.CategoryId = cat.Id; a.Method = method; a.UsefulLifeMonths = life; a.WdvRate = rate;
            a.SupplierId = input.SupplierId; a.AcquisitionDate = input.AcquisitionDate;
            a.Location = Clean(input.Location, 200);
            a.CustodianId = input.CustodianId is { } cid ? (await CustodianAsync(actor, cid, ct)).Id : null;
        }
        else if (input.BranchId != a.BranchId || input.CategoryId != a.CategoryId)
            throw new BusinessRuleException("asset.capitalised", "Branch, location and custodian change through a transfer; the category cannot change after capitalisation.");
        a.Code = code; a.Name = name; a.Description = Clean(input.Description, 1000); a.SerialNumber = Clean(input.SerialNumber, 100);
        audit.Add(actor.CompanyId, id is null ? "asset.created" : "asset.updated", nameof(FixedAsset), a.Id, new { a.Code, a.Name, a.BranchId, a.CategoryId });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        { throw new ConflictException("asset.duplicate", $"Asset code '{code}' is already used."); }
        return await GetAsync(actor, a.Id, ct);
    }

    private async Task<Employee> CustodianAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var e = await db.Employees.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new BusinessRuleException("asset.custodian", "Custodian not found.");
        if (e.Status != EmployeeStatus.Active) throw new BusinessRuleException("asset.custodian", $"{e.Name} has exited.");
        return e;
    }

    public async Task<List<AssetBookEntryView>> HistoryAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        await GetAsync(actor, id, ct);
        return await db.AssetBookEntries.AsNoTracking().Where(e => e.AssetId == id).OrderBy(e => e.Date).ThenBy(e => e.CreatedAt)
            .Select(e => new AssetBookEntryView(e.Date, e.Kind, e.CostChange, e.DepreciationChange, e.ImpairmentChange, e.SourceType, e.SourceId)).ToListAsync(ct);
    }

    /// <summary>Projected book depreciation from the next undepreciated month (or, for a draft, as if capitalised at the given cost and date).</summary>
    public async Task<List<ScheduleMonth>> ScheduleAsync(Actor actor, Guid id, int months, decimal? draftCost, DateOnly? draftDate, CancellationToken ct = default)
    {
        var v = await GetAsync(actor, id, ct);
        months = Math.Clamp(months, 1, 1200);
        if (v.Status == AssetStatus.Disposed) return [];
        if (v.Status == AssetStatus.Draft)
        {
            if (draftCost is not { } cost || !Money(cost) || draftDate is not { } date)
                throw new BusinessRuleException("asset.schedule", "Give a cost and a date put to use to preview a draft asset's schedule.");
            var pct = await db.AssetCategories.Where(c => c.Id == v.CategoryId).Select(c => c.DefaultResidualPercent).FirstAsync(ct);
            var residual = decimal.Round(cost * pct / 100m, 2, MidpointRounding.AwayFromZero);
            return DepreciationCalculator.Project(new(cost, 0, residual, v.Method, v.UsefulLifeMonths, v.WdvRate, 0), date, null, months);
        }
        return DepreciationCalculator.Project(new(v.Cost, v.AccumulatedDepreciation, v.ResidualValue, v.Method, v.UsefulLifeMonths, v.WdvRate, v.MonthsDepreciated),
            v.CapitalisationDate!.Value, v.DepreciatedTo, months);
    }

    // ------------------------------------------------------------------ transactions

    public async Task<List<AssetTransactionView>> TransactionsAsync(Actor actor, Guid? assetId, AssetTransactionStatus? status, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var q = from t in db.AssetTransactions.AsNoTracking()
                join a in Scoped(actor) on t.AssetId equals a.Id
                select new { t, a };
        if (assetId is { } aid) q = q.Where(x => x.t.AssetId == aid);
        if (status is { } s) q = q.Where(x => x.t.Status == s);
        return (await q.OrderByDescending(x => x.t.CreatedAt).Take(500).ToListAsync(ct)).Select(x => TxView(x.t, x.a)).ToList();
    }

    public async Task<AssetTransactionView> TransactionAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsView);
        var x = await (from t in db.AssetTransactions.AsNoTracking()
                       join a in Scoped(actor) on t.AssetId equals a.Id
                       where t.Id == id && t.CompanyId == actor.CompanyId
                       select new { t, a }).FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Asset transaction not found.");
        return TxView(x.t, x.a);
    }

    private static AssetTransactionView TxView(AssetTransaction t, FixedAsset a) => new(t.Id, a.Id, a.Code, a.Name, t.Type, t.Status, t.Date, t.Amount,
        t.CreditAccountId, t.ProceedsAccountId, t.ExpenseAccountId, t.ClearingAccountId, t.PartyType, t.PartyId, t.OpeningAccumulated, t.OpeningDepreciatedTo,
        t.ToBranchId, t.ToLocation, t.ToCustodianId, t.ClearCustodian, t.Method, t.UsefulLifeMonths, t.WdvRate, t.ResidualValue, t.Notes,
        t.DepreciationCharged, t.GainLoss, t.JournalIds, t.DecisionNote, t.CreatedBy, t.CreatedAt, t.DecidedBy, t.DecidedAt);

    public async Task<(AssetTransactionView View, bool Replayed)> RequestAsync(Actor actor, Guid assetId, AssetTransactionInput input, string? key,
        CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        if (key is not null && await db.AssetTransactions.AsNoTracking().FirstOrDefaultAsync(t => t.CompanyId == actor.CompanyId && t.IdempotencyKey == key, ct) is { } prior)
            return (await TransactionAsync(actor, prior.Id, ct), true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var a = await LockAssetAsync(actor, assetId, ct);
        if (await db.AssetTransactions.AnyAsync(t => t.AssetId == a.Id && t.Status == AssetTransactionStatus.Pending, ct))
            throw new BusinessRuleException("asset.pending", "The asset already has a transaction awaiting approval.");
        var t = new AssetTransaction
        {
            CompanyId = actor.CompanyId, AssetId = a.Id, Type = input.Type, Status = AssetTransactionStatus.Pending, Date = input.Date, Notes = Clean(input.Notes, 500),
            IdempotencyKey = key,
        };
        await ValidateAsync(actor, a, t, input, ct);
        db.AssetTransactions.Add(t);
        audit.Add(actor.CompanyId, "asset_transaction.requested", nameof(AssetTransaction), t.Id, new { a.Code, t.Type, t.Date, t.Amount });
        try
        {
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
        }
        catch (DbUpdateException ex) when (PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            if (key is not null && await db.AssetTransactions.AsNoTracking().FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } w)
                return (await TransactionAsync(actor, w.Id, ct), true);
            throw new BusinessRuleException("asset.pending", "The asset already has a transaction awaiting approval.");
        }
        return (await TransactionAsync(actor, t.Id, ct), false);
    }

    /// <summary>Checks a request against the asset as it stands and copies the relevant fields onto the transaction.</summary>
    private async Task ValidateAsync(Actor actor, FixedAsset a, AssetTransaction t, AssetTransactionInput input, CancellationToken ct)
    {
        if (!Enum.IsDefined(input.Type)) throw new BusinessRuleException("asset_tx.type", "Unknown transaction type.");
        var cat = await db.AssetCategories.AsNoTracking().FirstAsync(c => c.Id == a.CategoryId, ct);
        if (input.Type != AssetTransactionType.Capitalisation && a.Status != AssetStatus.Capitalised)
            throw new BusinessRuleException("asset_tx.state", $"The asset is {a.Status}; only capitalised assets can be {input.Type.ToString().ToLowerInvariant()}d.");
        if (input.Type != AssetTransactionType.Capitalisation && input.Type != AssetTransactionType.Revision && input.Date < a.CapitalisationDate)
            throw new BusinessRuleException("asset_tx.date", "The date is before the asset was put to use.");
        switch (input.Type)
        {
            case AssetTransactionType.Capitalisation:
            {
                if (a.Status != AssetStatus.Draft) throw new BusinessRuleException("asset_tx.state", "The asset is already capitalised.");
                if (!Money(input.Amount)) throw new BusinessRuleException("asset_tx.amount", "Enter the cost: a positive amount with up to 2 decimals.");
                if (a.AcquisitionDate is { } acq && input.Date < acq) throw new BusinessRuleException("asset_tx.date", "An asset cannot be put to use before it was acquired.");
                if (input.CreditAccountId is not { } credit) throw new BusinessRuleException("asset_tx.credit_account", "Choose the ledger to credit (bank, supplier, capital work in progress, …).");
                var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == credit && x.CompanyId == actor.CompanyId, ct);
                if (acc is null || acc.IsGroup || !acc.IsActive || acc.Subtype is AccountSubtype.Inventory or AccountSubtype.Receivable
                    || credit == cat.AssetAccountId || credit == cat.AccumulatedDepreciationAccountId)
                    throw new BusinessRuleException("asset_tx.credit_account", "The credit ledger must be an active ledger other than inventory, receivables or the category's own asset ledgers.");
                if (acc.Subtype == AccountSubtype.Payable)
                {
                    if (input.PartyType != PartyType.Supplier || input.PartyId is not { } sup || !await db.Suppliers.AnyAsync(s => s.Id == sup && s.CompanyId == actor.CompanyId, ct))
                        throw new BusinessRuleException("asset_tx.party", "Crediting the payables ledger needs the supplier.");
                    t.PartyType = PartyType.Supplier; t.PartyId = sup;
                }
                var residual = input.ResidualValue ?? decimal.Round(input.Amount * cat.DefaultResidualPercent / 100m, 2, MidpointRounding.AwayFromZero);
                if (residual < 0 || decimal.Round(residual, 2) != residual || residual >= input.Amount)
                    throw new BusinessRuleException("asset_tx.residual", "The residual value must be from 0 to below the cost.");
                if (input.OpeningAccumulated != 0)
                {
                    if (input.OpeningAccumulated < 0 || decimal.Round(input.OpeningAccumulated, 2) != input.OpeningAccumulated || input.OpeningAccumulated > input.Amount - residual)
                        throw new BusinessRuleException("asset_tx.opening", "Depreciation brought in must be positive and leave at least the residual value.");
                    if (input.OpeningDepreciatedTo is not { } upto || upto.Day != 1 || upto < MonthOf(input.Date))
                        throw new BusinessRuleException("asset_tx.opening", "Give the month (first day) up to which the brought-in depreciation runs.");
                    t.OpeningAccumulated = input.OpeningAccumulated;
                    t.OpeningDepreciatedTo = upto;
                    t.OpeningMonthsDepreciated = (upto.Year - input.Date.Year) * 12 + upto.Month - input.Date.Month + 1;
                }
                t.Amount = input.Amount; t.CreditAccountId = credit; t.ResidualValue = residual;
                break;
            }
            case AssetTransactionType.Transfer:
            {
                var toBranch = input.ToBranchId ?? a.BranchId;
                var location = Clean(input.ToLocation, 200);
                if (toBranch == a.BranchId && location is null && input.ToCustodianId is null && !input.ClearCustodian)
                    throw new BusinessRuleException("asset_tx.transfer", "Say where the asset is moving: a branch, location or custodian.");
                if (input.ToCustodianId is not null && input.ClearCustodian) throw new BusinessRuleException("asset_tx.transfer", "Choose a new custodian or clear it, not both.");
                if (toBranch != a.BranchId)
                {
                    actor.RequireBranch(toBranch);
                    if (!await db.Branches.AnyAsync(b => b.Id == toBranch && b.CompanyId == actor.CompanyId, ct))
                        throw new BusinessRuleException("asset_tx.branch", "Branch not found.");
                    if (input.ClearingAccountId is not { } clr) throw new BusinessRuleException("asset_tx.clearing_account", "Moving between branches needs an inter-branch clearing ledger.");
                    var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == clr && x.CompanyId == actor.CompanyId, ct);
                    if (acc is null || acc.IsGroup || !acc.IsActive || acc.Subtype is not AccountSubtype.None || clr == cat.AssetAccountId || clr == cat.AccumulatedDepreciationAccountId)
                        throw new BusinessRuleException("asset_tx.clearing_account", "The clearing ledger must be an ordinary active ledger, not a control, bank or asset ledger of the category.");
                    t.ToBranchId = toBranch; t.ClearingAccountId = clr;
                }
                if (input.ToCustodianId is { } cust) t.ToCustodianId = (await CustodianAsync(actor, cust, ct)).Id;
                t.ToLocation = location; t.ClearCustodian = input.ClearCustodian;
                break;
            }
            case AssetTransactionType.Impairment:
                if (!Money(input.Amount) || input.Amount > a.Cost - a.AccumulatedDepreciation)
                    throw new BusinessRuleException("asset_tx.amount", "The impairment must be positive and not more than the net book value.");
                if (input.ExpenseAccountId is not { } exp) throw new BusinessRuleException("asset_tx.expense_account", "Choose the expense ledger for the impairment loss.");
                await LedgerAsync(actor, exp, AccountType.Expense, "asset_tx.expense_account", "impairment", ct);
                t.Amount = input.Amount; t.ExpenseAccountId = exp;
                break;
            case AssetTransactionType.Disposal:
                if (input.Amount < 0 || decimal.Round(input.Amount, 2) != input.Amount || input.Amount > JournalRules.MaxLineAmount)
                    throw new BusinessRuleException("asset_tx.amount", "Sale proceeds must be zero or a positive amount.");
                if (input.Amount > 0)
                {
                    if (input.ProceedsAccountId is not { } pr) throw new BusinessRuleException("asset_tx.proceeds_account", "Choose where the sale proceeds go.");
                    var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(x => x.Id == pr && x.CompanyId == actor.CompanyId, ct);
                    if (acc is null || acc.IsGroup || !acc.IsActive || acc.Type != AccountType.Asset || acc.Subtype is AccountSubtype.Inventory or AccountSubtype.Payable
                        || pr == cat.AssetAccountId || pr == cat.AccumulatedDepreciationAccountId)
                        throw new BusinessRuleException("asset_tx.proceeds_account", "Proceeds go to a bank, cash, receivables or other asset ledger.");
                    if (acc.Subtype == AccountSubtype.Receivable)
                    {
                        if (input.PartyType != PartyType.Customer || input.PartyId is not { } cus || !await db.Customers.AnyAsync(c => c.Id == cus && c.CompanyId == actor.CompanyId, ct))
                            throw new BusinessRuleException("asset_tx.party", "Proceeds on the receivables ledger need the customer.");
                        t.PartyType = PartyType.Customer; t.PartyId = cus;
                    }
                    t.ProceedsAccountId = pr;
                }
                t.Amount = input.Amount;
                break;
            case AssetTransactionType.Revision:
            {
                var method = input.Method ?? a.Method;
                var life = method == DepreciationMethod.StraightLine ? input.UsefulLifeMonths ?? a.UsefulLifeMonths : null;
                var rate = method == DepreciationMethod.WrittenDownValue ? input.WdvRate ?? a.WdvRate : null;
                ValidateMethod(method, life, rate, "asset_tx.method");
                if (method == DepreciationMethod.StraightLine && life <= a.MonthsDepreciated)
                    throw new BusinessRuleException("asset_tx.method", $"The useful life must be more than the {a.MonthsDepreciated} months already depreciated.");
                var residual = input.ResidualValue ?? a.ResidualValue;
                if (residual < 0 || decimal.Round(residual, 2) != residual || residual > a.Cost - a.AccumulatedDepreciation)
                    throw new BusinessRuleException("asset_tx.residual", "The residual value must be from 0 up to the net book value.");
                t.Method = method; t.UsefulLifeMonths = life; t.WdvRate = rate; t.ResidualValue = residual;
                break;
            }
        }
    }

    public async Task<AssetTransactionView> ApproveAsync(Actor actor, Guid id, AssetDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (t, a) = await LockTransactionAsync(actor, id, ct);
        if (t.Status == AssetTransactionStatus.Posted) return await TransactionAsync(actor, id, ct); // repeated request
        if (t.Status != AssetTransactionStatus.Pending) throw new BusinessRuleException("asset_tx.state", $"The transaction is {t.Status}.");
        if (t.CreatedBy == actor.UserId) throw new BusinessRuleException("asset_tx.self_approval", "An asset transaction must be approved by someone other than the person who requested it.");
        if (await db.DepreciationRuns.AnyAsync(r => r.CompanyId == actor.CompanyId && r.Status == DepreciationRunStatus.Draft, ct))
            throw new BusinessRuleException("asset_tx.run_draft", "A depreciation run is being prepared; post or discard it first.");
        if (t.Type is AssetTransactionType.Transfer or AssetTransactionType.Impairment or AssetTransactionType.Disposal)
        {
            // The month of the transaction must be the asset's next undepreciated month.
            var month = MonthOf(t.Date);
            var next = a.DepreciatedTo?.AddMonths(1) ?? MonthOf(a.CapitalisationDate!.Value);
            if (month < next) throw new BusinessRuleException("asset_tx.date", $"Depreciation is already posted to {a.DepreciatedTo:MMMM yyyy}; date the transaction after that.");
            if (month > next) throw new BusinessRuleException("asset_tx.depreciation_due", $"Post depreciation up to {month.AddMonths(-1):MMMM yyyy} first.");
        }
        var cat = await db.AssetCategories.AsNoTracking().FirstAsync(c => c.Id == a.CategoryId, ct);
        switch (t.Type)
        {
            case AssetTransactionType.Capitalisation: await CapitaliseAsync(actor, t, a, cat, ct); break;
            case AssetTransactionType.Transfer: await TransferAsync(actor, t, a, cat, ct); break;
            case AssetTransactionType.Impairment: await ImpairAsync(actor, t, a, cat, ct); break;
            case AssetTransactionType.Disposal: await DisposeAsync(actor, t, a, cat, ct); break;
            case AssetTransactionType.Revision:
                a.Method = t.Method!.Value; a.UsefulLifeMonths = t.UsefulLifeMonths; a.WdvRate = t.WdvRate; a.ResidualValue = t.ResidualValue!.Value;
                break;
        }
        t.Status = AssetTransactionStatus.Posted; t.DecidedBy = actor.UserId; t.DecidedAt = DateTimeOffset.UtcNow; t.DecisionNote = Clean(input.Note, 500);
        db.Entry(t).Property(x => x.JournalIds).IsModified = true;
        audit.Add(actor.CompanyId, "asset_transaction.posted", nameof(AssetTransaction), t.Id, new { a.Code, t.Type, t.Amount, t.GainLoss, journals = t.JournalIds.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await TransactionAsync(actor, id, ct);
    }

    private void Book(FixedAsset a, DateOnly date, AssetBookEntryKind kind, decimal cost, decimal dep, decimal imp, string source, Guid sourceId) =>
        db.AssetBookEntries.Add(new AssetBookEntry
        {
            CompanyId = a.CompanyId, AssetId = a.Id, Date = date, Kind = kind, CostChange = cost, DepreciationChange = dep, ImpairmentChange = imp,
            SourceType = source, SourceId = sourceId, CreatedAt = DateTimeOffset.UtcNow,
        });

    private async Task CapitaliseAsync(Actor actor, AssetTransaction t, FixedAsset a, AssetCategory cat, CancellationToken ct)
    {
        var lines = new List<JournalLineInput> { new(cat.AssetAccountId, t.Amount, 0, $"{a.Code} {a.Name}".Truncate(500)) };
        if (t.OpeningAccumulated > 0) lines.Add(new(cat.AccumulatedDepreciationAccountId, 0, t.OpeningAccumulated, $"{a.Code} depreciation brought in"));
        lines.Add(new(t.CreditAccountId!.Value, 0, t.Amount - t.OpeningAccumulated, $"{a.Code} capitalised", null, t.PartyType, t.PartyId));
        var j = await journals.PostSystemJournalAsync(actor, a.BranchId, t.Date, $"Capitalisation of {a.Code} {a.Name}".Truncate(1000), a.Code, TransactionSource, t.Id, lines, ct);
        t.JournalIds.Add(j.Id);
        a.Cost = t.Amount; a.ResidualValue = t.ResidualValue!.Value; a.AccumulatedDepreciation = t.OpeningAccumulated;
        a.CapitalisationDate = t.Date; a.Status = AssetStatus.Capitalised;
        a.DepreciatedTo = t.OpeningDepreciatedTo; a.MonthsDepreciated = t.OpeningMonthsDepreciated;
        Book(a, t.Date, AssetBookEntryKind.Capitalisation, t.Amount, 0, 0, TransactionSource, t.Id);
        if (t.OpeningAccumulated > 0) Book(a, t.Date, AssetBookEntryKind.OpeningDepreciation, 0, t.OpeningAccumulated, 0, TransactionSource, t.Id);
    }

    private async Task TransferAsync(Actor actor, AssetTransaction t, FixedAsset a, AssetCategory cat, CancellationToken ct)
    {
        if (t.ToBranchId is { } to && to != a.BranchId)
        {
            var nbv = a.Cost - a.AccumulatedDepreciation;
            var outLines = new List<JournalLineInput>();
            if (a.AccumulatedDepreciation > 0) outLines.Add(new(cat.AccumulatedDepreciationAccountId, a.AccumulatedDepreciation, 0, $"{a.Code} transferred out"));
            if (nbv > 0) outLines.Add(new(t.ClearingAccountId!.Value, nbv, 0, $"{a.Code} transferred out"));
            outLines.Add(new(cat.AssetAccountId, 0, a.Cost, $"{a.Code} transferred out"));
            var inLines = new List<JournalLineInput> { new(cat.AssetAccountId, a.Cost, 0, $"{a.Code} transferred in") };
            if (a.AccumulatedDepreciation > 0) inLines.Add(new(cat.AccumulatedDepreciationAccountId, 0, a.AccumulatedDepreciation, $"{a.Code} transferred in"));
            if (nbv > 0) inLines.Add(new(t.ClearingAccountId!.Value, 0, nbv, $"{a.Code} transferred in"));
            var j1 = await journals.PostSystemJournalAsync(actor, a.BranchId, t.Date, $"Transfer of {a.Code} out", a.Code, TransactionSource, t.Id, outLines, ct);
            var j2 = await journals.PostSystemJournalAsync(actor, to, t.Date, $"Transfer of {a.Code} in", a.Code, TransactionSource, t.Id, inLines, ct);
            t.JournalIds.Add(j1.Id); t.JournalIds.Add(j2.Id);
            a.BranchId = to;
        }
        if (t.ToLocation is not null) a.Location = t.ToLocation;
        if (t.ToCustodianId is { } c) a.CustodianId = c;
        if (t.ClearCustodian) a.CustodianId = null;
    }

    private async Task ImpairAsync(Actor actor, AssetTransaction t, FixedAsset a, AssetCategory cat, CancellationToken ct)
    {
        if (t.Amount > a.Cost - a.AccumulatedDepreciation) throw new BusinessRuleException("asset_tx.amount", "The impairment is more than the net book value.");
        var j = await journals.PostSystemJournalAsync(actor, a.BranchId, t.Date, $"Impairment of {a.Code} {a.Name}".Truncate(1000), a.Code, TransactionSource, t.Id,
        [
            new(t.ExpenseAccountId!.Value, t.Amount, 0, $"{a.Code} impairment"),
            new(cat.AccumulatedDepreciationAccountId, 0, t.Amount, $"{a.Code} impairment"),
        ], ct);
        t.JournalIds.Add(j.Id);
        a.AccumulatedDepreciation += t.Amount;
        if (a.ResidualValue > a.Cost - a.AccumulatedDepreciation) a.ResidualValue = a.Cost - a.AccumulatedDepreciation;
        Book(a, t.Date, AssetBookEntryKind.Impairment, 0, 0, t.Amount, TransactionSource, t.Id);
    }

    /// <summary>Charges depreciation for the part of the month up to the disposal date, removes cost and accumulated depreciation and books the gain or loss.</summary>
    private async Task DisposeAsync(Actor actor, AssetTransaction t, FixedAsset a, AssetCategory cat, CancellationToken ct)
    {
        var month = MonthOf(t.Date);
        var state = new DepreciationState(a.Cost, a.AccumulatedDepreciation, a.ResidualValue, a.Method, a.UsefulLifeMonths, a.WdvRate, a.MonthsDepreciated);
        var charge = DepreciationCalculator.Month(state, DepreciationCalculator.Fraction(month, a.CapitalisationDate, t.Date));
        var accumulated = a.AccumulatedDepreciation + charge;
        var gain = t.Amount - (a.Cost - accumulated);
        var lines = new List<JournalLineInput>();
        if (charge > 0) lines.Add(new(cat.DepreciationExpenseAccountId, charge, 0, $"{a.Code} depreciation to {t.Date:dd MMM yyyy}"));
        if (a.AccumulatedDepreciation > 0) lines.Add(new(cat.AccumulatedDepreciationAccountId, a.AccumulatedDepreciation, 0, $"{a.Code} disposed"));
        if (t.Amount > 0) lines.Add(new(t.ProceedsAccountId!.Value, t.Amount, 0, $"{a.Code} sale proceeds", null, t.PartyType, t.PartyId));
        if (gain < 0) lines.Add(new(cat.DisposalLossAccountId, -gain, 0, $"{a.Code} loss on disposal"));
        lines.Add(new(cat.AssetAccountId, 0, a.Cost, $"{a.Code} disposed"));
        if (gain > 0) lines.Add(new(cat.DisposalGainAccountId, 0, gain, $"{a.Code} gain on disposal"));
        var j = await journals.PostSystemJournalAsync(actor, a.BranchId, t.Date, $"Disposal of {a.Code} {a.Name}".Truncate(1000), a.Code, TransactionSource, t.Id, lines, ct);
        t.JournalIds.Add(j.Id);
        t.DepreciationCharged = charge; t.GainLoss = gain;
        if (charge > 0) Book(a, t.Date, AssetBookEntryKind.Depreciation, 0, charge, 0, TransactionSource, t.Id);
        var impaired = await db.AssetBookEntries.Where(e => e.AssetId == a.Id).SumAsync(e => e.ImpairmentChange, ct);
        Book(a, t.Date, AssetBookEntryKind.Disposal, -a.Cost, -(accumulated - impaired), -impaired, TransactionSource, t.Id);
        a.AccumulatedDepreciation = accumulated; a.DepreciatedTo = month; a.MonthsDepreciated += 1;
        a.Status = AssetStatus.Disposed; a.DisposalDate = t.Date;
    }

    public async Task<AssetTransactionView> RejectAsync(Actor actor, Guid id, AssetDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsApprove);
        var note = Clean(input.Note, 500) ?? throw new BusinessRuleException("asset_tx.reason", "Give a reason for rejecting.");
        return await CloseAsync(actor, id, AssetTransactionStatus.Rejected, note, ct);
    }

    public async Task<AssetTransactionView> CancelAsync(Actor actor, Guid id, AssetDecisionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.AssetsManage);
        return await CloseAsync(actor, id, AssetTransactionStatus.Cancelled, Clean(input.Note, 500), ct);
    }

    private async Task<AssetTransactionView> CloseAsync(Actor actor, Guid id, AssetTransactionStatus status, string? note, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var (t, _) = await LockTransactionAsync(actor, id, ct);
        if (t.Status != AssetTransactionStatus.Pending) throw new BusinessRuleException("asset_tx.state", $"The transaction is {t.Status}.");
        t.Status = status; t.DecidedBy = actor.UserId; t.DecidedAt = DateTimeOffset.UtcNow; t.DecisionNote = note;
        audit.Add(actor.CompanyId, $"asset_transaction.{status.ToString().ToLowerInvariant()}", nameof(AssetTransaction), t.Id, new { note });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await TransactionAsync(actor, id, ct);
    }

    private async Task<FixedAsset> LockAssetAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM fixed_assets WHERE id = {id} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var a = await db.FixedAssets.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Asset not found.");
        if (!actor.CanAccessBranch(a.BranchId)) throw new NotFoundException("Asset not found.");
        return a;
    }

    private async Task<(AssetTransaction, FixedAsset)> LockTransactionAsync(Actor actor, Guid id, CancellationToken ct)
    {
        var assetId = await db.AssetTransactions.Where(t => t.Id == id && t.CompanyId == actor.CompanyId).Select(t => (Guid?)t.AssetId).FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException("Asset transaction not found.");
        FixedAsset a;
        try { a = await LockAssetAsync(actor, assetId, ct); }
        catch (NotFoundException) { throw new NotFoundException("Asset transaction not found."); }
        var t = await db.AssetTransactions.FirstAsync(x => x.Id == id, ct);
        return (t, a);
    }
}
