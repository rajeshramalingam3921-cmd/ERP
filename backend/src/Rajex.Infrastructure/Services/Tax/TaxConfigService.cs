using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Tax;

public record TaxSettingsView(bool EnforceGstRates, int MinHsnDigits, decimal? B2clThreshold, string? LutNumber, DateOnly? LutValidFrom,
    DateOnly? LutValidTo, bool TdsRoundToRupee);
public record TaxSettingsInput(bool EnforceGstRates, int MinHsnDigits, decimal? B2clThreshold, [MaxLength(50)] string? LutNumber,
    DateOnly? LutValidFrom, DateOnly? LutValidTo, bool TdsRoundToRupee = true);

public record GstRateSlabInput(decimal Rate, [MaxLength(200)] string? Description, DateOnly EffectiveFrom, DateOnly? EffectiveTo);
public record GstRateSlabView(Guid Id, decimal Rate, string? Description, DateOnly EffectiveFrom, DateOnly? EffectiveTo);
public record GstRatesOn(DateOnly Date, bool Enforced, IReadOnlyList<decimal> Rates);

public record TdsRateInput(DateOnly EffectiveFrom, DateOnly? EffectiveTo, decimal RateIndividual, decimal RateOther, decimal RateNoPan,
    decimal? SingleThreshold, decimal? AggregateThreshold);
public record TdsSectionInput([Required, MaxLength(20)] string Code, [Required, MaxLength(200)] string Name, TdsThresholdMode ThresholdMode,
    Guid? PayableAccountId, [Required, MinLength(1), MaxLength(50)] List<TdsRateInput> Rates, bool IsActive = true);
public record TdsRateView(Guid Id, DateOnly EffectiveFrom, DateOnly? EffectiveTo, decimal RateIndividual, decimal RateOther, decimal RateNoPan,
    decimal? SingleThreshold, decimal? AggregateThreshold);
public record TdsSectionView(Guid Id, string Code, string Name, TdsThresholdMode ThresholdMode, Guid? PayableAccountId, bool IsActive, IReadOnlyList<TdsRateView> Rates);

/// <summary>Company tax configuration: settings, GST rate slabs and TDS sections, each change audited.</summary>
public class TaxConfigService(RajexDbContext db, AuditWriter audit)
{
    private static void RequireLookup(Actor actor)
    {
        if (!actor.Has(Permissions.TaxView) && !actor.Has(Permissions.SuppliersView) && !actor.Has(Permissions.PurchaseView) && !actor.Has(Permissions.SalesView))
            actor.Require(Permissions.TaxView);
    }

    public async Task<TaxSettingsView> SettingsAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var c = await db.Companies.AsNoTracking().FirstAsync(x => x.Id == actor.CompanyId, ct);
        return new(c.EnforceGstRates, c.MinHsnDigits, c.B2clThreshold, c.LutNumber, c.LutValidFrom, c.LutValidTo, c.TdsRoundToRupee);
    }

    public async Task<TaxSettingsView> UpdateSettingsAsync(Actor actor, TaxSettingsInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxManage);
        if (input.MinHsnDigits is not (0 or 4 or 6 or 8)) throw new BusinessRuleException("tax.hsn_digits", "Minimum HSN digits must be 0 (optional), 4, 6 or 8.");
        if (input.B2clThreshold is { } b && (b <= 0 || decimal.Round(b, 2) != b)) throw new BusinessRuleException("tax.b2cl", "The B2C-large threshold must be a positive amount.");
        var lut = PurchasingSupport.Clean(input.LutNumber, 50);
        if (lut is not null && (input.LutValidFrom is null || input.LutValidTo is null || input.LutValidTo < input.LutValidFrom))
            throw new BusinessRuleException("tax.lut", "An LUT needs a validity period (from and to).");
        if (input.EnforceGstRates && !await db.GstRateSlabs.AnyAsync(s => s.CompanyId == actor.CompanyId, ct))
            throw new BusinessRuleException("tax.no_rates", "Add the GST rate slabs before enforcing them.");
        var c = await db.Companies.FirstAsync(x => x.Id == actor.CompanyId, ct);
        var before = new { c.EnforceGstRates, c.MinHsnDigits, c.B2clThreshold, c.LutNumber, c.LutValidFrom, c.LutValidTo, c.TdsRoundToRupee };
        c.EnforceGstRates = input.EnforceGstRates; c.MinHsnDigits = input.MinHsnDigits; c.B2clThreshold = input.B2clThreshold;
        c.LutNumber = lut; c.LutValidFrom = lut is null ? null : input.LutValidFrom; c.LutValidTo = lut is null ? null : input.LutValidTo;
        c.TdsRoundToRupee = input.TdsRoundToRupee;
        audit.Add(c.Id, "tax.settings_updated", "Company", c.Id, new { before, after = input });
        await db.SaveChangesAsync(ct);
        return new(c.EnforceGstRates, c.MinHsnDigits, c.B2clThreshold, c.LutNumber, c.LutValidFrom, c.LutValidTo, c.TdsRoundToRupee);
    }

    // ------------------------------------------------------------------ GST rate slabs

    public async Task<List<GstRateSlabView>> GstRatesAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        return await db.GstRateSlabs.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.Rate).ThenBy(s => s.EffectiveFrom)
            .Select(s => new GstRateSlabView(s.Id, s.Rate, s.Description, s.EffectiveFrom, s.EffectiveTo)).ToListAsync(ct);
    }

    /// <summary>Rates valid on a date (for line pickers) and whether they are enforced.</summary>
    public async Task<GstRatesOn> GstRatesOnAsync(Actor actor, DateOnly date, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var enforced = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.EnforceGstRates).FirstAsync(ct);
        var rates = await db.GstRateSlabs.AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId && s.EffectiveFrom <= date && (s.EffectiveTo == null || s.EffectiveTo >= date))
            .Select(s => s.Rate).Distinct().OrderBy(r => r).ToListAsync(ct);
        return new GstRatesOn(date, enforced, rates);
    }

    public async Task<GstRateSlabView> SaveGstRateAsync(Actor actor, Guid? id, GstRateSlabInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxManage);
        if (input.Rate < 0 || input.Rate > 100 || decimal.Round(input.Rate, 2) != input.Rate)
            throw new BusinessRuleException("gst.rate", "GST rate must be between 0 and 100 with at most 2 decimals.");
        if (input.EffectiveTo is { } to && to < input.EffectiveFrom) throw new BusinessRuleException("tax.dates", "Effective-to cannot be before effective-from.");
        GstRateSlab s;
        if (id is null) { s = new GstRateSlab { CompanyId = actor.CompanyId, Rate = input.Rate, EffectiveFrom = input.EffectiveFrom }; db.GstRateSlabs.Add(s); }
        else
        {
            s = await db.GstRateSlabs.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct) ?? throw new NotFoundException("GST rate not found.");
            // Rate and start date identify the slab; close it and add a new one instead of rewriting history.
            if (s.Rate != input.Rate || s.EffectiveFrom != input.EffectiveFrom)
                throw new BusinessRuleException("gst.rate_immutable", "The rate and its start date cannot change; set an end date and add a new slab.");
        }
        var others = await db.GstRateSlabs.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId && x.Rate == input.Rate && x.Id != s.Id).ToListAsync(ct);
        if (others.Any(o => TaxRules.Overlaps(o.EffectiveFrom, o.EffectiveTo, input.EffectiveFrom, input.EffectiveTo)))
            throw new ConflictException("gst.rate_overlap", $"GST {input.Rate:0.##}% already has a slab covering part of this period.");
        s.Description = PurchasingSupport.Clean(input.Description, 200); s.EffectiveTo = input.EffectiveTo;
        audit.Add(actor.CompanyId, id is null ? "gst_rate.created" : "gst_rate.updated", nameof(GstRateSlab), s.Id, new { s.Rate, s.EffectiveFrom, s.EffectiveTo });
        await db.SaveChangesAsync(ct);
        return new(s.Id, s.Rate, s.Description, s.EffectiveFrom, s.EffectiveTo);
    }

    // ------------------------------------------------------------------ TDS sections

    private static TdsSectionView View(TdsSection s) => new(s.Id, s.Code, s.Name, s.ThresholdMode, s.PayableAccountId, s.IsActive,
        s.Rates.OrderBy(r => r.EffectiveFrom).Select(r => new TdsRateView(r.Id, r.EffectiveFrom, r.EffectiveTo, r.RateIndividual, r.RateOther, r.RateNoPan,
            r.SingleThreshold, r.AggregateThreshold)).ToList());

    public async Task<List<TdsSectionView>> TdsSectionsAsync(Actor actor, CancellationToken ct = default)
    {
        RequireLookup(actor);
        var list = await db.TdsSections.AsNoTracking().Include(s => s.Rates).Where(s => s.CompanyId == actor.CompanyId).OrderBy(s => s.Code).ToListAsync(ct);
        return list.Select(View).ToList();
    }

    public async Task<TdsSectionView> SaveTdsSectionAsync(Actor actor, Guid? id, TdsSectionInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.TaxManage);
        var code = input.Code.Trim().ToUpperInvariant();
        if (code.Length == 0 || string.IsNullOrWhiteSpace(input.Name)) throw new BusinessRuleException("tds.required", "Code and name are required.");
        if (!Enum.IsDefined(input.ThresholdMode)) throw new BusinessRuleException("tds.mode", "Unknown threshold mode.");
        if (input.Rates is not { Count: > 0 }) throw new BusinessRuleException("tds.rates", "Add at least one dated rate.");
        foreach (var r in input.Rates)
        {
            TaxRules.ValidatePercent(r.RateIndividual, "Rate (individual/HUF)");
            TaxRules.ValidatePercent(r.RateOther, "Rate (others)");
            TaxRules.ValidatePercent(r.RateNoPan, "Rate without PAN");
            if (r.EffectiveTo is { } to && to < r.EffectiveFrom) throw new BusinessRuleException("tax.dates", "Effective-to cannot be before effective-from.");
            if (r.SingleThreshold is < 0 || r.AggregateThreshold is < 0) throw new BusinessRuleException("tds.threshold", "Thresholds cannot be negative.");
            if (input.ThresholdMode == TdsThresholdMode.ExcessOverThreshold && r.AggregateThreshold is null)
                throw new BusinessRuleException("tds.threshold", "This threshold mode needs a yearly threshold.");
        }
        var sorted = input.Rates.OrderBy(r => r.EffectiveFrom).ToList();
        for (var i = 1; i < sorted.Count; i++)
            if (TaxRules.Overlaps(sorted[i - 1].EffectiveFrom, sorted[i - 1].EffectiveTo, sorted[i].EffectiveFrom, sorted[i].EffectiveTo))
                throw new BusinessRuleException("tds.rate_overlap", $"Rates from {sorted[i - 1].EffectiveFrom:yyyy-MM-dd} and {sorted[i].EffectiveFrom:yyyy-MM-dd} overlap; close the earlier one first.");
        if (input.PayableAccountId is { } pa)
        {
            var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == pa && a.CompanyId == actor.CompanyId, ct)
                ?? throw new BusinessRuleException("tds.account", "TDS payable account not found.");
            if (acc.Subtype != AccountSubtype.TdsPayable || acc.IsGroup || !acc.IsActive)
                throw new BusinessRuleException("tds.account", "The TDS payable account must be an active ledger classified as TdsPayable.");
        }
        if (await db.TdsSections.AnyAsync(s => s.CompanyId == actor.CompanyId && s.Code == code && s.Id != id, ct))
            throw new ConflictException("tds.duplicate_code", $"TDS section '{code}' already exists.");

        TdsSection s;
        if (id is null) { s = new TdsSection { CompanyId = actor.CompanyId }; db.TdsSections.Add(s); }
        else
        {
            s = await db.TdsSections.Include(x => x.Rates).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
                ?? throw new NotFoundException("TDS section not found.");
            db.TdsSectionRates.RemoveRange(s.Rates);
            s.Rates.Clear();
        }
        s.Code = code; s.Name = input.Name.Trim(); s.ThresholdMode = input.ThresholdMode; s.PayableAccountId = input.PayableAccountId; s.IsActive = input.IsActive;
        foreach (var r in sorted)
            s.Rates.Add(new TdsSectionRate { TdsSectionId = s.Id, EffectiveFrom = r.EffectiveFrom, EffectiveTo = r.EffectiveTo, RateIndividual = r.RateIndividual,
                RateOther = r.RateOther, RateNoPan = r.RateNoPan, SingleThreshold = r.SingleThreshold, AggregateThreshold = r.AggregateThreshold });
        // Every bill keeps the rate it was deducted at, so changing rates never alters posted history.
        audit.Add(actor.CompanyId, id is null ? "tds_section.created" : "tds_section.updated", nameof(TdsSection), s.Id, new { s.Code, s.ThresholdMode, rates = input.Rates });
        await db.SaveChangesAsync(ct);
        return View(s);
    }
}
