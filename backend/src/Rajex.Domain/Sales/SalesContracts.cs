namespace Rajex.Domain.Sales;

public enum SalesContractStatus { Draft, PendingApproval, Active, Closed, Cancelled }

/// <summary>
/// Sales contract (quantity/rate contract): agreed quantities and prices for a customer over a validity period.
/// Sales orders release quantity against an active contract at the agreed price, discount and GST.
/// </summary>
public class SalesContract : PricedDocument
{
    public DateOnly ContractDate { get; set; }
    public DateOnly ValidFrom { get; set; }
    public DateOnly ValidTo { get; set; }
    public string? CustomerReference { get; set; }
    public SalesContractStatus Status { get; set; }
    public string? Terms { get; set; }
    public List<SalesContractLine> Lines { get; set; } = [];
}

public class SalesContractLine : PricedLine
{
    public Guid ContractId { get; set; }
    /// <summary>Quantity on approved sales orders (reserved at approval, given back when an unstarted order is cancelled).</summary>
    public decimal ReleasedQuantity { get; set; }
}
