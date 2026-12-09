using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Sales;

public record CustomerInput(
    [Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, [MaxLength(200)] string? LegalName,
    [MaxLength(15)] string? Gstin, [MaxLength(10)] string? Pan, [MaxLength(2)] string? StateCode, [MaxLength(1000)] string? BillingAddress,
    [MaxLength(1000)] string? ShippingAddress, [MaxLength(254)] string? Email, [MaxLength(30)] string? Phone, [Range(0, 365)] int PaymentTermsDays = 30,
    decimal? CreditLimit = null, Guid? ReceivableAccountId = null, Guid? SalespersonId = null, bool IsActive = true, CustomerGstTreatment? GstTreatment = null);

public record CustomerView(Guid Id, string Code, string Name, string? LegalName, string? Gstin, string? Pan, string? StateCode, string? BillingAddress,
    string? ShippingAddress, string? Email, string? Phone, int PaymentTermsDays, decimal? CreditLimit, Guid ReceivableAccountId, Guid? SalespersonId,
    bool IsActive, DateTimeOffset CreatedAt, CustomerGstTreatment GstTreatment);

/// <summary>Credit position: ledger balance + uninvoiced approved orders against the limit.</summary>
public record CustomerCredit(Guid CustomerId, decimal? CreditLimit, decimal LedgerBalance, decimal OpenOrders, decimal Exposure, decimal? Available);

public record SalespersonInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, [MaxLength(254)] string? Email,
    [MaxLength(30)] string? Phone, bool IsActive = true);
public record SalespersonView(Guid Id, string Code, string Name, string? Email, string? Phone, bool IsActive);

public partial class CustomerService(RajexDbContext db, SalesSupport support, AuditWriter audit)
{
    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")] private static partial Regex GstinRx();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
    [GeneratedRegex("^[0-9]{2}$")] private static partial Regex StateRx();

    public static CustomerView View(Customer c) => new(c.Id, c.Code, c.Name, c.LegalName, c.Gstin, c.Pan, c.StateCode, c.BillingAddress, c.ShippingAddress,
        c.Email, c.Phone, c.PaymentTermsDays, c.CreditLimit, c.ReceivableAccountId, c.SalespersonId, c.IsActive, c.CreatedAt, c.GstTreatment);

    public async Task<Paged<CustomerView>> ListAsync(Actor actor, string? search, bool? active, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersView);
        var q = db.Customers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId);
        if (active is { } a) q = q.Where(s => s.IsActive == a);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(s => EF.Functions.ILike(s.Name, t) || EF.Functions.ILike(s.Code, t) || (s.Gstin != null && EF.Functions.ILike(s.Gstin, t)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(s => s.Name).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<CustomerView>(items.Select(View).ToList(), page.SafePage, page.SafeSize, total);
    }

    public async Task<CustomerView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersView);
        return View(await db.Customers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found."));
    }

    public async Task<CustomerCredit> CreditAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersView);
        var c = await db.Customers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Customer not found.");
        var ledger = await support.LedgerBalanceAsync(c.CompanyId, c.Id, ct);
        var orders = await support.OpenOrderValueAsync(c.CompanyId, c.Id, null, ct);
        return new CustomerCredit(c.Id, c.CreditLimit, ledger, orders, ledger + orders, c.CreditLimit is { } l ? l - ledger - orders : null);
    }

    public async Task<CustomerView> SaveAsync(Actor actor, Guid? id, CustomerInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("customer.required", "Code and name are required.");
        var gstin = SalesSupport.Clean(input.Gstin, 15)?.ToUpperInvariant();
        var pan = SalesSupport.Clean(input.Pan, 10)?.ToUpperInvariant();
        var state = SalesSupport.Clean(input.StateCode, 2);
        if (gstin is not null)
        {
            if (!GstinRx().IsMatch(gstin)) throw new BusinessRuleException("customer.gstin", "GSTIN format is invalid.");
            if (state is not null && state != gstin[..2]) throw new BusinessRuleException("customer.state", "State code does not match the GSTIN.");
            state = gstin[..2];
            if (pan is not null && pan != gstin.Substring(2, 10)) throw new BusinessRuleException("customer.pan", "PAN does not match the GSTIN.");
            pan = gstin.Substring(2, 10);
        }
        if (pan is not null && !PanRx().IsMatch(pan)) throw new BusinessRuleException("customer.pan", "PAN format is invalid.");
        if (state is not null && !StateRx().IsMatch(state)) throw new BusinessRuleException("customer.state", "State code must be two digits.");
        // GST treatment: registered and SEZ buyers have a GSTIN; unregistered and overseas buyers do not.
        var treatment = input.GstTreatment ?? (gstin is null ? CustomerGstTreatment.Unregistered : CustomerGstTreatment.Registered);
        if (!Enum.IsDefined(treatment)) throw new BusinessRuleException("customer.gst_treatment", "Unknown GST treatment.");
        if (treatment is CustomerGstTreatment.Registered or CustomerGstTreatment.Sez && gstin is null)
            throw new BusinessRuleException("customer.gstin_required", $"A {(treatment == CustomerGstTreatment.Sez ? "SEZ" : "registered")} customer needs a GSTIN.");
        if (treatment is CustomerGstTreatment.Unregistered or CustomerGstTreatment.Overseas && gstin is not null)
            throw new BusinessRuleException("customer.gstin_not_allowed", $"An {treatment.ToString().ToLowerInvariant()} customer has no GSTIN; choose Registered or SEZ.");
        if (treatment == CustomerGstTreatment.Overseas)
        {
            if (state is not null && state != TaxRules.ForeignStateCode) throw new BusinessRuleException("customer.state", "An overseas customer's state code is 96 (foreign country).");
            state = TaxRules.ForeignStateCode;
        }
        TaxRules.ValidateStateCode(state, "State code");
        if (input.CreditLimit is { } cl && (cl < 0 || decimal.Round(cl, 2) != cl || cl > JournalRules.MaxLineAmount))
            throw new BusinessRuleException("customer.credit_limit", "Credit limit must be zero or more with at most 2 decimals (leave empty for no limit).");

        if (await db.Customers.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Code == code && s.Id != id, ct))
            throw new ConflictException("customer.duplicate_code", $"Customer code '{code}' is already used.");
        if (gstin is not null && await db.Customers.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Gstin == gstin && s.Id != id, ct))
            throw new ConflictException("customer.duplicate_gstin", $"Another customer already has GSTIN {gstin}.");
        var salesperson = await support.SalespersonAsync(actor.CompanyId, input.SalespersonId, ct);

        Guid receivable;
        if (input.ReceivableAccountId is { } ra)
        {
            var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == ra && a.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("customer.receivable_account", "Receivable account not found.");
            if (acc.Subtype != AccountSubtype.Receivable || acc.IsGroup || !acc.IsActive)
                throw new BusinessRuleException("customer.receivable_account", "The receivable account must be an active receivables ledger.");
            receivable = acc.Id;
        }
        else
        {
            receivable = await db.Accounts.Where(a => a.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.Receivable && !a.IsGroup && a.IsActive)
                .OrderBy(a => a.Code).Select(a => a.Id).FirstOrDefaultAsync(ct);
            if (receivable == Guid.Empty) throw new BusinessRuleException("customer.receivable_account", "No active receivables ledger exists.");
        }

        Customer c;
        object? before = null;
        if (id is null) { c = new Customer { CompanyId = actor.CompanyId }; db.Customers.Add(c); }
        else
        {
            c = await db.Customers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Customer not found.");
            if (c.ReceivableAccountId != receivable && await db.JournalLines.AnyAsync(l => l.CompanyId == actor.CompanyId && l.PartyId == c.Id, ct))
                throw new BusinessRuleException("customer.receivable_account_in_use", "The receivable account cannot change after the customer has ledger entries.");
            before = new { c.CreditLimit, c.PaymentTermsDays, c.IsActive };
        }
        c.Code = code; c.Name = input.Name.Trim(); c.LegalName = SalesSupport.Clean(input.LegalName, 200); c.Gstin = gstin; c.Pan = pan; c.StateCode = state;
        c.BillingAddress = SalesSupport.Clean(input.BillingAddress, 1000); c.ShippingAddress = SalesSupport.Clean(input.ShippingAddress, 1000);
        c.Email = SalesSupport.Clean(input.Email, 254); c.Phone = SalesSupport.Clean(input.Phone, 30); c.PaymentTermsDays = input.PaymentTermsDays;
        c.CreditLimit = input.CreditLimit; c.ReceivableAccountId = receivable; c.SalespersonId = salesperson; c.IsActive = input.IsActive;
        c.GstTreatment = treatment;
        // Credit limit changes are audited with the previous value.
        audit.Add(actor.CompanyId, id is null ? "customer.created" : "customer.updated", nameof(Customer), c.Id,
            new { c.Code, c.Name, c.Gstin, c.GstTreatment, c.CreditLimit, c.PaymentTermsDays, c.IsActive, before });
        await db.SaveChangesAsync(ct);
        return View(c);
    }

    // ------------------------------------------------------------------ salespersons

    public async Task<List<SalespersonView>> SalespersonsAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersView);
        return await db.Salespersons.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.Name)
            .Select(s => new SalespersonView(s.Id, s.Code, s.Name, s.Email, s.Phone, s.IsActive)).ToListAsync(ct);
    }

    public async Task<SalespersonView> SaveSalespersonAsync(Actor actor, Guid? id, SalespersonInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.CustomersManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("salesperson.required", "Code and name are required.");
        if (await db.Salespersons.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Code == code && s.Id != id, ct))
            throw new ConflictException("salesperson.duplicate_code", $"Salesperson code '{code}' is already used.");
        Salesperson s;
        if (id is null) { s = new Salesperson { CompanyId = actor.CompanyId }; db.Salespersons.Add(s); }
        else s = await db.Salespersons.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Salesperson not found.");
        s.Code = code; s.Name = input.Name.Trim(); s.Email = SalesSupport.Clean(input.Email, 254); s.Phone = SalesSupport.Clean(input.Phone, 30); s.IsActive = input.IsActive;
        audit.Add(actor.CompanyId, id is null ? "salesperson.created" : "salesperson.updated", nameof(Salesperson), s.Id, new { s.Code, s.Name, s.IsActive });
        await db.SaveChangesAsync(ct);
        return new SalespersonView(s.Id, s.Code, s.Name, s.Email, s.Phone, s.IsActive);
    }
}
