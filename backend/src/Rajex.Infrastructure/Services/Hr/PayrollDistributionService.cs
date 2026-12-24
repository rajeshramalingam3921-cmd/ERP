using System.Net.Mail;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Common;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Notifications;
using Rajex.Infrastructure.Documents;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Notifications;

namespace Rajex.Infrastructure.Services.Hr;

public record BankTransferRow(Guid EmployeeId, string EmployeeCode, string EmployeeName, string? BankName, string AccountNumber, string Ifsc, decimal Amount,
    string Reference, bool PaymentRecorded);
public record BankTransferMissing(Guid EmployeeId, string EmployeeCode, string EmployeeName, decimal Amount, [property: ServerText] string Reason);
public record BankTransferView(Guid RunId, DateOnly Month, bool UnpaidOnly, IReadOnlyList<BankTransferRow> Rows, IReadOnlyList<BankTransferMissing> Missing,
    decimal Total, string Notice);

public enum PayslipEmailState { NotQueued, NoAddress, Queued, Sent, Failed }
public record PayslipEmailRow(Guid EmployeeId, string EmployeeCode, string EmployeeName, PayslipEmailState State, string? Address, DateTimeOffset? QueuedAt,
    DateTimeOffset? SentAt, int Attempts, string? LastError);
public record PayslipEmailStatusView(Guid RunId, PayrollRunStatus RunStatus, bool ChannelConfigured, string ChannelName, IReadOnlyList<PayslipEmailRow> Rows,
    int NotQueued, int NoAddress, int Queued, int Sent, int Failed);
public record PayslipEmailInput(IReadOnlyList<Guid>? EmployeeIds);

/// <summary>
/// Getting an approved payroll to employees: a generic bank salary-transfer CSV (hr.personal, because it shows bank details) and
/// payslip PDFs by e-mail through the outbox. E-mails are queued once per payslip, so a retried request never sends twice; with no
/// e-mail provider configured they stay queued and are never reported as delivered.
/// </summary>
public class PayrollDistributionService(RajexDbContext db, DocumentPdfService pdfs, IEmailSender sender, AuditWriter audit, CompanyLanguages languages)
{
    public const string BankFileNotice =
        "Generic CSV for review or for re-keying into a bank's bulk-payment upload. Banks each publish their own file layout; converting to " +
        "a specific bank's format needs that bank's specification. The file is not sent to any bank from here.";

    private static void RequireCompanyWide(Actor actor)
    {
        if (actor.BranchScope is not null) throw new ForbiddenException("Payroll runs cover every branch; they need a user without a branch restriction.");
    }

    private async Task<PayrollRun> ApprovedRunAsync(Actor actor, Guid runId, CancellationToken ct)
    {
        var run = await db.PayrollRuns.AsNoTracking().Include(r => r.Payslips).FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Payroll not found.");
        if (run.Status != PayrollRunStatus.Approved) throw new BusinessRuleException("payroll.not_approved", "Only an approved payroll can be sent out.");
        return run;
    }

    // ------------------------------------------------------------------ bank transfer file

    private static readonly Regex IfscFormat = new("^[A-Z]{4}0[A-Z0-9]{6}$", RegexOptions.Compiled);

    /// <summary>Transfer reference: SAL + month + employee code, letters, digits and hyphens only, at most 30 characters.</summary>
    public static string Reference(DateOnly month, string code)
    {
        var r = Regex.Replace($"SAL{month:yyyyMM}-{code}", "[^A-Za-z0-9-]", "");
        return r.Length <= 30 ? r : r[..30];
    }

    /// <summary>Net pay per employee with bank details; employees without usable details are listed separately, never put in the file.</summary>
    public async Task<BankTransferView> BankTransferAsync(Actor actor, Guid runId, bool unpaidOnly, bool forDownload, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        actor.Require(Permissions.HrPersonal);
        RequireCompanyWide(actor);
        var run = await ApprovedRunAsync(actor, runId, ct);
        var slips = run.Payslips.Where(p => p.Net > 0 && (!unpaidOnly || p.SalaryPaymentId is null)).ToList();
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var rows = new List<BankTransferRow>();
        var missing = new List<BankTransferMissing>();
        foreach (var s in slips.OrderBy(s => emps[s.EmployeeId].Code))
        {
            var e = emps[s.EmployeeId];
            var acct = e.BankAccountNumber?.Trim();
            var ifsc = e.BankIfsc?.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(acct) || string.IsNullOrEmpty(ifsc))
                missing.Add(new BankTransferMissing(e.Id, e.Code, e.Name, s.Net, "Bank account number or IFSC missing"));
            else if (!IfscFormat.IsMatch(ifsc))
                missing.Add(new BankTransferMissing(e.Id, e.Code, e.Name, s.Net, "IFSC is not in the 11-character format"));
            else
                rows.Add(new BankTransferRow(e.Id, e.Code, e.Name, e.BankName, acct, ifsc, s.Net,
                    Reference(run.Month, e.Code),
                    s.SalaryPaymentId is not null));
        }
        if (forDownload)
        {
            // Who downloaded bank details, and for how many employees — not the details themselves.
            audit.Add(actor.CompanyId, "payroll.bank_file_exported", nameof(PayrollRun), run.Id, new { run.Month, employees = rows.Count, total = rows.Sum(r => r.Amount), unpaidOnly });
            await db.SaveChangesAsync(ct);
        }
        return new BankTransferView(run.Id, run.Month, unpaidOnly, rows, missing, rows.Sum(r => r.Amount), BankFileNotice);
    }

    // ------------------------------------------------------------------ payslip e-mail

    public static string Mask(string address)
    {
        var at = address.IndexOf('@');
        if (at <= 0) return "***";
        var local = address[..at];
        return (local.Length <= 2 ? local[..1] : local[..2]) + "***" + address[at..];
    }

    public async Task<PayslipEmailStatusView> EmailStatusAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollView);
        RequireCompanyWide(actor);
        var run = await db.PayrollRuns.AsNoTracking().Include(r => r.Payslips).FirstOrDefaultAsync(r => r.Id == runId && r.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Payroll not found.");
        var ids = run.Payslips.Select(p => p.EmployeeId).ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var queued = await (from p in db.PayslipEmails.AsNoTracking()
                            join m in db.EmailMessages.AsNoTracking() on p.EmailMessageId equals m.Id
                            where p.PayrollRunId == runId
                            select new { p.EmployeeId, p.MaskedAddress, p.CreatedAt, m.Status, m.SentAt, m.Attempts, m.LastError }).ToDictionaryAsync(x => x.EmployeeId, ct);
        var rows = run.Payslips.Select(p => emps[p.EmployeeId]).OrderBy(e => e.Code).Select(e =>
        {
            if (queued.TryGetValue(e.Id, out var q))
                return new PayslipEmailRow(e.Id, e.Code, e.Name, q.Status switch
                    {
                        EmailStatus.Sent => PayslipEmailState.Sent, EmailStatus.Failed => PayslipEmailState.Failed, _ => PayslipEmailState.Queued,
                    }, q.MaskedAddress, q.CreatedAt, q.SentAt, q.Attempts, q.LastError);
            var address = AddressOf(e);
            return new PayslipEmailRow(e.Id, e.Code, e.Name, address is null ? PayslipEmailState.NoAddress : PayslipEmailState.NotQueued,
                address is null ? null : Mask(address), null, null, 0, null);
        }).ToList();
        int N(PayslipEmailState s) => rows.Count(r => r.State == s);
        return new PayslipEmailStatusView(run.Id, run.Status, sender.IsConfigured, sender.Name, rows, N(PayslipEmailState.NotQueued), N(PayslipEmailState.NoAddress),
            N(PayslipEmailState.Queued), N(PayslipEmailState.Sent), N(PayslipEmailState.Failed));
    }

    /// <summary>Work e-mail first, otherwise the personal e-mail on file; null when neither is a valid address.</summary>
    private static string? AddressOf(Employee e)
    {
        foreach (var a in new[] { e.WorkEmail, e.PersonalEmail })
            if (!string.IsNullOrWhiteSpace(a) && MailAddress.TryCreate(a.Trim(), out var m) && m.Address == a.Trim()) return a.Trim();
        return null;
    }

    /// <summary>
    /// Queues the payslip PDF of every employee of an approved run (or those chosen) who has an e-mail address and has not been queued
    /// yet. The PDF is the one a user without hr.personal sees (no PAN, UAN or bank account), since e-mail is not a secure channel.
    /// </summary>
    public async Task<PayslipEmailStatusView> QueueEmailsAsync(Actor actor, Guid runId, PayslipEmailInput input, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // Concurrent requests for the same run queue each payslip once: the second waits here, then finds the rows the first wrote.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM payroll_runs WHERE id = {runId} AND company_id = {actor.CompanyId} FOR UPDATE", ct);
        var run = await ApprovedRunAsync(actor, runId, ct);
        var chosen = input.EmployeeIds is { Count: > 0 } c ? c.ToHashSet() : null;
        if (chosen is not null && chosen.Any(id => run.Payslips.All(p => p.EmployeeId != id)))
            throw new BusinessRuleException("payslip_email.employee", "An employee chosen is not in this payroll.");
        var done = (await db.PayslipEmails.AsNoTracking().Where(p => p.PayrollRunId == runId).Select(p => p.PayslipId).ToListAsync(ct)).ToHashSet();
        var slips = run.Payslips.Where(p => !done.Contains(p.Id) && (chosen is null || chosen.Contains(p.EmployeeId))).ToList();
        var ids = slips.Select(s => s.EmployeeId).ToList();
        var emps = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id)).ToDictionaryAsync(e => e.Id, ct);
        var company = await db.Companies.AsNoTracking().Where(x => x.Id == actor.CompanyId).Select(x => x.LegalName ?? x.Name).FirstAsync(ct);
        var plain = actor with { Permissions = actor.Permissions.Where(p => p != Permissions.HrPersonal).ToHashSet() };
        var month = run.Month.ToString("MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);
        var language = await languages.GetAsync(actor.CompanyId, ct);
        string Say(string template, params object[] values) => ServerText.SayIn(language, template, values);
        var queued = 0;
        foreach (var slip in slips)
        {
            var e = emps[slip.EmployeeId];
            if (AddressOf(e) is not { } to) continue;
            var (pdf, name) = await pdfs.PayslipAsync(plain, run.Id, e.Id, ct);
            var now = DateTimeOffset.UtcNow;
            var msg = new EmailMessage
            {
                CompanyId = actor.CompanyId, UserId = null, ToAddress = to, Subject = Say("Payslip for {0:date} - {1}", month, company).Truncate(250),
                Body = string.Join("\n\n", Say("Dear {0},", e.Name), Say("Your payslip for {0:date} is attached as a PDF.", month),
                    Say("This message was sent by {0}'s payroll system. If you were not expecting it, please tell your payroll team.", company)),
                Status = EmailStatus.Pending, NextAttemptAt = now, CreatedAt = now,
                AttachmentFileName = name, AttachmentContentType = "application/pdf", AttachmentContent = pdf,
            };
            db.EmailMessages.Add(msg);
            db.PayslipEmails.Add(new PayslipEmail
            {
                CompanyId = actor.CompanyId, PayrollRunId = run.Id, PayslipId = slip.Id, EmployeeId = e.Id, EmailMessageId = msg.Id, MaskedAddress = Mask(to),
                CreatedAt = now, CreatedBy = actor.UserId,
            });
            queued++;
        }
        if (queued > 0)
            audit.Add(actor.CompanyId, "payroll.payslips_emailed", nameof(PayrollRun), run.Id, new { run.Month, queued, providerConfigured = sender.IsConfigured });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await EmailStatusAsync(actor, runId, ct);
    }

    /// <summary>Puts failed payslip e-mails of the run back in the queue (the same messages; nothing is duplicated).</summary>
    public async Task<PayslipEmailStatusView> RetryFailedAsync(Actor actor, Guid runId, CancellationToken ct = default)
    {
        actor.Require(Permissions.PayrollManage);
        RequireCompanyWide(actor);
        await ApprovedRunAsync(actor, runId, ct);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        var ids = await db.PayslipEmails.AsNoTracking().Where(p => p.PayrollRunId == runId).Select(p => p.EmailMessageId).ToListAsync(ct);
        var failed = await db.EmailMessages.FromSqlInterpolated($"SELECT * FROM email_messages WHERE status = 'Failed' AND company_id = {actor.CompanyId} FOR UPDATE")
            .Where(m => ids.Contains(m.Id)).ToListAsync(ct);
        foreach (var m in failed) { m.Status = EmailStatus.Pending; m.Attempts = 0; m.NextAttemptAt = DateTimeOffset.UtcNow; }
        if (failed.Count > 0) audit.Add(actor.CompanyId, "payroll.payslip_emails_retried", nameof(PayrollRun), runId, new { count = failed.Count });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return await EmailStatusAsync(actor, runId, ct);
    }
}
