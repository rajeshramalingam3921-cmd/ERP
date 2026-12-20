using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Sales;

/// <summary>A priced line as entered (quotation/order). SourceLineId: the quotation line an order line comes from.</summary>
public record SalesLineInput(Guid? SourceLineId, Guid? AccountId, [MaxLength(500)] string? Description, [MaxLength(10)] string? HsnCode,
    decimal Quantity, [MaxLength(20)] string? Uom, decimal Rate, decimal DiscountPercent, decimal GstRate, Guid? ItemId = null, bool PriceIncludesTax = false,
    Guid? ContractLineId = null);

/// <summary>Line view shared by quotations, orders and invoices. Progress fields are null where they do not apply.</summary>
public record SalesLineView(Guid Id, int LineNo, string Description, string? HsnCode, Guid AccountId, decimal Quantity, string Uom, decimal Rate,
    decimal DiscountPercent, decimal DiscountAmount, decimal TaxableAmount, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, decimal Total,
    Guid? SourceLineId = null, Guid? DeliveryLineId = null, decimal? DeliveredQuantity = null, decimal? InvoicedQuantity = null, Guid? ItemId = null,
    bool PriceIncludesTax = false, decimal UnitFactor = 1, decimal? ReservedQuantity = null, Guid? ContractLineId = null);

/// <summary>Shared lookups, pricing and guards used by the sales services.</summary>
public class SalesSupport(RajexDbContext db, PurchasingSupport purchasing, InventorySupport inventory, Tax.TaxPolicy tax)
{
    /// <summary>GST checks from the company's tax configuration (rate slabs, LUT zero-rating, HSN on tax invoices).</summary>
    public async Task CheckTaxAsync(Guid companyId, Customer customer, DateOnly date, IEnumerable<PricedLine> lines, bool taxInvoice, CancellationToken ct)
    {
        var company = await CompanyAsync(companyId, ct);
        await tax.CheckSalesAsync(company, customer, date, lines.Select(l => new Tax.TaxLine(l.LineNo, l.GstRate, l.HsnCode)), taxInvoice, ct);
    }

    public RajexDbContext Db => db;

    public Task<Company> CompanyAsync(Guid companyId, CancellationToken ct) => purchasing.CompanyAsync(companyId, ct);

    public Task<string> NumberAsync(Guid companyId, Guid branchId, DateOnly date, string docType, string prefix, CancellationToken ct) =>
        purchasing.NumberAsync(companyId, branchId, date, docType, prefix, ct);

    public Task<Guid> SystemAccountAsync(Guid companyId, AccountSubtype subtype, CancellationToken ct) => purchasing.SystemAccountAsync(companyId, subtype, ct);

    public async Task<Branch> BranchAsync(Actor actor, Guid branchId, CancellationToken ct)
    {
        actor.RequireBranch(branchId);
        return await db.Branches.AsNoTracking().FirstOrDefaultAsync(b => b.Id == branchId && b.CompanyId == actor.CompanyId && b.IsActive, ct)
            ?? throw new BusinessRuleException("sales.branch", "Branch not found or inactive.");
    }

    public async Task<Customer> CustomerAsync(Guid companyId, Guid customerId, bool requireActive, CancellationToken ct)
    {
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == customerId && x.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("sales.customer", "Customer not found.");
        if (requireActive && !c.IsActive) throw new BusinessRuleException("sales.customer_inactive", $"Customer {c.Code} is inactive.");
        return c;
    }

    public async Task<Guid?> SalespersonAsync(Guid companyId, Guid? id, CancellationToken ct)
    {
        if (id is null) return null;
        if (!await db.Salespersons.AnyAsync(s => s.Id == id && s.CompanyId == companyId && s.IsActive, ct))
            throw new BusinessRuleException("sales.salesperson", "Salesperson not found or inactive.");
        return id;
    }

    /// <summary>Place of supply defaults to the customer's state; inter-state when it differs from the supplying branch (or company) state.</summary>
    public async Task<(string? PlaceOfSupply, bool InterState)> SupplyAsync(Guid companyId, Branch branch, Customer customer, string? placeOfSupply, CancellationToken ct)
    {
        // Overseas buyers: place of supply is outside India (96) whatever is entered.
        var pos = customer.GstTreatment == Rajex.Domain.Tax.CustomerGstTreatment.Overseas ? Rajex.Domain.Tax.TaxRules.ForeignStateCode : Clean(placeOfSupply, 2) ?? customer.StateCode;
        if (pos is not null && (pos.Length != 2 || !pos.All(char.IsDigit))) throw new BusinessRuleException("sales.place_of_supply", "Place of supply must be a two-digit state code.");
        Rajex.Domain.Tax.TaxRules.ValidateStateCode(pos, "Place of supply");
        var ours = branch.StateCode;
        if (string.IsNullOrEmpty(ours)) ours = await db.Companies.Where(c => c.Id == companyId).Select(c => c.StateCode).FirstAsync(ct);
        return (pos, Rajex.Domain.Tax.TaxRules.IsInterStateSale(customer.GstTreatment, pos, ours));
    }

    /// <summary>Sales lines credit an active income ledger.</summary>
    public async Task<Dictionary<Guid, Account>> RevenueAccountsAsync(Guid companyId, IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && list.Contains(a.Id)).ToDictionaryAsync(a => a.Id, ct);
        foreach (var id in list)
        {
            if (!accounts.TryGetValue(id, out var a)) throw new BusinessRuleException("sales.account", "Account not found.");
            if (a.IsGroup || !a.IsActive || a.Type != AccountType.Income)
                throw new BusinessRuleException("sales.account", $"{a.Code} {a.Name} cannot be used on a sales line; choose an active income ledger.");
        }
        return accounts;
    }

    /// <summary>Validates and prices one line in place.</summary>
    public static void Price(PricedLine l, int n, decimal qty, decimal rate, decimal discountPercent, decimal gstRate, bool interState, bool priceIncludesTax = false)
    {
        PurchaseRules.ValidateQuantity(qty, n);
        PurchaseRules.ValidateRate(rate, n);
        if (!PurchaseRules.StandardGstRates.Contains(gstRate) && (gstRate < 0 || gstRate > 100 || decimal.Round(gstRate, 2) != gstRate))
            throw new BusinessRuleException("gst.rate", $"Line {n}: GST rate must be between 0 and 100.");
        LineAmounts a;
        try { a = SalesRules.Price(qty, rate, discountPercent, gstRate, interState, priceIncludesTax); }
        catch (BusinessRuleException e) { throw new BusinessRuleException(e.Code, $"Line {n}: {e.Message}"); }
        l.LineNo = n; l.Quantity = qty; l.Rate = rate; l.DiscountPercent = discountPercent; l.GstRate = gstRate; l.PriceIncludesTax = priceIncludesTax;
        l.DiscountAmount = a.Discount; l.TaxableAmount = a.Taxable; l.Cgst = a.Gst.Cgst; l.Sgst = a.Gst.Sgst; l.Igst = a.Gst.Igst;
    }

    public static void Totals<TLine>(PricedDocument d, IEnumerable<TLine> lines) where TLine : PricedLine
    {
        var list = lines.ToList();
        d.DiscountAmount = list.Sum(l => l.DiscountAmount);
        d.TaxableAmount = list.Sum(l => l.TaxableAmount);
        d.Cgst = list.Sum(l => l.Cgst); d.Sgst = list.Sum(l => l.Sgst); d.Igst = list.Sum(l => l.Igst);
        d.TotalAmount = d.TaxableAmount + d.Cgst + d.Sgst + d.Igst;
    }

    /// <summary>Validates and adds priced lines (quotation/order) to a document.</summary>
    public async Task<List<TLine>> BuildLinesAsync<TLine>(Guid companyId, IReadOnlyList<SalesLineInput>? input, bool interState, Func<SalesLineInput, TLine> create, CancellationToken ct)
        where TLine : PricedLine
    {
        if (input is not { Count: > 0 }) throw new BusinessRuleException("sales.lines", "Add at least one line.");
        var items = await inventory.ItemsAsync(companyId, input.Select(l => l.ItemId), requireActive: true, ct);
        Guid? AccountOf(SalesLineInput l) => l.AccountId ?? (l.ItemId is { } i ? items[i].Item.IncomeAccountId : null);
        if (input.Any(l => AccountOf(l) is null)) throw new BusinessRuleException("sales.account", "Every line needs an income account.");
        await RevenueAccountsAsync(companyId, input.Select(l => AccountOf(l)!.Value), ct);
        var result = new List<TLine>();
        var n = 0;
        foreach (var i in input)
        {
            n++;
            var l = create(i);
            var item = i.ItemId is { } iid ? items[iid] : null;
            l.ItemId = item?.Item.Id;
            l.AccountId = AccountOf(i)!.Value;
            l.Description = Clean(i.Description, 500) ?? item?.Item.Name ?? throw new BusinessRuleException("sales.description", $"Line {n}: description is required.");
            l.HsnCode = Clean(i.HsnCode, 10) ?? item?.Item.HsnCode;
            var unit = item?.Unit(i.Uom, n);
            l.Uom = unit?.Code ?? Clean(i.Uom, 20)?.ToUpperInvariant() ?? "NOS";
            l.UnitFactor = unit?.Factor ?? 1;
            if (item is not null) item.StockQuantity(i.Quantity, unit!.Code, unit.Factor, n);
            Price(l, n, i.Quantity, i.Rate, i.DiscountPercent, i.GstRate, interState, i.PriceIncludesTax);
            result.Add(l);
        }
        return result;
    }

    // ------------------------------------------------------------------ credit control

    /// <summary>Receivable balance of the customer in the general ledger (debit-positive): invoices − receipts − credit notes + debit notes + opening balances.</summary>
    public Task<decimal> LedgerBalanceAsync(Guid companyId, Guid customerId, CancellationToken ct) =>
        (from l in db.JournalLines
         join j in db.Journals on l.JournalId equals j.Id
         join a in db.Accounts on l.AccountId equals a.Id
         where l.CompanyId == companyId && l.PartyType == PartyType.Customer && l.PartyId == customerId && a.Subtype == AccountSubtype.Receivable
               && Journal.LedgerStatuses.Contains(j.Status)
         select l.Debit - l.Credit).SumAsync(ct);

    /// <summary>Uninvoiced value of the customer's approved orders (proportional to uninvoiced quantity).</summary>
    public async Task<decimal> OpenOrderValueAsync(Guid companyId, Guid customerId, Guid? excludeOrderId, CancellationToken ct)
    {
        var lines = await (from o in db.SalesOrders
                           join l in db.SalesOrderLines on o.Id equals l.SalesOrderId
                           where o.CompanyId == companyId && o.CustomerId == customerId && o.Status == SalesOrderStatus.Approved && o.Id != excludeOrderId
                           select new { l.Quantity, l.InvoicedQuantity, Total = l.TaxableAmount + l.Cgst + l.Sgst + l.Igst }).ToListAsync(ct);
        return PurchaseRules.Money(lines.Sum(l => l.Total * (l.Quantity - l.InvoicedQuantity) / l.Quantity));
    }

    /// <summary>Null when within the limit; otherwise a note explaining the breach.</summary>
    public async Task<string?> CreditCheckAsync(Customer c, decimal amount, bool includeOpenOrders, Guid? excludeOrderId, CancellationToken ct)
    {
        if (c.CreditLimit is null) return null;
        var exposure = await LedgerBalanceAsync(c.CompanyId, c.Id, ct);
        if (includeOpenOrders) exposure += await OpenOrderValueAsync(c.CompanyId, c.Id, excludeOrderId, ct);
        return SalesRules.ExceedsCreditLimit(c.CreditLimit, exposure, amount)
            ? $"Credit limit {c.CreditLimit:0.00} exceeded: existing exposure {exposure:0.00} + this document {amount:0.00} = {exposure + amount:0.00}."
            : null;
    }

    // ------------------------------------------------------------------ guards

    /// <summary>Row lock serialising concurrent changes to one document (fixed table list).</summary>
    public Task LockAsync(string table, Guid id, CancellationToken ct) => table switch
    {
        "sales_quotations" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_quotations WHERE id = {id} FOR UPDATE", ct),
        "sales_orders" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_orders WHERE id = {id} FOR UPDATE", ct),
        "deliveries" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM deliveries WHERE id = {id} FOR UPDATE", ct),
        "sales_invoices" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_invoices WHERE id = {id} FOR UPDATE", ct),
        "customer_receipts" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customer_receipts WHERE id = {id} FOR UPDATE", ct),
        "customer_notes" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customer_notes WHERE id = {id} FOR UPDATE", ct),
        "dunning_notices" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM dunning_notices WHERE id = {id} FOR UPDATE", ct),
        "customers" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM customers WHERE id = {id} FOR UPDATE", ct),
        "sales_contracts" => db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_contracts WHERE id = {id} FOR UPDATE", ct),
        _ => throw new ArgumentOutOfRangeException(nameof(table)),
    };

    public static void EnsureNotMaker(Actor actor, SalesDocument d, string what)
    {
        if (d.CreatedBy == actor.UserId || d.SubmittedBy == actor.UserId)
            throw new ForbiddenException($"Maker-checker: you cannot approve or reject a {what} you created or submitted.");
    }

    public static void EnsureWithinLimit(Actor actor, decimal amount, string what) => PurchasingSupport.EnsureWithinLimit(actor, amount, what);

    public static string? Clean(string? s, int max) => PurchasingSupport.Clean(s, max);

    public static SalesLineView View(PricedLine l, Guid? source = null, Guid? delivery = null, decimal? delivered = null, decimal? invoiced = null, decimal? reserved = null) =>
        new(l.Id, l.LineNo, l.Description, l.HsnCode, l.AccountId, l.Quantity, l.Uom, l.Rate, l.DiscountPercent, l.DiscountAmount, l.TaxableAmount,
            l.GstRate, l.Cgst, l.Sgst, l.Igst, l.TaxableAmount + l.Cgst + l.Sgst + l.Igst, source, delivery, delivered, invoiced, l.ItemId, l.PriceIncludesTax,
            l.UnitFactor, reserved);

    public Task<Dictionary<Guid, ItemRef>> ItemsAsync(Guid companyId, IEnumerable<Guid?> ids, bool requireActive, CancellationToken ct) =>
        inventory.ItemsAsync(companyId, ids, requireActive, ct);

    public async Task<Dictionary<Guid, string>> CustomerNamesAsync(IEnumerable<Guid> ids, CancellationToken ct)
    {
        var list = ids.Distinct().ToList();
        return await db.Customers.AsNoTracking().Where(c => list.Contains(c.Id)).ToDictionaryAsync(c => c.Id, c => c.Name, ct);
    }
}
