using System.ComponentModel.DataAnnotations;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Purchasing;

public record SupplierInput(
    [Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, [MaxLength(200)] string? LegalName,
    [MaxLength(15)] string? Gstin, [MaxLength(10)] string? Pan, [MaxLength(2)] string? StateCode, [MaxLength(1000)] string? Address,
    [MaxLength(254)] string? Email, [MaxLength(30)] string? Phone, [Range(0, 365)] int PaymentTermsDays = 30,
    Guid? PayableAccountId = null, bool IsActive = true, SupplierGstTreatment? GstTreatment = null, DeducteeType? DeducteeType = null,
    Guid? TdsSectionId = null);

public record SupplierView(Guid Id, string Code, string Name, string? LegalName, string? Gstin, string? Pan, string? StateCode, string? Address,
    string? Email, string? Phone, int PaymentTermsDays, Guid PayableAccountId, bool IsActive, DateTimeOffset CreatedAt,
    SupplierGstTreatment GstTreatment, DeducteeType DeducteeType, Guid? TdsSectionId);

public partial class SupplierService(RajexDbContext db, AuditWriter audit)
{
    [GeneratedRegex("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$")] private static partial Regex GstinRx();
    [GeneratedRegex("^[A-Z]{5}[0-9]{4}[A-Z]$")] private static partial Regex PanRx();
    [GeneratedRegex("^[0-9]{2}$")] private static partial Regex StateRx();

    public static SupplierView View(Supplier s) => new(s.Id, s.Code, s.Name, s.LegalName, s.Gstin, s.Pan, s.StateCode, s.Address, s.Email, s.Phone,
        s.PaymentTermsDays, s.PayableAccountId, s.IsActive, s.CreatedAt, s.GstTreatment, s.DeducteeType, s.TdsSectionId);

    public async Task<Paged<SupplierView>> ListAsync(Actor actor, string? search, bool? active, PageRequest page, CancellationToken ct = default)
    {
        actor.Require(Permissions.SuppliersView);
        var q = db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId);
        if (active is { } a) q = q.Where(s => s.IsActive == a);
        if (!string.IsNullOrWhiteSpace(search))
        {
            var t = $"%{search.Trim()}%";
            q = q.Where(s => EF.Functions.ILike(s.Name, t) || EF.Functions.ILike(s.Code, t) || (s.Gstin != null && EF.Functions.ILike(s.Gstin, t)));
        }
        var total = await q.CountAsync(ct);
        var items = await q.OrderBy(s => s.Name).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<SupplierView>(items.Select(View).ToList(), page.SafePage, page.SafeSize, total);
    }

    public async Task<SupplierView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SuppliersView);
        return View(await db.Suppliers.AsNoTracking().FirstOrDefaultAsync(s => s.Id == id && s.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Supplier not found."));
    }

    public async Task<SupplierView> SaveAsync(Actor actor, Guid? id, SupplierInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SuppliersManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("supplier.required", "Code and name are required.");
        var gstin = PurchasingSupport.Clean(input.Gstin, 15)?.ToUpperInvariant();
        var pan = PurchasingSupport.Clean(input.Pan, 10)?.ToUpperInvariant();
        var state = PurchasingSupport.Clean(input.StateCode, 2);
        if (gstin is not null)
        {
            if (!GstinRx().IsMatch(gstin)) throw new BusinessRuleException("supplier.gstin", "GSTIN format is invalid.");
            // The GSTIN embeds the state code and PAN; keep them consistent.
            if (state is not null && state != gstin[..2]) throw new BusinessRuleException("supplier.state", "State code does not match the GSTIN.");
            state = gstin[..2];
            if (pan is not null && pan != gstin.Substring(2, 10)) throw new BusinessRuleException("supplier.pan", "PAN does not match the GSTIN.");
            pan = gstin.Substring(2, 10);
        }
        if (pan is not null && !PanRx().IsMatch(pan)) throw new BusinessRuleException("supplier.pan", "PAN format is invalid.");
        if (state is not null && !StateRx().IsMatch(state)) throw new BusinessRuleException("supplier.state", "State code must be two digits.");
        // GST treatment: registered and composition suppliers have a GSTIN; unregistered and overseas suppliers do not.
        var treatment = input.GstTreatment ?? (gstin is null ? SupplierGstTreatment.Unregistered : SupplierGstTreatment.Registered);
        if (!Enum.IsDefined(treatment)) throw new BusinessRuleException("supplier.gst_treatment", "Unknown GST treatment.");
        if (treatment is SupplierGstTreatment.Registered or SupplierGstTreatment.Composition && gstin is null)
            throw new BusinessRuleException("supplier.gstin_required", $"A {treatment.ToString().ToLowerInvariant()} supplier needs a GSTIN.");
        if (treatment is SupplierGstTreatment.Unregistered or SupplierGstTreatment.Overseas && gstin is not null)
            throw new BusinessRuleException("supplier.gstin_not_allowed", $"An {treatment.ToString().ToLowerInvariant()} supplier has no GSTIN; choose Registered or Composition.");
        if (treatment == SupplierGstTreatment.Overseas)
        {
            if (state is not null && state != TaxRules.ForeignStateCode) throw new BusinessRuleException("supplier.state", "An overseas supplier's state code is 96 (foreign country).");
            state = TaxRules.ForeignStateCode;
        }
        TaxRules.ValidateStateCode(state, "State code");
        var deductee = input.DeducteeType ?? DeducteeType.Other;
        if (!Enum.IsDefined(deductee)) throw new BusinessRuleException("supplier.deductee_type", "Unknown deductee type.");
        if (input.TdsSectionId is { } tsid && !await db.TdsSections.AnyAsync(t => t.Id == tsid && t.CompanyId == actor.CompanyId && t.IsActive, ct))
            throw new BusinessRuleException("supplier.tds_section", "TDS section not found or inactive.");

        if (await db.Suppliers.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Code == code && s.Id != id, ct))
            throw new ConflictException("supplier.duplicate_code", $"Supplier code '{code}' is already used.");
        if (gstin is not null && await db.Suppliers.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Gstin == gstin && s.Id != id, ct))
            throw new ConflictException("supplier.duplicate_gstin", $"Another supplier already has GSTIN {gstin}.");

        Guid payable;
        if (input.PayableAccountId is { } pa)
        {
            var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == pa && a.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("supplier.payable_account", "Payable account not found.");
            if (acc.Subtype != AccountSubtype.Payable || acc.IsGroup || !acc.IsActive)
                throw new BusinessRuleException("supplier.payable_account", "The payable account must be an active payables ledger.");
            payable = acc.Id;
        }
        else
        {
            payable = await db.Accounts.Where(a => a.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.Payable && !a.IsGroup && a.IsActive)
                .OrderBy(a => a.Code).Select(a => a.Id).FirstOrDefaultAsync(ct);
            if (payable == Guid.Empty) throw new BusinessRuleException("supplier.payable_account", "No active payables ledger exists.");
        }

        Supplier s;
        if (id is null) { s = new Supplier { CompanyId = actor.CompanyId }; db.Suppliers.Add(s); }
        else
        {
            s = await db.Suppliers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("Supplier not found.");
            // Changing the control account would split the supplier's balance across ledgers.
            if (s.PayableAccountId != payable && await db.JournalLines.AnyAsync(l => l.CompanyId == actor.CompanyId && l.PartyId == s.Id, ct))
                throw new BusinessRuleException("supplier.payable_account_in_use", "The payable account cannot change after the supplier has ledger entries.");
        }
        s.Code = code; s.Name = input.Name.Trim(); s.LegalName = PurchasingSupport.Clean(input.LegalName, 200); s.Gstin = gstin; s.Pan = pan;
        s.StateCode = state; s.Address = PurchasingSupport.Clean(input.Address, 1000); s.Email = PurchasingSupport.Clean(input.Email, 254);
        s.Phone = PurchasingSupport.Clean(input.Phone, 30); s.PaymentTermsDays = input.PaymentTermsDays; s.PayableAccountId = payable; s.IsActive = input.IsActive;
        s.GstTreatment = treatment; s.DeducteeType = deductee; s.TdsSectionId = input.TdsSectionId;
        audit.Add(actor.CompanyId, id is null ? "supplier.created" : "supplier.updated", nameof(Supplier), s.Id, new { s.Code, s.Name, s.Gstin, s.IsActive, s.GstTreatment, s.DeducteeType, s.TdsSectionId });
        await db.SaveChangesAsync(ct);
        return View(s);
    }
}
