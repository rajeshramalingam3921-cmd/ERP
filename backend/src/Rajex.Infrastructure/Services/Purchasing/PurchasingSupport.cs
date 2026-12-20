using Microsoft.EntityFrameworkCore;
using Npgsql;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

/// <summary>Shared lookups and guards used by the purchasing services.</summary>
public class PurchasingSupport(RajexDbContext db, SequenceService sequences)
{
    public RajexDbContext Db => db;

    public Task<Company> CompanyAsync(Guid companyId, CancellationToken ct) =>
        db.Companies.AsNoTracking().FirstAsync(c => c.Id == companyId, ct);

    /// <summary>Allocates the next document number in the financial year containing <paramref name="date"/>.</summary>
    public async Task<string> NumberAsync(Guid companyId, Guid branchId, DateOnly date, string docType, string prefix, CancellationToken ct)
    {
        var fy = await db.FinancialYears.AsNoTracking()
            .FirstOrDefaultAsync(f => f.CompanyId == companyId && f.StartDate <= date && f.EndDate >= date, ct)
            ?? throw new BusinessRuleException("period.missing", $"No financial year covers {date:yyyy-MM-dd}. Create the financial year first.");
        return await sequences.NextAsync(companyId, branchId, fy.Id, docType, prefix, ct);
    }

    public async Task<Branch> BranchAsync(Actor actor, Guid branchId, CancellationToken ct)
    {
        actor.RequireBranch(branchId);
        return await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId && b.CompanyId == actor.CompanyId && b.IsActive, ct)
            ?? throw new BusinessRuleException("purchase.branch", "Branch not found or inactive.");
    }

    public async Task<Supplier> SupplierAsync(Guid companyId, Guid supplierId, bool requireActive, CancellationToken ct)
    {
        var s = await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == supplierId && x.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("purchase.supplier", "Supplier not found.");
        if (requireActive && !s.IsActive) throw new BusinessRuleException("purchase.supplier_inactive", $"Supplier {s.Code} is inactive.");
        return s;
    }

    /// <summary>Inter-state when the supplier's GST state differs from the receiving branch (or, failing that, the company).</summary>
    public async Task<bool> IsInterStateAsync(Guid companyId, Branch branch, Supplier supplier, CancellationToken ct)
    {
        var ourState = branch.StateCode;
        if (string.IsNullOrEmpty(ourState))
            ourState = await db.Companies.Where(c => c.Id == companyId).Select(c => c.StateCode).FirstAsync(ct);
        return PurchaseRules.IsInterState(supplier.StateCode, ourState);
    }

    private static readonly AccountSubtype[] NotForPurchaseLines =
    [
        AccountSubtype.Cash, AccountSubtype.Bank, AccountSubtype.Receivable, AccountSubtype.Payable, AccountSubtype.TaxInput,
        AccountSubtype.TaxOutput, AccountSubtype.RetainedEarnings, AccountSubtype.OpeningBalance, AccountSubtype.InputCgst,
        AccountSubtype.InputSgst, AccountSubtype.InputIgst, AccountSubtype.OutputCgst, AccountSubtype.OutputSgst,
        AccountSubtype.OutputIgst, AccountSubtype.GrniClearing, AccountSubtype.PurchasePriceVariance,
        AccountSubtype.TdsPayable, AccountSubtype.TdsReceivable,
        // Inventory ledgers move only with stock: pick a stock item on the line instead.
        AccountSubtype.Inventory, AccountSubtype.GoodsInTransit,
    ];

    /// <summary>Purchase lines debit an expense or asset ledger; control, tax and clearing accounts are posted by the system only.</summary>
    public async Task<Dictionary<Guid, Account>> PurchaseAccountsAsync(Guid companyId, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && list.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var id in list)
        {
            if (!accounts.TryGetValue(id, out var a)) throw new BusinessRuleException("purchase.account", "Account not found.");
            if (a.IsGroup || !a.IsActive) throw new BusinessRuleException("purchase.account", $"{a.Code} {a.Name} is a group or inactive account.");
            if (a.Type is not (AccountType.Expense or AccountType.Asset) || NotForPurchaseLines.Contains(a.Subtype))
                throw new BusinessRuleException("purchase.account", a.Subtype == AccountSubtype.Inventory
                    ? $"{a.Code} {a.Name} is an inventory ledger; choose a stock item on the line so the goods are added to stock."
                    : $"{a.Code} {a.Name} cannot be used on a purchase line; choose an expense or asset ledger.");
        }
        return accounts;
    }

    /// <summary>The single active ledger with the given system subtype (e.g. GRNI clearing, Input CGST).</summary>
    public async Task<Guid> SystemAccountAsync(Guid companyId, AccountSubtype subtype, CancellationToken ct)
    {
        var ids = await db.Accounts.Where(a => a.CompanyId == companyId && a.Subtype == subtype && !a.IsGroup && a.IsActive)
            .OrderBy(a => a.Code).Select(a => a.Id).Take(2).ToListAsync(ct);
        return ids.Count switch
        {
            1 => ids[0],
            0 => throw new BusinessRuleException("purchase.system_account", $"No active ledger is classified as {subtype}. Set one up in the chart of accounts."),
            _ => throw new BusinessRuleException("purchase.system_account", $"More than one active ledger is classified as {subtype}; keep exactly one."),
        };
    }

    /// <summary>Row lock serialising concurrent changes to one document (fixed table list).</summary>
    public Task LockAsync(string table, Guid id, CancellationToken ct) => table switch
    {
        "purchase_requisitions" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM purchase_requisitions WHERE id = {id} FOR UPDATE", ct),
        "rfqs" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM rfqs WHERE id = {id} FOR UPDATE", ct),
        "purchase_orders" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM purchase_orders WHERE id = {id} FOR UPDATE", ct),
        "purchase_contracts" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM purchase_contracts WHERE id = {id} FOR UPDATE", ct),
        "goods_receipts" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM goods_receipts WHERE id = {id} FOR UPDATE", ct),
        "supplier_invoices" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM supplier_invoices WHERE id = {id} FOR UPDATE", ct),
        "payment_proposals" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM payment_proposals WHERE id = {id} FOR UPDATE", ct),
        "supplier_payments" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM supplier_payments WHERE id = {id} FOR UPDATE", ct),
        "suppliers" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM suppliers WHERE id = {id} FOR UPDATE", ct),
        "tds_sections" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM tds_sections WHERE id = {id} FOR UPDATE", ct),
        "tds_challans" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM tds_challans WHERE id = {id} FOR UPDATE", ct),
        "production_orders" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM production_orders WHERE id = {id} FOR UPDATE", ct),
        "job_work_orders" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM job_work_orders WHERE id = {id} FOR UPDATE", ct),
        "deliveries" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM deliveries WHERE id = {id} FOR UPDATE", ct),
        "shipments" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM shipments WHERE id = {id} FOR UPDATE", ct),
        "inspection_lots" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM inspection_lots WHERE id = {id} FOR UPDATE", ct),
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    public static void EnsureNotMaker(Actor actor, PurchaseDocument d, string what)
    {
        if (d.CreatedBy == actor.UserId || d.SubmittedBy == actor.UserId)
            throw new ForbiddenException($"Maker-checker: you cannot approve or reject a {what} you created or submitted.");
    }

    public static void EnsureWithinLimit(Actor actor, decimal amount, string what)
    {
        if (!actor.HasUnlimitedApproval && (actor.ApprovalLimit is null || amount > actor.ApprovalLimit))
            throw new ForbiddenException($"{what} value {amount:0.00} exceeds your approval limit.");
    }

    public static string? Clean(string? s, int max) => string.IsNullOrWhiteSpace(s) ? null : (s.Trim().Length <= max ? s.Trim() : s.Trim()[..max]);

    public static bool IsUniqueViolation(DbUpdateException ex, string? constraint = null) =>
        ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } p && (constraint is null || p.ConstraintName == constraint);
}
