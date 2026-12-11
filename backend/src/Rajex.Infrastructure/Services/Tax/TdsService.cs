using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Tax;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Tax;

/// <summary>TDS on one bill: the section, the rate applied and the result.</summary>
public record TdsResult(TdsSection Section, TdsComputation Computation);

public record TdsChallanLineInput(Guid TdsSectionId, decimal Amount);
public record TdsChallanInput(Guid BranchId, DateOnly ChallanDate, Guid PaidFromAccountId, DateOnly PeriodMonth, [MaxLength(7)] string? BsrCode,
    [MaxLength(5)] string? ChallanSerial, [MaxLength(1000)] string? Notes, [Required, MinLength(1), MaxLength(50)] List<TdsChallanLineInput> Lines);
public record TdsChallanLineView(Guid Id, int LineNo, Guid TdsSectionId, string SectionCode, decimal Amount);
public record TdsChallanView(Guid Id, string? Number, Guid BranchId, DateOnly ChallanDate, Guid PaidFromAccountId, DateOnly PeriodMonth, string? BsrCode,
    string? ChallanSerial, decimal Amount, TdsChallanStatus Status, Guid? JournalId, string? Notes, string? RejectionReason, Guid? CreatedBy,
    DateTimeOffset CreatedAt, Guid? ApprovedBy, DateTimeOffset? ApprovedAt, IReadOnlyList<TdsChallanLineView> Lines);
/// <summary>Deducted on posted bills up to the end of the month, less deposits already made or awaiting approval.</summary>
public record TdsPendingRow(Guid TdsSectionId, string Code, string Name, decimal Deducted, decimal Deposited, decimal Pending);

/// <summary>
/// TDS computation for supplier bills and TDS deposits (challans). Rates and thresholds come from the company's dated TDS
/// sections; nothing statutory is assumed. Deposits are recorded from the bank challan; this service does not file returns.
/// </summary>
public class TdsService(RajexDbContext db, PurchasingSupport support, JournalService journals, AuditWriter audit)
{
    public const string ChallanDocType = "TDS_CHALLAN";
    public const string ChallanPrefix = "TC";
    public const string ChallanSource = "TdsChallan";

    /// <summary>
    /// TDS on a bill of <paramref name="amount"/> (taxable value, excluding GST). The year's aggregate counts posted bills of the
    /// same supplier and section in the financial year of <paramref name="date"/>; callers posting a bill hold the supplier lock.
    /// </summary>
    public async Task<TdsResult> ComputeAsync(Guid companyId, Supplier supplier, Guid sectionId, DateOnly date, decimal amount, Guid? excludeInvoiceId, bool roundToRupee, CancellationToken ct)
    {
        var section = await db.TdsSections.AsNoTracking().Include(s => s.Rates).FirstOrDefaultAsync(s => s.Id == sectionId && s.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("tds.section", "TDS section not found.");
        if (!section.IsActive) throw new BusinessRuleException("tds.section_inactive", $"TDS section {section.Code} is inactive.");
        var rate = TaxRules.RateOn(section.Rates, date)
            ?? throw new BusinessRuleException("tds.no_rate", $"TDS section {section.Code} has no rate in force on {date:yyyy-MM-dd}. Add a dated rate first.");
        var fy = await db.FinancialYears.AsNoTracking().FirstOrDefaultAsync(f => f.CompanyId == companyId && f.StartDate <= date && f.EndDate >= date, ct)
            ?? throw new BusinessRuleException("period.missing", $"No financial year covers {date:yyyy-MM-dd}.");
        var prior = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.SupplierId == supplier.Id && i.TdsSectionId == sectionId && i.Status == SupplierInvoiceStatus.Posted
                && i.PostingDate >= fy.StartDate && i.PostingDate <= fy.EndDate && i.Id != excludeInvoiceId)
            .GroupBy(_ => 1).Select(g => new { Aggregate = g.Sum(i => i.TaxableAmount), Deducted = g.Sum(i => i.TdsBase) }).FirstOrDefaultAsync(ct);
        // Posted debit notes on those bills reduce the year's aggregate and the base already deducted on.
        var returned = await (from n in db.SupplierDebitNotes
                              join i in db.SupplierInvoices on n.SupplierInvoiceId equals i.Id
                              where i.CompanyId == companyId && i.SupplierId == supplier.Id && i.TdsSectionId == sectionId && i.Status == SupplierInvoiceStatus.Posted
                                    && i.PostingDate >= fy.StartDate && i.PostingDate <= fy.EndDate && i.Id != excludeInvoiceId && n.Status == DebitNoteStatus.Posted
                              group n by 1 into g
                              select new { Taxable = g.Sum(n => n.TaxableAmount), Base = g.Sum(n => n.TdsBase) }).FirstOrDefaultAsync(ct);
        var aggregate = (prior?.Aggregate ?? 0) - (returned?.Taxable ?? 0);
        var undeducted = Math.Max(0, aggregate - ((prior?.Deducted ?? 0) - (returned?.Base ?? 0)));
        var comp = TaxRules.Compute(section.ThresholdMode, rate, supplier.DeducteeType, supplier.Pan is not null, amount, aggregate, undeducted, roundToRupee);
        return new TdsResult(section, comp);
    }

    public async Task<Guid> PayableAccountAsync(Guid companyId, TdsSection section, CancellationToken ct) =>
        section.PayableAccountId ?? await support.SystemAccountAsync(companyId, AccountSubtype.TdsPayable, ct);

    // ------------------------------------------------------------------ challans

    public async Task<Paged<TdsChallanView>> ListAsync(Actor actor, TdsChallanStatus? status, PageRequest page, CancellationToken ct = default)
    {
        RequireView(actor);
        var q = db.TdsChallans.AsNoTracking().Include(c => c.Lines).Where(c => c.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(c => scope.Contains(c.BranchId));
        if (status is { } s) q = q.Where(c => c.Status == s);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(c => c.ChallanDate).ThenByDescending(c => c.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<TdsChallanView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<TdsChallanView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireView(actor);
        var c = await db.TdsChallans.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("TDS challan not found.");
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>TDS deducted up to the end of <paramref name="month"/> and not yet deposited, per section.</summary>
    public async Task<List<TdsPendingRow>> PendingAsync(Actor actor, DateOnly month, CancellationToken ct = default)
    {
        RequireView(actor);
        return await PendingCoreAsync(actor.CompanyId, MonthStart(month), excludeChallanId: null, ct);
    }

    private async Task<List<TdsPendingRow>> PendingCoreAsync(Guid companyId, DateOnly month, Guid? excludeChallanId, CancellationToken ct)
    {
        var end = month.AddMonths(1).AddDays(-1);
        var deducted = await db.SupplierInvoices.AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Status == SupplierInvoiceStatus.Posted && i.TdsSectionId != null && i.TdsAmount > 0 && i.PostingDate <= end)
            .GroupBy(i => i.TdsSectionId!.Value).Select(g => new { Id = g.Key, Amount = g.Sum(i => i.TdsAmount) }).ToDictionaryAsync(x => x.Id, x => x.Amount, ct);
        // TDS reversed by posted debit notes counts against the month of the bill it came from.
        var reversed = await (from n in db.SupplierDebitNotes
                              join i in db.SupplierInvoices on n.SupplierInvoiceId equals i.Id
                              where i.CompanyId == companyId && i.Status == SupplierInvoiceStatus.Posted && i.TdsSectionId != null && n.Status == DebitNoteStatus.Posted
                                    && n.TdsAmount > 0 && i.PostingDate <= end
                              group n by i.TdsSectionId!.Value into g
                              select new { Id = g.Key, Amount = g.Sum(n => n.TdsAmount) }).ToListAsync(ct);
        foreach (var r in reversed) deducted[r.Id] = deducted.GetValueOrDefault(r.Id) - r.Amount;
        var deposited = await (from l in db.TdsChallanLines
                               join c in db.TdsChallans on l.ChallanId equals c.Id
                               where c.CompanyId == companyId && c.Id != excludeChallanId
                                     && (c.Status == TdsChallanStatus.Posted || c.Status == TdsChallanStatus.PendingApproval)
                               group l by l.TdsSectionId into g
                               select new { Id = g.Key, Amount = g.Sum(x => x.Amount) }).ToDictionaryAsync(x => x.Id, x => x.Amount, ct);
        var ids = deducted.Keys.Union(deposited.Keys).ToList();
        var sections = await db.TdsSections.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        return ids.Select(id =>
        {
            var d = deducted.GetValueOrDefault(id); var p = deposited.GetValueOrDefault(id);
            return new TdsPendingRow(id, sections[id].Code, sections[id].Name, d, p, d - p);
        }).OrderBy(r => r.Code).ToList();
    }

    public async Task<(TdsChallanView View, bool Replayed)> CreateAsync(Actor actor, TdsChallanInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.TdsDeposit);
        if (key is not null && await db.TdsChallans.AsNoTracking().Include(x => x.Lines).FirstOrDefaultAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = new TdsChallan { CompanyId = actor.CompanyId, Status = TdsChallanStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, c, input, ct);
        c.Number = await support.NumberAsync(actor.CompanyId, c.BranchId, c.ChallanDate, ChallanDocType, ChallanPrefix, ct);
        db.TdsChallans.Add(c);
        audit.Add(actor.CompanyId, "tds_challan.created", nameof(TdsChallan), c.Id, new { c.Number, c.Amount, c.PeriodMonth });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.TdsChallans.AsNoTracking().Include(x => x.Lines).FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([c], ct))[0], false);
    }

    public async Task<TdsChallanView> UpdateAsync(Actor actor, Guid id, TdsChallanInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.TdsDeposit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != TdsChallanStatus.Draft) throw new BusinessRuleException("tds_challan.not_editable", $"A {c.Status} challan cannot be edited.");
        if (input.BranchId != c.BranchId) throw new BusinessRuleException("tds_challan.branch", "The branch of a numbered challan cannot change.");
        db.TdsChallanLines.RemoveRange(c.Lines);
        await db.SaveChangesAsync(ct);
        c.Lines.Clear();
        await ApplyAsync(actor, c, input, ct);
        audit.Add(actor.CompanyId, "tds_challan.updated", nameof(TdsChallan), c.Id, new { c.Amount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Submits for approval, or posts directly when the company does not require payment approval.</summary>
    public async Task<TdsChallanView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.TdsDeposit);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockCompanyChallansAsync(actor.CompanyId, ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status is TdsChallanStatus.PendingApproval or TdsChallanStatus.Posted) return (await ViewsAsync([c], ct))[0];
        if (c.Status != TdsChallanStatus.Draft) throw new BusinessRuleException("tds_challan.state", $"Only drafts can be submitted (current: {c.Status}).");
        c.SubmittedBy = actor.UserId; c.SubmittedAt = DateTimeOffset.UtcNow; c.RejectionReason = null;
        await CheckPendingAsync(c, ct);
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePaymentApproval)
        {
            c.Status = TdsChallanStatus.PendingApproval;
            audit.Add(actor.CompanyId, "tds_challan.submitted", nameof(TdsChallan), c.Id);
        }
        else await PostCoreAsync(actor, c, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<TdsChallanView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await LockCompanyChallansAsync(actor.CompanyId, ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == TdsChallanStatus.Posted && c.ApprovedBy == actor.UserId) return (await ViewsAsync([c], ct))[0];
        if (c.Status != TdsChallanStatus.PendingApproval) throw new BusinessRuleException("tds_challan.state", $"Only challans awaiting approval can be approved (current: {c.Status}).");
        EnsureNotMaker(actor, c);
        PurchasingSupport.EnsureWithinLimit(actor, c.Amount, "TDS deposit");
        await CheckPendingAsync(c, ct);
        c.ApprovedBy = actor.UserId; c.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, c, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    public async Task<TdsChallanView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("tds_challan.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status != TdsChallanStatus.PendingApproval) throw new BusinessRuleException("tds_challan.state", $"Only challans awaiting approval can be rejected (current: {c.Status}).");
        EnsureNotMaker(actor, c);
        c.Status = TdsChallanStatus.Draft; c.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "tds_challan.rejected", nameof(TdsChallan), c.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Drafts and pending challans are cancelled; a posted challan (recorded in error) is reversed by an approver.</summary>
    public async Task<TdsChallanView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var c = await LockAsync(actor, id, ct);
        if (c.Status == TdsChallanStatus.Cancelled) return (await ViewsAsync([c], ct))[0];
        if (c.Status is TdsChallanStatus.Draft or TdsChallanStatus.PendingApproval)
        {
            actor.Require(Permissions.TdsDeposit);
            c.Status = TdsChallanStatus.Cancelled;
            audit.Add(actor.CompanyId, "tds_challan.cancelled", nameof(TdsChallan), c.Id);
        }
        else
        {
            actor.Require(Permissions.PaymentsApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("tds_challan.reason_required", "A reason is required to cancel a posted challan.");
            if (c.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, reversalDate ?? c.ChallanDate, $"TDS challan {c.Number} cancelled: {reason.Trim()}", ct);
            c.Status = TdsChallanStatus.Cancelled;
            audit.Add(actor.CompanyId, "tds_challan.cancelled", nameof(TdsChallan), c.Id, new { reason, reversed = c.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([c], ct))[0];
    }

    /// <summary>Dr TDS payable (per section's ledger) / Cr bank.</summary>
    private async Task PostCoreAsync(Actor actor, TdsChallan c, CancellationToken ct)
    {
        await ValidatePaidFromAsync(actor.CompanyId, c.PaidFromAccountId, ct);
        var ids = c.Lines.Select(l => l.TdsSectionId).Distinct().ToList();
        var sections = await db.TdsSections.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var lines = new List<JournalLineInput>();
        foreach (var grp in c.Lines.GroupBy(l => l.TdsSectionId))
            lines.Add(new JournalLineInput(await PayableAccountAsync(actor.CompanyId, sections[grp.Key], ct), grp.Sum(l => l.Amount), 0, $"TDS {sections[grp.Key].Code} deposited"));
        lines.Add(new JournalLineInput(c.PaidFromAccountId, 0, c.Amount, $"TDS challan{(c.ChallanSerial is null ? "" : " " + c.ChallanSerial)}"));
        var j = await journals.PostSystemJournalAsync(actor, c.BranchId, c.ChallanDate, $"TDS deposit for {c.PeriodMonth:MMM yyyy}", c.Number, ChallanSource, c.Id, lines, ct);
        c.JournalId = j.Id; c.Status = TdsChallanStatus.Posted;
        audit.Add(actor.CompanyId, "tds_challan.posted", nameof(TdsChallan), c.Id, new { c.Number, c.Amount, journal = j.Number });
    }

    /// <summary>A deposit cannot exceed what was deducted and is still undeposited for each section.</summary>
    private async Task CheckPendingAsync(TdsChallan c, CancellationToken ct)
    {
        var pending = (await PendingCoreAsync(c.CompanyId, c.PeriodMonth, c.Id, ct)).ToDictionary(r => r.TdsSectionId);
        foreach (var grp in c.Lines.GroupBy(l => l.TdsSectionId))
        {
            var p = pending.GetValueOrDefault(grp.Key)?.Pending ?? 0;
            var amount = grp.Sum(l => l.Amount);
            if (amount > p)
            {
                var code = pending.GetValueOrDefault(grp.Key)?.Code ?? await db.TdsSections.Where(s => s.Id == grp.Key).Select(s => s.Code).FirstAsync(ct);
                throw new BusinessRuleException("tds_challan.over_deposit",
                    $"Section {code}: {amount:0.00} exceeds the {p:0.00} deducted up to {c.PeriodMonth.AddMonths(1).AddDays(-1):yyyy-MM-dd} and not yet deposited.");
            }
        }
    }

    private async Task ApplyAsync(Actor actor, TdsChallan c, TdsChallanInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        await ValidatePaidFromAsync(actor.CompanyId, input.PaidFromAccountId, ct);
        if (input.Lines is not { Count: > 0 }) throw new BusinessRuleException("tds_challan.lines", "Add at least one section.");
        if (input.Lines.GroupBy(l => l.TdsSectionId).Any(g => g.Count() > 1)) throw new BusinessRuleException("tds_challan.lines", "A section appears twice.");
        foreach (var l in input.Lines)
            if (l.Amount <= 0 || decimal.Round(l.Amount, 2) != l.Amount || l.Amount > JournalRules.MaxLineAmount)
                throw new BusinessRuleException("tds_challan.amount", "Amounts must be positive with at most 2 decimals.");
        var ids = input.Lines.Select(l => l.TdsSectionId).ToList();
        if (await db.TdsSections.CountAsync(s => ids.Contains(s.Id) && s.CompanyId == actor.CompanyId, ct) != ids.Count)
            throw new BusinessRuleException("tds.section", "TDS section not found.");
        var bsr = PurchasingSupport.Clean(input.BsrCode, 7);
        if (bsr is not null && (bsr.Length != 7 || !bsr.All(char.IsDigit))) throw new BusinessRuleException("tds_challan.bsr", "BSR code must be 7 digits.");
        var serial = PurchasingSupport.Clean(input.ChallanSerial, 5);
        if (serial is not null && (serial.Length != 5 || !serial.All(char.IsDigit))) throw new BusinessRuleException("tds_challan.serial", "Challan serial number must be 5 digits.");
        var month = MonthStart(input.PeriodMonth);
        if (month > MonthStart(input.ChallanDate)) throw new BusinessRuleException("tds_challan.period", "The deposit cannot be for a month after the challan date.");

        c.BranchId = input.BranchId; c.ChallanDate = input.ChallanDate; c.PaidFromAccountId = input.PaidFromAccountId; c.PeriodMonth = month;
        c.BsrCode = bsr; c.ChallanSerial = serial; c.Notes = PurchasingSupport.Clean(input.Notes, 1000);
        var n = 0;
        foreach (var l in input.Lines) c.Lines.Add(new TdsChallanLine { ChallanId = c.Id, LineNo = ++n, TdsSectionId = l.TdsSectionId, Amount = l.Amount });
        c.Amount = c.Lines.Sum(l => l.Amount);
        await CheckPendingAsync(c, ct); // early feedback; re-checked when submitted and approved
    }

    private static DateOnly MonthStart(DateOnly d) => new(d.Year, d.Month, 1);

    private static void RequireView(Actor actor)
    {
        if (!actor.Has(Permissions.TaxView) && !actor.Has(Permissions.TdsDeposit)) actor.Require(Permissions.TaxView);
    }

    private static void EnsureNotMaker(Actor actor, TdsChallan c)
    {
        if (c.CreatedBy == actor.UserId || c.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a TDS challan you created or submitted.");
    }

    /// <summary>Serialises deposit checks so two challans cannot both claim the same undeposited TDS.</summary>
    private Task LockCompanyChallansAsync(Guid companyId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext('tds_challan'), hashtext({companyId.ToString()}))", ct);

    private async Task ValidatePaidFromAsync(Guid companyId, Guid accountId, CancellationToken ct)
    {
        var acc = await db.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == accountId && a.CompanyId == companyId, ct)
            ?? throw new BusinessRuleException("tds_challan.account", "Paid-from account not found.");
        if (acc.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || acc.IsGroup || !acc.IsActive)
            throw new BusinessRuleException("tds_challan.account", "Pay from an active bank or cash ledger.");
    }

    private async Task<TdsChallan> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await support.LockAsync("tds_challans", id, ct);
        var c = await db.TdsChallans.Include(x => x.Lines).FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (c is null || !actor.CanAccessBranch(c.BranchId)) throw new NotFoundException("TDS challan not found.");
        return c;
    }

    private async Task<List<TdsChallanView>> ViewsAsync(IReadOnlyList<TdsChallan> list, CancellationToken ct)
    {
        var ids = list.SelectMany(c => c.Lines).Select(l => l.TdsSectionId).Distinct().ToList();
        var codes = await db.TdsSections.AsNoTracking().Where(s => ids.Contains(s.Id)).ToDictionaryAsync(s => s.Id, s => s.Code, ct);
        return list.Select(c => new TdsChallanView(c.Id, c.Number, c.BranchId, c.ChallanDate, c.PaidFromAccountId, c.PeriodMonth, c.BsrCode, c.ChallanSerial,
            c.Amount, c.Status, c.JournalId, c.Notes, c.RejectionReason, c.CreatedBy, c.CreatedAt, c.ApprovedBy, c.ApprovedAt,
            c.Lines.OrderBy(l => l.LineNo).Select(l => new TdsChallanLineView(l.Id, l.LineNo, l.TdsSectionId, codes.GetValueOrDefault(l.TdsSectionId, ""), l.Amount)).ToList())).ToList();
    }
}
