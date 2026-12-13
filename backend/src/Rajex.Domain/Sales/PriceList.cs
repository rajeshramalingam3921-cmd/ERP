using Rajex.Domain.Common;

namespace Rajex.Domain.Sales;

public enum PriceListKind { Sales, Purchase }

/// <summary>Named price list with effective dates and optional quantity tiers (Tally-style customer/volume pricing).</summary>
public class PriceList : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public PriceListKind Kind { get; set; } = PriceListKind.Sales;
    public DateOnly? ValidFrom { get; set; }
    public DateOnly? ValidTo { get; set; }
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public List<PriceListItem> Items { get; set; } = [];
}

public class PriceListItem
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid PriceListId { get; set; }
    public Guid ItemId { get; set; }
    /// <summary>Minimum order quantity for this tier (0 or 1 for base price).</summary>
    public decimal MinQuantity { get; set; }
    public decimal Rate { get; set; }
    public decimal DiscountPercent { get; set; }
}
