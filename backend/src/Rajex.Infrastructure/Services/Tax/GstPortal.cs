using Rajex.Domain.Tax;

namespace Rajex.Infrastructure.Services.Tax;

public record EInvoiceParty(string? Gstin, string LegalName, string? Address, string? StateCode);
public record EInvoiceItem(int SlNo, string Description, bool IsService, string? HsnCode, decimal Quantity, string Unit, decimal UnitPrice, decimal Discount,
    decimal AssessableValue, decimal GstRate, decimal Cgst, decimal Sgst, decimal Igst, decimal Total);
/// <summary>
/// The invoice as the e-invoice system needs it, in our own neutral shape. A provider adapter maps it to the official schema version
/// it supports and applies that schema's own limits (field lengths, code lists); none of those are assumed here.
/// </summary>
public record EInvoiceDocument(Guid InvoiceId, string SupplyType, string DocumentType, string DocumentNumber, DateOnly DocumentDate, EInvoiceParty Seller,
    EInvoiceParty Buyer, string? PlaceOfSupply, bool IsInterState, IReadOnlyList<EInvoiceItem> Items, decimal AssessableValue, decimal Cgst, decimal Sgst, decimal Igst,
    decimal TotalValue);
public record IrnResult(string Irn, string AckNumber, DateTimeOffset AckDate, string? SignedQrCode);

public record EwayBillTransport(TransportMode Mode, int DistanceKm, string? TransporterId, string? TransporterName, string? VehicleNumber,
    string? TransportDocumentNumber, DateOnly? TransportDocumentDate);
public record EwayBillRequest(EInvoiceDocument Document, string? Irn, EwayBillTransport Transport);
public record EwayBillResult(string Number, DateTimeOffset Date, DateTimeOffset? ValidUntil);

/// <summary>
/// A refusal or failure from the provider. <see cref="Rejected"/>: the request was refused on its data (safe to correct and retry);
/// otherwise the outcome is unknown or the service failed.
/// </summary>
public class GstPortalException(string code, string message, bool rejected) : Exception(message)
{
    public string Code { get; } = code;
    public bool Rejected { get; } = rejected;
}

/// <summary>
/// An authorised e-invoice / e-way bill service (the government portal through a registered GSP, or the direct API with the
/// taxpayer's own credentials). Implementations hold their credentials in configuration, never in source control.
/// </summary>
public interface IGstPortalProvider
{
    string Name { get; }
    bool IsConfigured { get; }
    /// <summary>Schema-level problems the provider can see before calling (e.g. field lengths in its schema version).</summary>
    IReadOnlyList<string> Validate(EInvoiceDocument document);
    Task<IrnResult> GenerateIrnAsync(EInvoiceDocument document, CancellationToken ct);
    Task CancelIrnAsync(string sellerGstin, string irn, string reasonCode, string remark, CancellationToken ct);
    Task<EwayBillResult> GenerateEwayBillAsync(EwayBillRequest request, CancellationToken ct);
    Task CancelEwayBillAsync(string sellerGstin, string ewayBillNumber, string reasonCode, string remark, CancellationToken ct);
}

/// <summary>
/// The default: no provider is configured. Every call is refused with a clear message; nothing is simulated and no IRN or e-way
/// bill number is ever invented.
/// </summary>
public sealed class UnconfiguredGstPortalProvider : IGstPortalProvider
{
    public const string NotConfiguredCode = "gst_portal.not_configured";
    public string Name => "none";
    public bool IsConfigured => false;
    public IReadOnlyList<string> Validate(EInvoiceDocument document) => [];

    private static GstPortalException NotConfigured() => new(NotConfiguredCode,
        "No authorised e-invoice / e-way bill provider is configured for this installation. Generate the IRN or e-way bill on the official portal, " +
        "or configure a provider with the taxpayer's credentials.", rejected: false);

    public Task<IrnResult> GenerateIrnAsync(EInvoiceDocument document, CancellationToken ct) => throw NotConfigured();
    public Task CancelIrnAsync(string sellerGstin, string irn, string reasonCode, string remark, CancellationToken ct) => throw NotConfigured();
    public Task<EwayBillResult> GenerateEwayBillAsync(EwayBillRequest request, CancellationToken ct) => throw NotConfigured();
    public Task CancelEwayBillAsync(string sellerGstin, string ewayBillNumber, string reasonCode, string remark, CancellationToken ct) => throw NotConfigured();
}
