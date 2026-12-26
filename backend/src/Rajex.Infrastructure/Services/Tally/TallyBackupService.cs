using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Purchasing;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services.Tally;

public record TallyVoucherCount(string Type, int Count, decimal Amount);
/// <summary>A closing balance: debit positive, credit negative.</summary>
public record TallyBalance(string Name, decimal Balance);
/// <summary>What a backup holds, for comparing with Tally before it is imported. Amounts: debit positive, credit negative.</summary>
public record TallyBackupPreview(string CompanyName, DateOnly From, DateOnly To, int Accounts, int Customers, int Suppliers, int Items,
    IReadOnlyList<TallyVoucherCount> Vouchers, int CancelledVouchers, int VouchersOutsideBooks, IReadOnlyList<TallyBalance> Groups, IReadOnlyList<TallyBalance> CashAndBank,
    decimal OpeningDifference, decimal OpeningStock, int ItemsWithoutGstRate, int ItemsWithoutHsn, int PartiesWithOtherBills, IReadOnlyList<TallyImportNote> Notes,
    [property: ServerText] string? Blocked);
public record TallyBackupResult(int Accounts, int Customers, int Suppliers, int Items, int Vouchers, int BalancesCompared, decimal OpeningDifference);

/// <summary>
/// Takes over a company from a Tally backup: accounts, customers, suppliers, items, opening balances and vouchers. All or nothing: everything is entered in one
/// transaction, and at its end the balance of every ledger must equal Tally's or the transaction is undone.
/// Vouchers become journals, so the books, party balances and reports agree with Tally; no stock movements or GST documents are made of them.
/// </summary>
public class TallyBackupService(RajexDbContext db, MasterDataService masters, CustomerService customers, SupplierService suppliers, ItemService items, JournalService journals, AuditWriter audit)
{
    /// <summary>Reading a backup takes several hundred MB of memory for a moment, so one is read at a time.</summary>
    private static readonly SemaphoreSlim OneAtATime = new(1);

    public static void Authorize(Actor actor)
    {
        foreach (var p in new[] { Permissions.AccountsManage, Permissions.CustomersManage, Permissions.SuppliersManage, Permissions.ItemsManage,
                     Permissions.JournalCreate, Permissions.JournalApprove, Permissions.JournalPost }) actor.Require(p);
    }

    private static async Task<TallyBackup> ReadAsync(ReadOnlyMemory<byte> file, CancellationToken ct)
    {
        await OneAtATime.WaitAsync(ct);
        try { return await Task.Run(() => TallyBackupReader.Read(file), ct); }
        finally { GiveBackMemory(); OneAtATime.Release(); }
    }

    /// <summary>The unpacked books are large and needed once; without this the server would keep their memory for a long time.</summary>
    public static void GiveBackMemory() => GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    // ── Preview ─────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    public async Task<TallyBackupPreview> PreviewAsync(Actor actor, ReadOnlyMemory<byte> file, CancellationToken ct = default)
    {
        Authorize(actor);
        var b = await ReadAsync(file, ct);
        var plan = new TallyImportPlan(b);
        string? blocked = null;
        try { await CheckCompanyAsync(actor, b, ct); }
        catch (BusinessRuleException ex) { blocked = ex.Message; }

        var closing = Closing(b);
        var groups = b.Groups.ToDictionary(g => g.Id, g => g.Name);
        List<TallyBalance> By(IEnumerable<TallyLedger> ledgers, Func<TallyLedger, string> name) => ledgers.GroupBy(name)
            .Select(g => new TallyBalance(g.Key, -g.Sum(l => closing[l.Id]))).Where(x => x.Balance != 0).ToList();
        var cash = plan.Accounts.Where(a => a.Subtype is AccountSubtype.Cash or AccountSubtype.Bank).Select(a => a.Code).ToHashSet();
        return new(b.CompanyName, b.BooksFrom, Last(b), plan.Accounts.Count(a => !a.IsGroup), plan.Customers.Count, plan.Suppliers.Count, plan.Items.Count,
            b.Vouchers.GroupBy(v => v.Type).Select(g => new TallyVoucherCount(g.Key, g.Count(), g.Sum(v => v.Entries.Where(e => e.Amount > 0).Sum(e => e.Amount)))).OrderByDescending(x => x.Count).ToList(),
            b.CancelledVouchers, b.VouchersOutsideBooks,
            By(b.Ledgers, l => l.Groups.Count == 0 ? l.Name : groups[l.Groups[^1]]), By(b.Ledgers.Where(l => cash.Contains(plan.CodeOfLedger[l.Id])), l => l.Name),
            -b.Ledgers.Sum(l => l.Opening), -b.Items.Sum(i => i.OpeningValue), b.Items.Count(i => i.GstRate is null), b.Items.Count(i => i.Hsn is null),
            b.Ledgers.Count(l => l.OpeningBills is { } bills && bills != l.Opening), plan.Notes, blocked);
    }

    private static DateOnly Last(TallyBackup b) => b.Vouchers.Count == 0 ? b.BooksFrom : b.Vouchers.Max(v => v.Date);
    /// <summary>Closing balance of every ledger, credit positive as in Tally.</summary>
    private static Dictionary<int, decimal> Closing(TallyBackup b)
    {
        var closing = b.Ledgers.ToDictionary(l => l.Id, l => l.Opening);
        foreach (var e in b.Vouchers.SelectMany(v => v.Entries)) closing[e.LedgerId] += e.Amount;
        return closing;
    }

    /// <summary>The import opens the books, so nothing may be posted yet, and every voucher needs an open period.</summary>
    private async Task CheckCompanyAsync(Actor actor, TallyBackup b, CancellationToken ct)
    {
        if (await db.Journals.AnyAsync(j => j.CompanyId == actor.CompanyId && Journal.LedgerStatuses.Contains(j.Status), ct))
            throw new BusinessRuleException("tally_backup.not_empty", "This company already has entries in its books. Import the backup into a new company.");
        var periods = await db.AccountingPeriods.AsNoTracking().Where(p => p.CompanyId == actor.CompanyId).ToListAsync(ct);
        foreach (var date in b.Vouchers.Select(v => v.Date).Append(b.BooksFrom).Distinct().Order())
        {
            var period = periods.FirstOrDefault(p => p.StartDate <= date && p.EndDate >= date)
                ?? throw new BusinessRuleException("period.missing", $"No accounting period exists for {date:yyyy-MM-dd}. Create the financial year first.");
            if (period.Status != Rajex.Domain.Organization.PeriodStatus.Open) throw new BusinessRuleException("period.closed", $"The accounting period {period.Name} is closed.");
        }
    }

    // ── Import ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary><paramref name="progress"/> gets the records entered so far and their number in all.</summary>
    public async Task<TallyBackupResult> ImportAsync(Actor actor, ReadOnlyMemory<byte> file, Action<int, int> progress, CancellationToken ct = default)
    {
        Authorize(actor);
        var b = await ReadAsync(file, ct);
        var plan = new TallyImportPlan(b);
        var branch = await db.Branches.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId && x.IsActive).OrderByDescending(x => x.IsHeadOffice).ThenBy(x => x.Code).Select(x => x.Id).FirstAsync(ct);
        actor.RequireBranch(branch);
        int done = 0, all = plan.Accounts.Count + plan.Customers.Count + plan.Suppliers.Count + plan.Items.Count + b.Vouchers.Count;
        void Step() { if (++done % 20 == 0) { db.ChangeTracker.Clear(); progress(done, all); } }
        progress(0, all);

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // One import at a time for a company; other work in it goes on.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR NO KEY UPDATE", ct);
        await CheckCompanyAsync(actor, b, ct);

        var targets = await AccountsAsync(actor, plan, Step, ct);
        await PartiesAsync(actor, plan, targets, Step, ct);
        await ItemsAsync(actor, plan, Step, ct);
        db.ChangeTracker.Clear();

        var target = plan.CodeOfLedger.ToDictionary(x => x.Key, x => targets[x.Value]);
        JournalLineInput Line(int ledger, decimal amount) => target[ledger] is var t && amount < 0
            ? new(t.Account, -amount, 0, PartyType: t.PartyType, PartyId: t.Party) : new(t.Account, 0, amount, PartyType: t.PartyType, PartyId: t.Party);
        var books = b.Vouchers.OrderBy(v => v.Date).ThenBy(v => v.Id).Select(v => new ImportedJournal(v.Date, JournalType.System,
            $"{v.Type}{(v.Number is null ? "" : " " + v.Number)}{(v.Narration is null ? "" : ": " + v.Narration)}", v.Number, v.Entries.Select(e => Line(e.LedgerId, e.Amount)).ToList())).ToList();

        var difference = b.Ledgers.Sum(l => l.Opening);
        var opening = b.Ledgers.Where(l => l.Opening != 0).Select(l => Line(l.Id, l.Opening)).ToList();
        if (opening.Count > 0)
        {
            var adjustment = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Subtype == AccountSubtype.OpeningBalance && !a.IsGroup && a.IsActive)
                .OrderBy(a => a.Code).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("import.parent", "Parent account '3300' not found.");
            if (difference != 0) opening.Add(difference > 0 ? new(adjustment, difference, 0) : new(adjustment, 0, -difference));
            books.Insert(0, new(b.BooksFrom, JournalType.Opening, $"Opening balances from Tally: {b.CompanyName}", null, opening));
        }
        var before = done;
        await journals.PostImportedAsync(actor, branch, books, n => progress(done = Math.Min(all, before + n), all), ct);

        var compared = await CompareAsync(actor, b, target, ct);
        var result = new TallyBackupResult(plan.Accounts.Count(a => !a.IsGroup), plan.Customers.Count, plan.Suppliers.Count, plan.Items.Count, b.Vouchers.Count, compared, -difference);
        audit.Add(actor.CompanyId, "tally.backup_imported", "Company", actor.CompanyId, new { b.CompanyName, b.CompanyId, from = b.BooksFrom, to = Last(b), result }, actor.UserId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>Where the entries of a Tally ledger go: an account, or the control account of a customer or supplier.</summary>
    private sealed record Target(Guid Account, PartyType? PartyType = null, Guid? Party = null);

    private async Task<Dictionary<string, Target>> AccountsAsync(Actor actor, TallyImportPlan plan, Action step, CancellationToken ct)
    {
        var known = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToDictionaryAsync(a => a.Code, StringComparer.OrdinalIgnoreCase, ct);
        var targets = new Dictionary<string, Target>();
        foreach (var a in plan.Accounts)
        {
            // Brought over earlier (the same code and name): used as it is.
            if (!known.TryGetValue(a.Code, out var account))
            {
                if (!known.TryGetValue(a.ParentCode, out var parent)) throw new BusinessRuleException("import.parent", $"Parent account '{a.ParentCode}' not found.");
                known[a.Code] = account = await masters.SaveAccountAsync(actor, null, new(a.Code, a.Name, a.Type, a.Subtype, parent.Id, a.IsGroup, a.Description), ct);
            }
            else if (account.Name != a.Name || account.Type != a.Type || account.IsGroup != a.IsGroup || !account.IsActive) throw new ConflictException("account.duplicate_code", $"Account code '{a.Code}' is already used.");
            targets[a.Code] = new(account.Id);
            step();
        }
        return targets;
    }

    private async Task PartiesAsync(Actor actor, TallyImportPlan plan, Dictionary<string, Target> targets, Action step, CancellationToken ct)
    {
        var knownCustomers = await db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).ToDictionaryAsync(c => c.Code, c => (c.Id, c.Name, Account: c.ReceivableAccountId), ct);
        foreach (var p in plan.Customers)
        {
            if (!knownCustomers.TryGetValue(p.Code, out var c))
            {
                var saved = await customers.SaveAsync(actor, null, new(p.Code, p.Name, null, p.Gstin, p.Pan, p.State, p.Address, null, null, null, p.Days), ct);
                c = (saved.Id, saved.Name, saved.ReceivableAccountId);
            }
            else if (c.Name != p.Name) throw new ConflictException("customer.duplicate_code", $"Customer code '{p.Code}' is already used.");
            targets[p.Code] = new(c.Account, PartyType.Customer, c.Id);
            step();
        }
        var knownSuppliers = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).ToDictionaryAsync(s => s.Code, s => (s.Id, s.Name, Account: s.PayableAccountId), ct);
        foreach (var p in plan.Suppliers)
        {
            if (!knownSuppliers.TryGetValue(p.Code, out var s))
            {
                var saved = await suppliers.SaveAsync(actor, null, new(p.Code, p.Name, null, p.Gstin, p.Pan, p.State, p.Address, null, null, p.Days), ct);
                s = (saved.Id, saved.Name, saved.PayableAccountId);
            }
            else if (s.Name != p.Name) throw new ConflictException("supplier.duplicate_code", $"Supplier code '{p.Code}' is already used.");
            targets[p.Code] = new(s.Account, PartyType.Supplier, s.Id);
            step();
        }
    }

    private async Task ItemsAsync(Actor actor, TallyImportPlan plan, Action step, CancellationToken ct)
    {
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId).ToDictionaryAsync(u => u.Code, u => u.Id, StringComparer.OrdinalIgnoreCase, ct);
        foreach (var unit in plan.Items.Select(i => i.Unit).Distinct().Where(u => !units.ContainsKey(u)))
            units[unit] = (await items.SaveUnitAsync(actor, null, new(unit, unit, true), ct)).Id;
        var known = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId).ToDictionaryAsync(i => i.Code, i => i.Name, ct);
        foreach (var i in plan.Items)
        {
            if (!known.TryGetValue(i.Code, out var name))
                await items.SaveAsync(actor, null, new(i.Code, null, i.Name, null, null, units[i.Unit], i.IsService ? ItemType.Service : ItemType.Stock, i.Hsn, i.GstRate, null, null, false, false, 0, 0, null, null, null, null), ct);
            else if (name != i.Name) throw new ConflictException("item.duplicate", $"An item with SKU {i.Code} already exists.");
            step();
        }
    }

    /// <summary>The balance of every ledger as posted, compared with Tally's: any difference undoes the import.</summary>
    private async Task<int> CompareAsync(Actor actor, TallyBackup b, Dictionary<int, Target> target, CancellationToken ct)
    {
        var posted = await (from l in db.JournalLines
                            join j in db.Journals on l.JournalId equals j.Id
                            where j.CompanyId == actor.CompanyId && j.SourceType == JournalService.TallySource && Journal.LedgerStatuses.Contains(j.Status)
                            group l by new { l.AccountId, l.PartyId } into g
                            select new { g.Key, Balance = g.Sum(x => x.Credit - x.Debit) }).ToDictionaryAsync(x => (x.Key.AccountId, x.Key.PartyId), x => x.Balance, ct);
        var closing = Closing(b);
        foreach (var l in b.Ledgers)
            if (posted.GetValueOrDefault((target[l.Id].Account, target[l.Id].Party)) != closing[l.Id])
                throw new BusinessRuleException("tally_backup.balance", $"The balance of {l.Name} would not equal Tally's. Nothing was imported.");
        return b.Ledgers.Count;
    }
}
