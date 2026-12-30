using Rajex.Domain.Common;

namespace Rajex.Domain.Tax;

public record TdsComputation(decimal Base, decimal Rate, decimal Amount, string Reason);

/// <summary>Pure GST/TDS rules. Statutory rates and thresholds are never coded here: they come from company configuration.</summary>
public static class TaxRules
{
    /// <summary>GST state and UT codes (plus 96 foreign country, 97 other territory, 99 centre jurisdiction).</summary>
    public static readonly IReadOnlyDictionary<string, string> StateCodes = new Dictionary<string, string>
    {
        ["01"] = "Jammu and Kashmir", ["02"] = "Himachal Pradesh", ["03"] = "Punjab", ["04"] = "Chandigarh", ["05"] = "Uttarakhand",
        ["06"] = "Haryana", ["07"] = "Delhi", ["08"] = "Rajasthan", ["09"] = "Uttar Pradesh", ["10"] = "Bihar", ["11"] = "Sikkim",
        ["12"] = "Arunachal Pradesh", ["13"] = "Nagaland", ["14"] = "Manipur", ["15"] = "Mizoram", ["16"] = "Tripura", ["17"] = "Meghalaya",
        ["18"] = "Assam", ["19"] = "West Bengal", ["20"] = "Jharkhand", ["21"] = "Odisha", ["22"] = "Chhattisgarh", ["23"] = "Madhya Pradesh",
        ["24"] = "Gujarat", ["26"] = "Dadra and Nagar Haveli and Daman and Diu", ["27"] = "Maharashtra", ["29"] = "Karnataka", ["30"] = "Goa",
        ["31"] = "Lakshadweep", ["32"] = "Kerala", ["33"] = "Tamil Nadu", ["34"] = "Puducherry", ["35"] = "Andaman and Nicobar Islands",
        ["36"] = "Telangana", ["37"] = "Andhra Pradesh", ["38"] = "Ladakh", ["96"] = "Foreign country", ["97"] = "Other territory",
        ["99"] = "Centre jurisdiction",
    };

    public const string ForeignStateCode = "96";

    public static void ValidateStateCode(string? code, string field)
    {
        if (code is null) return;
        if (!StateCodes.ContainsKey(code)) throw new BusinessRuleException("gst.state_code", $"{field} '{code}' is not a valid GST state code.");
    }

    /// <summary>"33-Tamil Nadu": a tax invoice names the state of the place of supply, not its code alone (CGST rule 46).</summary>
    public static string? State(string? code) => code is not null && StateCodes.TryGetValue(code, out var name) ? $"{code}-{name}" : code;

    /// <summary>HSN/SAC: digits only, 4, 6 or 8 long; at least <paramref name="minDigits"/> digits when the company requires it (0 = optional).</summary>
    public static string? ValidateHsn(string? hsn, int minDigits, string where)
    {
        var h = string.IsNullOrWhiteSpace(hsn) ? null : hsn.Trim();
        if (h is null)
        {
            if (minDigits > 0) throw new BusinessRuleException("gst.hsn_required", $"{where}: an HSN/SAC code of at least {minDigits} digits is required.");
            return null;
        }
        if (!h.All(char.IsDigit) || h.Length is not (4 or 6 or 8))
            throw new BusinessRuleException("gst.hsn", $"{where}: HSN/SAC '{h}' must be 4, 6 or 8 digits.");
        if (h.Length < minDigits) throw new BusinessRuleException("gst.hsn_digits", $"{where}: HSN/SAC '{h}' needs at least {minDigits} digits.");
        return h;
    }

    /// <summary>SEZ and overseas customers are always inter-state (IGST); otherwise compare place of supply with our state.</summary>
    public static bool IsInterStateSale(CustomerGstTreatment treatment, string? placeOfSupply, string? ourState) =>
        treatment is CustomerGstTreatment.Sez or CustomerGstTreatment.Overseas
        || (!string.IsNullOrEmpty(placeOfSupply) && !string.IsNullOrEmpty(ourState) && placeOfSupply != ourState);

    /// <summary>Only registered suppliers may charge GST that we can book as input tax.</summary>
    public static bool SupplierMayChargeGst(SupplierGstTreatment t) => t == SupplierGstTreatment.Registered;

    public static bool IsActiveOn(DateOnly from, DateOnly? to, DateOnly date) => from <= date && (to is null || date <= to);

    public static void ValidatePercent(decimal rate, string field)
    {
        if (rate < 0 || rate > 100 || decimal.Round(rate, 3) != rate)
            throw new BusinessRuleException("tds.rate", $"{field} must be between 0 and 100 with at most 3 decimals.");
    }

    public static TdsSectionRate? RateOn(IEnumerable<TdsSectionRate> rates, DateOnly date) =>
        rates.Where(r => IsActiveOn(r.EffectiveFrom, r.EffectiveTo, date)).OrderByDescending(r => r.EffectiveFrom).FirstOrDefault();

    /// <summary>Overlapping validity periods for the same thing are ambiguous and refused.</summary>
    public static bool Overlaps(DateOnly aFrom, DateOnly? aTo, DateOnly bFrom, DateOnly? bTo) =>
        aFrom <= (bTo ?? DateOnly.MaxValue) && bFrom <= (aTo ?? DateOnly.MaxValue);

    public static decimal ApplicableRate(TdsSectionRate r, DeducteeType type, bool hasPan) =>
        !hasPan ? r.RateNoPan : type == DeducteeType.IndividualOrHuf ? r.RateIndividual : r.RateOther;

    /// <summary>
    /// TDS on one transaction. <paramref name="aggregateBefore"/> is the year's total of earlier posted amounts for the same
    /// deductee and section; <paramref name="undeductedBefore"/> is the part of it on which no TDS has been deducted yet.
    /// </summary>
    public static TdsComputation Compute(TdsThresholdMode mode, TdsSectionRate r, DeducteeType type, bool hasPan, decimal amount,
        decimal aggregateBefore, decimal undeductedBefore, bool roundToRupee)
    {
        if (amount < 0) throw new ArgumentOutOfRangeException(nameof(amount));
        var rate = ApplicableRate(r, type, hasPan);
        decimal Round(decimal v) => roundToRupee ? decimal.Round(v, 0, MidpointRounding.AwayFromZero) : decimal.Round(v, 2, MidpointRounding.AwayFromZero);
        var after = aggregateBefore + amount;
        if (mode == TdsThresholdMode.ExcessOverThreshold)
        {
            var t = r.AggregateThreshold ?? 0;
            var basis = Math.Max(0, after - t) - Math.Max(0, aggregateBefore - t);
            return basis <= 0
                ? new TdsComputation(0, rate, 0, $"Year's total {after:0.00} is within the threshold of {t:0.00}.")
                : new TdsComputation(basis, rate, Round(basis * rate / 100m), $"On {basis:0.00} above the year's threshold of {t:0.00}.");
        }
        var single = r.SingleThreshold is { } s && amount > s;
        var aggregate = r.AggregateThreshold is { } a && after > a;
        var noThreshold = r.SingleThreshold is null && r.AggregateThreshold is null;
        if (!single && !aggregate && !noThreshold)
            return new TdsComputation(0, rate, 0, "Below the single-transaction and yearly thresholds.");
        // Once the yearly threshold is crossed, earlier amounts of the year that escaped TDS are caught up now.
        var b = amount + (aggregate ? undeductedBefore : 0);
        var why = noThreshold ? "No threshold configured." : aggregate ? (undeductedBefore > 0 ? $"Yearly threshold crossed; includes {undeductedBefore:0.00} of earlier bills." : "Yearly threshold crossed.") : "Single transaction above the threshold.";
        return new TdsComputation(b, rate, Round(b * rate / 100m), why);
    }
}
