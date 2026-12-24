using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Sales;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Tax;

public record EInvoiceReadiness(Guid InvoiceId, bool Ready, [property: ServerText] IReadOnlyList<string> Issues, string Provider, bool ProviderConfigured,
    EInvoiceStatus EInvoiceStatus, EwayBillStatus EwayBillStatus, EInvoiceDocument? Document);
public record EInvoiceState(Guid InvoiceId, EInvoiceStatus EInvoiceStatus, string? Irn, string? IrnAckNumber, DateTimeOffset? IrnAckDate, string? SignedQrCode,
    DateTimeOffset? IrnCancelledAt, EwayBillStatus EwayBillStatus, string? EwayBillNumber, DateTimeOffset? EwayBillDate, DateTimeOffset? EwayBillValidUntil);
public record PortalCancelInput([Required, MaxLength(10)] string ReasonCode, [Required, MaxLength(100)] string Remark);
public record EwayBillInput(TransportMode Mode, int DistanceKm, [MaxLength(15)] string? TransporterId, [MaxLength(100)] string? TransporterName,
    [MaxLength(20)] string? VehicleNumber, [MaxLength(30)] string? TransportDocumentNumber, DateOnly? TransportDocumentDate);
public record GstPortalLogView(Guid Id, DateTimeOffset At, GstPortalOperation Operation, GstPortalOutcome Outcome, string Provider, string? Reference,
    string? ErrorCode, [property: ServerText] string? Message, int DurationMs, Guid? By);

/// <summary>
/// E-invoice (IRN) and e-way bill for posted sales invoices through the configured <see cref="IGstPortalProvider"/>. Numbers are only
/// ever stored as returned by the provider; every attempt is logged. The invoice row is locked during a call so the same invoice
/// cannot be submitted twice at once.
/// </summary>
public class EInvoiceService(RajexDbContext db, IGstPortalProvider provider, AuditWriter audit)
{
    private static readonly System.Text.RegularExpressions.Regex GstinRx = new("^[0-9]{2}[A-Z]{5}[0-9]{4}[A-Z][1-9A-Z]Z[0-9A-Z]$");

    private async Task<SalesInvoice> LoadAsync(Actor actor, Guid id, bool lockRow, CancellationToken ct)
    {
        if (lockRow) await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM sales_invoices WHERE id = {id} FOR UPDATE", ct);
        var inv = await db.SalesInvoices.Include(i => i.Lines).FirstOrDefaultAsync(i => i.Id == id && i.CompanyId == actor.CompanyId, ct);
        if (inv is null || !actor.CanAccessBranch(inv.BranchId)) throw new NotFoundException("Sales invoice not found.");
        return inv;
    }

    /// <summary>Builds the provider document and lists what stops the invoice from being registered.</summary>
    private async Task<(EInvoiceDocument? Doc, List<string> Issues)> BuildAsync(SalesInvoice inv, CancellationToken ct)
    {
        var issues = new List<string>();
        if (inv.Status != SalesInvoiceStatus.Posted) issues.Add($"The invoice is {inv.Status}; only posted invoices can be registered.");
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == inv.CompanyId, ct);
        var branch = await db.Branches.AsNoTracking().FirstAsync(b => b.Id == inv.BranchId, ct);
        var customer = await db.Customers.AsNoTracking().FirstAsync(c => c.Id == inv.CustomerId, ct);
        var sellerGstin = branch.Gstin ?? company.Gstin;
        if (sellerGstin is null || !GstinRx.IsMatch(sellerGstin)) issues.Add("The company or branch has no valid GSTIN.");
        var supplyType = inv.BuyerGstTreatment switch
        {
            CustomerGstTreatment.Registered => "B2B",
            CustomerGstTreatment.Sez => inv.Igst == 0 ? "SEZWOP" : "SEZWP",
            CustomerGstTreatment.Overseas => inv.Igst == 0 ? "EXPWOP" : "EXPWP",
            _ => null,
        };
        if (supplyType is null) issues.Add("E-invoices are for supplies to registered buyers, SEZ units and exports; this buyer is unregistered.");
        if (inv.BuyerGstTreatment is CustomerGstTreatment.Registered or CustomerGstTreatment.Sez && (inv.BuyerGstin is null || !GstinRx.IsMatch(inv.BuyerGstin)))
            issues.Add("The buyer's GSTIN is missing or invalid on the invoice.");
        if (string.IsNullOrEmpty(inv.PlaceOfSupply)) issues.Add("The place of supply is missing.");
        foreach (var l in inv.Lines.OrderBy(l => l.LineNo))
        {
            try { if (TaxRules.ValidateHsn(l.HsnCode, 4, $"Line {l.LineNo}") is null) issues.Add($"Line {l.LineNo}: HSN/SAC is required."); }
            catch (BusinessRuleException e) { issues.Add(e.Message); }
        }
        if (inv.Number is null) return (null, issues);
        var items = inv.Lines.OrderBy(l => l.LineNo).Select(l => new EInvoiceItem(l.LineNo, l.Description, l.HsnCode?.StartsWith("99") == true, l.HsnCode,
            l.Quantity, l.Uom, l.Rate, l.DiscountAmount, l.TaxableAmount, l.GstRate, l.Cgst, l.Sgst, l.Igst, l.TaxableAmount + l.Cgst + l.Sgst + l.Igst)).ToList();
        var doc = new EInvoiceDocument(inv.Id, supplyType ?? "", "INV", inv.Number, inv.InvoiceDate,
            new EInvoiceParty(sellerGstin, company.LegalName ?? company.Name, branch.Address ?? company.Address, branch.StateCode ?? company.StateCode),
            new EInvoiceParty(inv.BuyerGstin, customer.LegalName ?? customer.Name, inv.BillingAddress, customer.StateCode),
            inv.PlaceOfSupply, inv.IsInterState, items, inv.TaxableAmount, inv.Cgst, inv.Sgst, inv.Igst, inv.TotalAmount);
        issues.AddRange(provider.Validate(doc));
        return (doc, issues);
    }

    public async Task<EInvoiceReadiness> ReadinessAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        var inv = await LoadAsync(actor, id, lockRow: false, ct);
        var (doc, issues) = await BuildAsync(inv, ct);
        if (inv.EInvoiceStatus == EInvoiceStatus.Active) issues.Add("An IRN is already registered for this invoice.");
        if (!provider.IsConfigured) issues.Add("No authorised e-invoice / e-way bill provider is configured.");
        return new EInvoiceReadiness(inv.Id, issues.Count == 0, issues, provider.Name, provider.IsConfigured, inv.EInvoiceStatus, inv.EwayBillStatus, doc);
    }

    public async Task<EInvoiceState> StateAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        return State(await LoadAsync(actor, id, lockRow: false, ct));
    }

    public async Task<List<GstPortalLogView>> LogAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesView);
        await LoadAsync(actor, id, lockRow: false, ct);
        return await db.GstPortalRequests.AsNoTracking().Where(r => r.SalesInvoiceId == id && r.CompanyId == actor.CompanyId).OrderByDescending(r => r.CreatedAt)
            .Select(r => new GstPortalLogView(r.Id, r.CreatedAt, r.Operation, r.Outcome, r.Provider, r.Reference, r.ErrorCode, r.Message, r.DurationMs, r.CreatedBy))
            .ToListAsync(ct);
    }

    private static EInvoiceState State(SalesInvoice i) => new(i.Id, i.EInvoiceStatus, i.Irn, i.IrnAckNumber, i.IrnAckDate, i.SignedQrCode, i.IrnCancelledAt,
        i.EwayBillStatus, i.EwayBillNumber, i.EwayBillDate, i.EwayBillValidUntil);

    /// <summary>
    /// Runs one provider call inside the invoice lock. On success <paramref name="apply"/> records the result in the same transaction as
    /// the log. On failure the transaction is rolled back and only the log entry is saved, then the error is passed on.
    /// </summary>
    private async Task<EInvoiceState> CallAsync<T>(Actor actor, Guid id, GstPortalOperation op, Func<SalesInvoice, Task> precheck, Func<SalesInvoice, Task<T>> call,
        Func<SalesInvoice, T, string?> apply, CancellationToken ct)
    {
        var tx = await db.Database.BeginTransactionAsync(ct);
        try
        {
            var inv = await LoadAsync(actor, id, lockRow: true, ct);
            await precheck(inv);
            var sw = Stopwatch.StartNew();
            T result;
            try
            {
                if (!provider.IsConfigured) throw new GstPortalException(UnconfiguredGstPortalProvider.NotConfiguredCode,
                    "No authorised e-invoice / e-way bill provider is configured. Use the official portal, or configure a provider.", rejected: false);
                result = await call(inv);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                var (outcome, code, message) = ex switch
                {
                    GstPortalException { Code: UnconfiguredGstPortalProvider.NotConfiguredCode } g => (GstPortalOutcome.NotConfigured, g.Code, g.Message),
                    GstPortalException { Rejected: true } g => (GstPortalOutcome.Rejected, g.Code, g.Message),
                    GstPortalException g => (GstPortalOutcome.Failed, g.Code, g.Message),
                    _ => (GstPortalOutcome.Failed, "gst_portal.error", "The provider call failed; the outcome is unknown. Check the portal before retrying."),
                };
                await tx.RollbackAsync(ct);
                db.ChangeTracker.Clear();
                db.GstPortalRequests.Add(new GstPortalRequest { CompanyId = actor.CompanyId, SalesInvoiceId = id, Operation = op, Outcome = outcome, Provider = provider.Name,
                    ErrorCode = code.Truncate(50), Message = message.Truncate(1000), DurationMs = (int)sw.ElapsedMilliseconds });
                await db.SaveChangesAsync(ct);
                if (ex is GstPortalException) throw;
                throw new GstPortalException(code, message, rejected: false);
            }
            var reference = apply(inv, result);
            db.GstPortalRequests.Add(new GstPortalRequest { CompanyId = actor.CompanyId, SalesInvoiceId = id, Operation = op, Outcome = GstPortalOutcome.Succeeded,
                Provider = provider.Name, Reference = reference, DurationMs = (int)sw.ElapsedMilliseconds });
            audit.Add(actor.CompanyId, $"einvoice.{op}", nameof(SalesInvoice), inv.Id, new { reference, provider = provider.Name });
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return State(inv);
        }
        finally { await tx.DisposeAsync(); }
    }

    public Task<EInvoiceState> GenerateIrnAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesInvoice);
        EInvoiceDocument? doc = null;
        return CallAsync(actor, id, GstPortalOperation.GenerateIrn,
            async inv =>
            {
                if (inv.EInvoiceStatus == EInvoiceStatus.Active) throw new ConflictException("einvoice.exists", $"Invoice {inv.Number} already has IRN {inv.Irn}.");
                if (inv.EInvoiceStatus == EInvoiceStatus.Cancelled) throw new BusinessRuleException("einvoice.cancelled", "The IRN of this invoice was cancelled; a cancelled document number cannot be registered again.");
                var (d, issues) = await BuildAsync(inv, ct);
                if (issues.Count > 0 && provider.IsConfigured) throw new BusinessRuleException("einvoice.not_ready", string.Join(" ", issues));
                doc = d;
            },
            inv => provider.GenerateIrnAsync(doc!, ct),
            (inv, r) =>
            {
                if (string.IsNullOrWhiteSpace(r.Irn)) throw new GstPortalException("gst_portal.bad_response", "The provider returned no IRN.", rejected: false);
                inv.Irn = r.Irn; inv.IrnAckNumber = r.AckNumber; inv.IrnAckDate = r.AckDate; inv.SignedQrCode = r.SignedQrCode; inv.EInvoiceStatus = EInvoiceStatus.Active;
                return r.Irn;
            }, ct);
    }

    public Task<EInvoiceState> CancelIrnAsync(Actor actor, Guid id, PortalCancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        var (code, remark) = Reason(input);
        string? gstin = null;
        return CallAsync<bool>(actor, id, GstPortalOperation.CancelIrn,
            async inv =>
            {
                if (inv.EInvoiceStatus != EInvoiceStatus.Active) throw new BusinessRuleException("einvoice.not_active", "This invoice has no active IRN.");
                if (inv.EwayBillStatus == EwayBillStatus.Active) throw new BusinessRuleException("einvoice.ewb_active", "Cancel the e-way bill before the IRN.");
                gstin = await SellerGstinAsync(inv, ct);
            },
            async inv => { await provider.CancelIrnAsync(gstin!, inv.Irn!, code, remark, ct); return true; },
            (inv, _) => { inv.EInvoiceStatus = EInvoiceStatus.Cancelled; inv.IrnCancelledAt = DateTimeOffset.UtcNow; return inv.Irn; }, ct);
    }

    public Task<EInvoiceState> GenerateEwayBillAsync(Actor actor, Guid id, EwayBillInput input, CancellationToken ct = default)
    {
        if (!actor.Has(Permissions.SalesDeliver)) actor.Require(Permissions.SalesInvoice);
        if (!Enum.IsDefined(input.Mode)) throw new BusinessRuleException("ewb.mode", "Unknown transport mode.");
        if (input.DistanceKm < 0) throw new BusinessRuleException("ewb.distance", "Distance cannot be negative.");
        var transporter = PurchasingSupport.Clean(input.TransporterId, 15)?.ToUpperInvariant();
        var vehicle = PurchasingSupport.Clean(input.VehicleNumber, 20)?.Replace(" ", "").ToUpperInvariant();
        if (transporter is null && vehicle is null && input.TransportDocumentNumber is null)
            throw new BusinessRuleException("ewb.transport", "Give the vehicle number, the transporter ID or the transport document number.");
        var transport = new EwayBillTransport(input.Mode, input.DistanceKm, transporter, PurchasingSupport.Clean(input.TransporterName, 100), vehicle,
            PurchasingSupport.Clean(input.TransportDocumentNumber, 30), input.TransportDocumentDate);
        EwayBillRequest? request = null;
        return CallAsync(actor, id, GstPortalOperation.GenerateEwayBill,
            async inv =>
            {
                if (inv.EwayBillStatus == EwayBillStatus.Active) throw new ConflictException("ewb.exists", $"Invoice {inv.Number} already has e-way bill {inv.EwayBillNumber}.");
                if (inv.Status != SalesInvoiceStatus.Posted) throw new BusinessRuleException("ewb.not_posted", "Only posted invoices can have an e-way bill.");
                var (doc, issues) = await BuildAsync(inv, ct);
                // B2C invoices can carry an e-way bill too; only data problems block it here.
                issues.RemoveAll(i => i.StartsWith("E-invoices are for"));
                if (issues.Count > 0 && provider.IsConfigured) throw new BusinessRuleException("ewb.not_ready", string.Join(" ", issues));
                request = new EwayBillRequest(doc!, inv.EInvoiceStatus == EInvoiceStatus.Active ? inv.Irn : null, transport);
            },
            inv => provider.GenerateEwayBillAsync(request!, ct),
            (inv, r) =>
            {
                if (string.IsNullOrWhiteSpace(r.Number)) throw new GstPortalException("gst_portal.bad_response", "The provider returned no e-way bill number.", rejected: false);
                inv.EwayBillNumber = r.Number; inv.EwayBillDate = r.Date; inv.EwayBillValidUntil = r.ValidUntil; inv.EwayBillStatus = EwayBillStatus.Active;
                return r.Number;
            }, ct);
    }

    public Task<EInvoiceState> CancelEwayBillAsync(Actor actor, Guid id, PortalCancelInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.SalesApprove);
        var (code, remark) = Reason(input);
        string? gstin = null;
        return CallAsync<bool>(actor, id, GstPortalOperation.CancelEwayBill,
            async inv =>
            {
                if (inv.EwayBillStatus != EwayBillStatus.Active) throw new BusinessRuleException("ewb.not_active", "This invoice has no active e-way bill.");
                gstin = await SellerGstinAsync(inv, ct);
            },
            async inv => { await provider.CancelEwayBillAsync(gstin!, inv.EwayBillNumber!, code, remark, ct); return true; },
            (inv, _) => { inv.EwayBillStatus = EwayBillStatus.Cancelled; return inv.EwayBillNumber; }, ct);
    }

    private static (string Code, string Remark) Reason(PortalCancelInput input)
    {
        var code = PurchasingSupport.Clean(input.ReasonCode, 10);
        var remark = PurchasingSupport.Clean(input.Remark, 100);
        if (code is null || remark is null) throw new BusinessRuleException("gst_portal.reason", "A cancellation reason code and remark are required.");
        return (code, remark);
    }

    private async Task<string> SellerGstinAsync(SalesInvoice inv, CancellationToken ct)
    {
        var b = await db.Branches.AsNoTracking().Where(x => x.Id == inv.BranchId).Select(x => x.Gstin).FirstAsync(ct);
        return b ?? await db.Companies.AsNoTracking().Where(c => c.Id == inv.CompanyId).Select(c => c.Gstin).FirstAsync(ct)
            ?? throw new BusinessRuleException("einvoice.seller_gstin", "The company or branch has no GSTIN.");
    }
}
