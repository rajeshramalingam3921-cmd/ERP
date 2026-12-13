using Rajex.Domain.Common;

namespace Rajex.Domain.Accounting;

/// <summary>Foreign currency enabled for a company (company base currency is Company.BaseCurrency, default INR).</summary>
public class CompanyCurrency : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    /// <summary>ISO 4217 three-letter currency code (e.g. USD, EUR, GBP, AED).</summary>
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Symbol { get; set; } = "";
    public int DecimalPlaces { get; set; } = 2;
    public bool IsActive { get; set; } = true;
}

/// <summary>Dated exchange rate converting 1 unit of <see cref="CurrencyCode"/> into company base currency.</summary>
public class ExchangeRate : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string CurrencyCode { get; set; } = "";
    public DateOnly EffectiveDate { get; set; }
    /// <summary>Base-currency amount per 1 unit of foreign currency (e.g. 84.250000 INR per 1 USD).</summary>
    public decimal RateToBase { get; set; }
    public string? Notes { get; set; }
}
