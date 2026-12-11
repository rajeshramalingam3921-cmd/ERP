using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Banking;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Purchasing;

namespace Rajex.Infrastructure.Services.Banking;

public record ContraVoucherInput(Guid BranchId, DateOnly VoucherDate, Guid FromAccountId, Guid ToAccountId, decimal Amount,
    [MaxLength(100)] string? Reference, [MaxLength(1000)] string? Notes);
public record ContraVoucherView(Guid Id, string? Number, Guid BranchId, DateOnly VoucherDate, ContraKind Kind, Guid FromAccountId, string FromAccountName,
    Guid ToAccountId, string ToAccountName, decimal Amount, string? Reference, string? Notes, ContraStatus Status, Guid? JournalId, string? RejectionReason,
    Guid? CreatedBy, DateTimeOffset CreatedAt, Guid? SubmittedBy, Guid? ApprovedBy, DateTimeOffset? ApprovedAt);

/// <summary>
/// Contra vouchers: cash deposited into a bank, cash withdrawn from a bank, and transfers between two bank (or two cash) ledgers.
/// Only active cash and bank ledgers may be used. Own numbering series; approval by a different user with payments.approve when the
/// company requires payment approval; posting Dr receiving ledger / Cr paying ledger; cancellation posts a reversal. The journal lines
/// sit on the bank ledgers like any other, so they appear in bank reconciliation.
/// </summary>
public class ContraVoucherService(RajexDbContext db, PurchasingSupport support, JournalService journals, AuditWriter audit)
{
    public const string DocType = "CONTRA_VOUCHER";
    public const string Prefix = "CV";
    public const string Source = "ContraVoucher";

    private static void RequireView(Actor actor)
    {
        if (!actor.Has(Permissions.PaymentsCreate) && !actor.Has(Permissions.PaymentsApprove) && !actor.Has(Permissions.BankView))
            actor.Require(Permissions.PaymentsCreate);
    }

    public async Task<Paged<ContraVoucherView>> ListAsync(Actor actor, ContraStatus? status, ContraKind? kind, Guid? accountId, PageRequest page, CancellationToken ct = default)
    {
        RequireView(actor);
        var q = db.ContraVouchers.AsNoTracking().Where(v => v.CompanyId == actor.CompanyId);
        if (actor.BranchScope is { } scope) q = q.Where(v => scope.Contains(v.BranchId));
        if (status is { } s) q = q.Where(v => v.Status == s);
        if (kind is { } k) q = q.Where(v => v.Kind == k);
        if (accountId is { } a) q = q.Where(v => v.FromAccountId == a || v.ToAccountId == a);
        var total = await q.CountAsync(ct);
        var items = await q.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.CreatedAt).Skip(page.Skip).Take(page.SafeSize).ToListAsync(ct);
        return new Paged<ContraVoucherView>(await ViewsAsync(items, ct), page.SafePage, page.SafeSize, total);
    }

    public async Task<ContraVoucherView> GetAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireView(actor);
        var v = await db.ContraVouchers.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (v is null || !actor.CanAccessBranch(v.BranchId)) throw new NotFoundException("Contra voucher not found.");
        return (await ViewsAsync([v], ct))[0];
    }

    public async Task<(ContraVoucherView View, bool Replayed)> CreateAsync(Actor actor, ContraVoucherInput input, string? key, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        if (key is not null && await db.ContraVouchers.AsNoTracking().FirstOrDefaultAsync(r => r.CompanyId == actor.CompanyId && r.IdempotencyKey == key, ct) is { } existing)
            return ((await ViewsAsync([existing], ct))[0], true);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = new ContraVoucher { CompanyId = actor.CompanyId, Status = ContraStatus.Draft, IdempotencyKey = key };
        await ApplyAsync(actor, v, input, ct);
        v.Number = await support.NumberAsync(actor.CompanyId, v.BranchId, v.VoucherDate, DocType, Prefix, ct);
        db.ContraVouchers.Add(v);
        audit.Add(actor.CompanyId, "contra_voucher.created", nameof(ContraVoucher), v.Id, new { v.Number, v.Kind, v.Amount });
        try { await db.SaveChangesAsync(ct); await tx.CommitAsync(ct); }
        catch (DbUpdateException ex) when (key is not null && PurchasingSupport.IsUniqueViolation(ex))
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            var winner = await db.ContraVouchers.AsNoTracking().FirstAsync(x => x.CompanyId == actor.CompanyId && x.IdempotencyKey == key, ct);
            return ((await ViewsAsync([winner], ct))[0], true);
        }
        return ((await ViewsAsync([v], ct))[0], false);
    }

    public async Task<ContraVoucherView> UpdateAsync(Actor actor, Guid id, ContraVoucherInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status != ContraStatus.Draft) throw new BusinessRuleException("contra.not_editable", $"A {v.Status} contra voucher cannot be edited.");
        if (input.BranchId != v.BranchId) throw new BusinessRuleException("contra.branch", "The branch of a numbered voucher cannot change.");
        await ApplyAsync(actor, v, input, ct);
        audit.Add(actor.CompanyId, "contra_voucher.updated", nameof(ContraVoucher), v.Id, new { v.Amount });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    /// <summary>Submits for approval, or posts directly when the company does not require payment approval.</summary>
    public async Task<ContraVoucherView> SubmitAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsCreate);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status is ContraStatus.PendingApproval or ContraStatus.Posted) return (await ViewsAsync([v], ct))[0];
        if (v.Status != ContraStatus.Draft) throw new BusinessRuleException("contra.state", $"Only drafts can be submitted (current: {v.Status}).");
        v.SubmittedBy = actor.UserId; v.SubmittedAt = DateTimeOffset.UtcNow; v.RejectionReason = null;
        await AccountsAsync(actor.CompanyId, v.FromAccountId, v.ToAccountId, ct);
        var company = await support.CompanyAsync(actor.CompanyId, ct);
        if (company.RequirePaymentApproval)
        {
            v.Status = ContraStatus.PendingApproval;
            audit.Add(actor.CompanyId, "contra_voucher.submitted", nameof(ContraVoucher), v.Id);
        }
        else await PostCoreAsync(actor, v, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    public async Task<ContraVoucherView> ApproveAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == ContraStatus.Posted && v.ApprovedBy == actor.UserId) return (await ViewsAsync([v], ct))[0];
        if (v.Status != ContraStatus.PendingApproval) throw new BusinessRuleException("contra.state", $"Only vouchers awaiting approval can be approved (current: {v.Status}).");
        EnsureNotMaker(actor, v);
        PurchasingSupport.EnsureWithinLimit(actor, v.Amount, "Contra voucher");
        v.ApprovedBy = actor.UserId; v.ApprovedAt = DateTimeOffset.UtcNow;
        await PostCoreAsync(actor, v, ct);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    public async Task<ContraVoucherView> RejectAsync(Actor actor, Guid id, string reason, CancellationToken ct = default)
    {
        actor.Require(Permissions.PaymentsApprove);
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("contra.reason_required", "A rejection reason is required.");
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status != ContraStatus.PendingApproval) throw new BusinessRuleException("contra.state", $"Only vouchers awaiting approval can be rejected (current: {v.Status}).");
        EnsureNotMaker(actor, v);
        v.Status = ContraStatus.Draft; v.RejectionReason = PurchasingSupport.Clean(reason, 500);
        audit.Add(actor.CompanyId, "contra_voucher.rejected", nameof(ContraVoucher), v.Id, new { reason });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    /// <summary>Drafts and pending vouchers are cancelled; a posted voucher is reversed by a user with payments.approve.</summary>
    public async Task<ContraVoucherView> CancelAsync(Actor actor, Guid id, DateOnly? reversalDate, string? reason, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var v = await LockAsync(actor, id, ct);
        if (v.Status == ContraStatus.Cancelled) return (await ViewsAsync([v], ct))[0];
        if (v.Status is ContraStatus.Draft or ContraStatus.PendingApproval)
        {
            actor.Require(Permissions.PaymentsCreate);
            v.Status = ContraStatus.Cancelled;
            audit.Add(actor.CompanyId, "contra_voucher.cancelled", nameof(ContraVoucher), v.Id);
        }
        else
        {
            actor.Require(Permissions.PaymentsApprove);
            if (string.IsNullOrWhiteSpace(reason)) throw new BusinessRuleException("contra.reason_required", "A reason is required to cancel a posted contra voucher.");
            var date = reversalDate ?? v.VoucherDate;
            if (date < v.VoucherDate) throw new BusinessRuleException("contra.dates", "The reversal date cannot be before the voucher date.");
            if (v.JournalId is { } jid)
                await journals.ReverseSystemJournalAsync(actor, jid, date, $"Contra voucher {v.Number} cancelled: {reason.Trim()}", ct);
            v.Status = ContraStatus.Cancelled;
            audit.Add(actor.CompanyId, "contra_voucher.cancelled", nameof(ContraVoucher), v.Id, new { reason, reversed = v.JournalId });
        }
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (await ViewsAsync([v], ct))[0];
    }

    /// <summary>Dr the receiving ledger / Cr the paying ledger.</summary>
    private async Task PostCoreAsync(Actor actor, ContraVoucher v, CancellationToken ct)
    {
        var (from, to) = await AccountsAsync(actor.CompanyId, v.FromAccountId, v.ToAccountId, ct);
        var text = v.Reference is null ? KindLabel(v.Kind) : $"{KindLabel(v.Kind)} {v.Reference}";
        var lines = new List<JournalLineInput>
        {
            new(to.Id, v.Amount, 0, $"{text} from {from.Name}"),
            new(from.Id, 0, v.Amount, $"{text} to {to.Name}"),
        };
        var j = await journals.PostSystemJournalAsync(actor, v.BranchId, v.VoucherDate, $"{KindLabel(v.Kind)}: {from.Name} to {to.Name}", v.Number, Source, v.Id, lines, ct);
        v.JournalId = j.Id; v.Status = ContraStatus.Posted;
        audit.Add(actor.CompanyId, "contra_voucher.posted", nameof(ContraVoucher), v.Id, new { v.Number, v.Amount, journal = j.Number });
    }

    public static string KindLabel(ContraKind k) => k switch
    {
        ContraKind.CashDeposit => "Cash deposit",
        ContraKind.CashWithdrawal => "Cash withdrawal",
        ContraKind.BankTransfer => "Bank transfer",
        _ => "Cash transfer",
    };

    /// <summary>Both ledgers must be active, non-group cash or bank ledgers of the company, and different.</summary>
    private async Task<(Account From, Account To)> AccountsAsync(Guid companyId, Guid fromId, Guid toId, CancellationToken ct)
    {
        if (fromId == toId) throw new BusinessRuleException("contra.same_account", "Choose two different ledgers.");
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == companyId && (a.Id == fromId || a.Id == toId)).ToDictionaryAsync(a => a.Id, ct);
        Account Check(Guid id, string side)
        {
            if (!accounts.TryGetValue(id, out var a)) throw new BusinessRuleException("contra.account", $"The {side} ledger was not found.");
            if (a.Subtype is not (AccountSubtype.Bank or AccountSubtype.Cash) || a.IsGroup || !a.IsActive)
                throw new BusinessRuleException("contra.account", $"{a.Code} {a.Name} is not an active cash or bank ledger; contra vouchers move money only between cash and bank ledgers.");
            return a;
        }
        return (Check(fromId, "paying"), Check(toId, "receiving"));
    }

    public static ContraKind KindOf(AccountSubtype from, AccountSubtype to) => (from, to) switch
    {
        (AccountSubtype.Cash, AccountSubtype.Bank) => ContraKind.CashDeposit,
        (AccountSubtype.Bank, AccountSubtype.Cash) => ContraKind.CashWithdrawal,
        (AccountSubtype.Bank, AccountSubtype.Bank) => ContraKind.BankTransfer,
        _ => ContraKind.CashTransfer,
    };

    private async Task ApplyAsync(Actor actor, ContraVoucher v, ContraVoucherInput input, CancellationToken ct)
    {
        await support.BranchAsync(actor, input.BranchId, ct);
        var (from, to) = await AccountsAsync(actor.CompanyId, input.FromAccountId, input.ToAccountId, ct);
        if (input.Amount <= 0 || decimal.Round(input.Amount, 2) != input.Amount || input.Amount > JournalRules.MaxLineAmount)
            throw new BusinessRuleException("contra.amount", "Amount must be positive with at most 2 decimals.");
        v.BranchId = input.BranchId; v.VoucherDate = input.VoucherDate; v.FromAccountId = from.Id; v.ToAccountId = to.Id;
        v.Kind = KindOf(from.Subtype, to.Subtype); v.Amount = input.Amount;
        v.Reference = PurchasingSupport.Clean(input.Reference, 100); v.Notes = PurchasingSupport.Clean(input.Notes, 1000);
    }

    private static void EnsureNotMaker(Actor actor, ContraVoucher v)
    {
        if (v.CreatedBy == actor.UserId || v.SubmittedBy == actor.UserId)
            throw new ForbiddenException("Maker-checker: you cannot approve or reject a contra voucher you created or submitted.");
    }

    private async Task<ContraVoucher> LockAsync(Actor actor, Guid id, CancellationToken ct)
    {
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM contra_vouchers WHERE id = {id} FOR UPDATE", ct);
        var v = await db.ContraVouchers.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct);
        if (v is null || !actor.CanAccessBranch(v.BranchId)) throw new NotFoundException("Contra voucher not found.");
        return v;
    }

    private async Task<List<ContraVoucherView>> ViewsAsync(IReadOnlyList<ContraVoucher> list, CancellationToken ct)
    {
        var ids = list.SelectMany(v => new[] { v.FromAccountId, v.ToAccountId }).Distinct().ToList();
        var names = await db.Accounts.AsNoTracking().Where(a => ids.Contains(a.Id)).ToDictionaryAsync(a => a.Id, a => $"{a.Code} {a.Name}", ct);
        return list.Select(v => new ContraVoucherView(v.Id, v.Number, v.BranchId, v.VoucherDate, v.Kind, v.FromAccountId, names.GetValueOrDefault(v.FromAccountId, ""),
            v.ToAccountId, names.GetValueOrDefault(v.ToAccountId, ""), v.Amount, v.Reference, v.Notes, v.Status, v.JournalId, v.RejectionReason, v.CreatedBy, v.CreatedAt,
            v.SubmittedBy, v.ApprovedBy, v.ApprovedAt)).ToList();
    }
}
