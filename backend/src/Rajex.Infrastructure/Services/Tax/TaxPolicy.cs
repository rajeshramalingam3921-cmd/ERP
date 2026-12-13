using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Organization;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Tax;

/// <summary>A line as seen by the GST checks.</summary>
public record TaxLine(int LineNo, decimal GstRate, string? HsnCode);

/// <summary>
/// GST checks shared by sales and purchase documents. All statutory values (rates, thresholds, LUT) come from company
/// configuration with effective dates; nothing statutory is assumed here.
/// </summary>
public class TaxPolicy(RajexDbContext db)
{
    /// <summary>Rates allowed on a date when the company enforces its rate slabs; null when enforcement is off.</summary>
    public async Task<HashSet<decimal>?> AllowedRatesAsync(Company company, DateOnly date, CancellationToken ct)
    {
        if (!company.EnforceGstRates) return null;
        var rates = await db.GstRateSlabs.AsNoTracking()
            .Where(s => s.CompanyId == company.Id && s.EffectiveFrom <= date && (s.EffectiveTo == null || s.EffectiveTo >= date))
            .Select(s => s.Rate).ToListAsync(ct);
        return rates.ToHashSet();
    }

    private async Task CheckRatesAsync(Company company, DateOnly date, IEnumerable<TaxLine> lines, CancellationToken ct)
    {
        var allowed = await AllowedRatesAsync(company, date, ct);
        if (allowed is null) return;
        foreach (var l in lines.Where(l => !allowed.Contains(l.GstRate)))
            throw new BusinessRuleException("gst.rate_not_configured",
                $"Line {l.LineNo}: GST {l.GstRate:0.##}% is not a configured rate on {date:yyyy-MM-dd}. Allowed: {(allowed.Count == 0 ? "none configured" : string.Join(", ", allowed.Order().Select(r => $"{r:0.##}%")))}.");
    }

    public static bool LutValidOn(Company c, DateOnly date) =>
        c.LutNumber is not null && c.LutValidFrom is { } f && c.LutValidTo is { } t && f <= date && date <= t;

    /// <summary>
    /// Sales lines: configured rates; zero-rating under a valid LUT for SEZ/overseas buyers; HSN/SAC digits on tax invoices.
    /// </summary>
    public async Task CheckSalesAsync(Company company, Customer customer, DateOnly date, IEnumerable<TaxLine> lines, bool taxInvoice, CancellationToken ct)
    {
        var list = lines.ToList();
        await CheckRatesAsync(company, date, list, ct);
        if (customer.GstTreatment is CustomerGstTreatment.Sez or CustomerGstTreatment.Overseas && LutValidOn(company, date))
            foreach (var l in list.Where(l => l.GstRate != 0))
                throw new BusinessRuleException("gst.lut_zero_rated",
                    $"Line {l.LineNo}: supplies to {customer.Name} ({customer.GstTreatment}) are zero-rated under LUT {company.LutNumber}; use GST 0%.");
        if (taxInvoice)
            foreach (var l in list) TaxRules.ValidateHsn(l.HsnCode, company.MinHsnDigits, $"Line {l.LineNo}");
    }

    /// <summary>Purchase lines: configured rates; only registered suppliers can charge GST unless Reverse Charge (RCM) applies.</summary>
    public async Task CheckPurchaseAsync(Company company, Supplier supplier, DateOnly date, IEnumerable<TaxLine> lines, CancellationToken ct, bool isReverseCharge = false)
    {
        var list = lines.ToList();
        if (!isReverseCharge && !TaxRules.SupplierMayChargeGst(supplier.GstTreatment))
            foreach (var l in list.Where(l => l.GstRate != 0))
                throw new BusinessRuleException("gst.supplier_not_registered",
                    $"Line {l.LineNo}: {supplier.Name} is {supplier.GstTreatment.ToString().ToLowerInvariant()} for GST and cannot charge GST we can claim; use GST 0% and include any tax in the rate.");
        await CheckRatesAsync(company, date, list, ct);
    }
}
