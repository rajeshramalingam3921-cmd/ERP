using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Organization;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record CreateCompanyRequest(string Code, string Name, string? LegalName, string? Gstin, string? Pan, string? StateCode,
    string? Address, int FinancialYearStartMonth, DateOnly? FirstFinancialYearStart, bool RequireJournalApproval,
    string HeadOfficeCode = "HO", string HeadOfficeName = "Head Office");

public record UpdateCompanyRequest(string Name, string? LegalName, string? Gstin, string? Pan, string? StateCode, string? Address, bool RequireJournalApproval,
    bool? RequirePurchaseApproval = null, bool? RequirePaymentApproval = null, decimal? PurchasePriceTolerancePercent = null,
    bool? RequireSalesOrderApproval = null, Rajex.Domain.Inventory.ValuationMethod? InventoryValuationMethod = null, bool? RequireStockAdjustmentApproval = null,
    bool? HardStockReservations = null);

public class CompanyService(RajexDbContext db, AuditWriter audit, FinancialYearService years)
{
    /// <summary>Creates a company with a head office, template roles, starter chart of accounts and first financial year.</summary>
    public async Task<Company> CreateAsync(Guid creatorUserId, CreateCompanyRequest req, CancellationToken ct = default)
    {
        var creator = await db.Users.FirstOrDefaultAsync(u => u.Id == creatorUserId && u.IsActive, ct)
            ?? throw new ForbiddenException("User not found.");
        if (!creator.IsSystemAdmin) throw new ForbiddenException("Only system administrators can create companies.");

        var code = req.Code.Trim().ToUpperInvariant();
        if (await db.Companies.AnyAsync(c => c.Code == code, ct))
            throw new ConflictException("company.duplicate_code", $"A company with code '{code}' already exists.");
        if (req.FinancialYearStartMonth is < 1 or > 12)
            throw new BusinessRuleException("company.fy_month", "Financial year start month must be 1-12.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var company = new Company
        {
            Code = code, Name = req.Name.Trim(), LegalName = req.LegalName, Gstin = req.Gstin?.ToUpperInvariant(), Pan = req.Pan?.ToUpperInvariant(),
            StateCode = req.StateCode, Address = req.Address, FinancialYearStartMonth = req.FinancialYearStartMonth,
            RequireJournalApproval = req.RequireJournalApproval,
        };
        db.Companies.Add(company);

        var ho = new Branch { CompanyId = company.Id, Code = req.HeadOfficeCode.Trim().ToUpperInvariant(), Name = req.HeadOfficeName.Trim(), IsHeadOffice = true, StateCode = req.StateCode, Gstin = company.Gstin };
        db.Branches.Add(ho);

        Role? admin = null;
        foreach (var (name, perms) in Permissions.TemplateRoles)
        {
            var role = new Role { CompanyId = company.Id, Name = name, IsSystem = name == "Administrator", Description = $"{name} (template)" };
            role.Permissions.AddRange(perms.Select(p => new RolePermission { RoleId = role.Id, Permission = p }));
            db.Roles.Add(role);
            if (name == "Administrator") admin = role;
        }
        db.UserCompanyRoles.Add(new UserCompanyRole { UserId = creatorUserId, CompanyId = company.Id, RoleId = admin!.Id });

        var byCode = new Dictionary<string, Guid>();
        foreach (var t in DefaultChartOfAccounts.Accounts)
        {
            var acc = new Account
            {
                CompanyId = company.Id, Code = t.Code, Name = t.Name, Type = t.Type, Subtype = t.Subtype, IsGroup = t.IsGroup, IsSystem = true, CashFlowCategory = t.CashFlow,
                ParentId = t.ParentCode is null ? null : byCode[t.ParentCode],
            };
            byCode[t.Code] = acc.Id;
            db.Accounts.Add(acc);
        }

        // Common units and a main warehouse at the head office, so stock can be recorded straight away.
        foreach (var (uc, un, frac) in new[] { ("NOS", "Numbers", false), ("BOX", "Boxes", false), ("KG", "Kilograms", true), ("LTR", "Litres", true), ("MTR", "Metres", true) })
            db.Units.Add(new Rajex.Domain.Inventory.Unit { CompanyId = company.Id, Code = uc, Name = un, AllowsFraction = frac });
        db.Warehouses.Add(new Rajex.Domain.Inventory.Warehouse { CompanyId = company.Id, BranchId = ho.Id, Code = "MAIN", Name = "Main store" });

        await db.SaveChangesAsync(ct);

        var start = req.FirstFinancialYearStart ?? DefaultYearStart(DateOnly.FromDateTime(DateTime.UtcNow), req.FinancialYearStartMonth);
        await years.CreateInternalAsync(company.Id, start, start.AddYears(1).AddDays(-1), ct);

        audit.Add(company.Id, "company.created", nameof(Company), company.Id, new { company.Code, company.Name }, creatorUserId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return company;
    }

    public static DateOnly DefaultYearStart(DateOnly today, int startMonth)
    {
        var year = today.Month >= startMonth ? today.Year : today.Year - 1;
        return new DateOnly(year, startMonth, 1);
    }

    public async Task<Company> UpdateAsync(Actor actor, UpdateCompanyRequest req, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyManage);
        var c = await db.Companies.FirstAsync(x => x.Id == actor.CompanyId, ct);
        var before = new { c.Name, c.Gstin, c.RequireJournalApproval, c.RequirePurchaseApproval, c.RequirePaymentApproval, c.PurchasePriceTolerancePercent, c.RequireSalesOrderApproval, c.InventoryValuationMethod, c.RequireStockAdjustmentApproval };
        if (req.PurchasePriceTolerancePercent is { } tol && (tol < 0 || tol > 100 || decimal.Round(tol, 2) != tol))
            throw new BusinessRuleException("company.tolerance", "Price tolerance must be between 0 and 100 with at most 2 decimals.");
        c.Name = req.Name.Trim(); c.LegalName = req.LegalName; c.Gstin = req.Gstin?.ToUpperInvariant(); c.Pan = req.Pan?.ToUpperInvariant();
        c.StateCode = req.StateCode; c.Address = req.Address; c.RequireJournalApproval = req.RequireJournalApproval;
        if (req.RequirePurchaseApproval is { } rpa) c.RequirePurchaseApproval = rpa;
        if (req.RequirePaymentApproval is { } rpy) c.RequirePaymentApproval = rpy;
        if (req.PurchasePriceTolerancePercent is { } t) c.PurchasePriceTolerancePercent = t;
        if (req.RequireSalesOrderApproval is { } rso) c.RequireSalesOrderApproval = rso;
        if (req.RequireStockAdjustmentApproval is { } rsa) c.RequireStockAdjustmentApproval = rsa;
        if (req.HardStockReservations is { } hsr && hsr != c.HardStockReservations)
        {
            c.HardStockReservations = hsr;
            // Switching hard reservations off releases every reservation held; switching on reserves only from the next approval.
            if (!hsr)
                await db.SalesOrderLines.Where(l => l.ReservedQuantity != 0 && db.SalesOrders.Any(o => o.Id == l.SalesOrderId && o.CompanyId == c.Id))
                    .ExecuteUpdateAsync(u => u.SetProperty(l => l.ReservedQuantity, 0m), ct);
            audit.Add(c.Id, "company.hard_reservations", nameof(Company), c.Id, new { enabled = hsr });
        }
        if (req.InventoryValuationMethod is { } vm && vm != c.InventoryValuationMethod)
        {
            if (!Enum.IsDefined(vm)) throw new BusinessRuleException("company.valuation", "Unknown valuation method.");
            if (await db.StockMovements.AnyAsync(m => m.CompanyId == c.Id, ct))
                throw new BusinessRuleException("company.valuation_locked", "The valuation method cannot change once stock has moved.");
            c.InventoryValuationMethod = vm;
        }
        audit.Add(c.Id, "company.updated", nameof(Company), c.Id, new { before, after = new { c.Name, c.Gstin, c.RequireJournalApproval, c.RequirePurchaseApproval, c.RequirePaymentApproval, c.PurchasePriceTolerancePercent, c.RequireSalesOrderApproval, c.InventoryValuationMethod, c.RequireStockAdjustmentApproval } });
        await db.SaveChangesAsync(ct);
        return c;
    }
}
