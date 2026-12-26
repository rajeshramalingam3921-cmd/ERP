using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Rajex.Domain.Accounting;
using Rajex.Domain.Audit;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Domain.Notifications;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services.Tally;

/// <summary>The import that can be undone: what it brought over, how many of those records were changed since, and why it cannot be undone (if so).</summary>
public record TallyUndoPreview(DateTimeOffset ImportedAt, string? ImportedBy, int Journals, int Accounts, int Customers, int Suppliers, int Items, int Changed,
    [property: ServerText] string? Blocked);
public record TallyUndoResult(int Journals, int Accounts, int Customers, int Suppliers, int Items);

/// <summary>
/// Takes the import of a Tally backup back out of a company, as if it had not been made. This deletes posted journals, which nothing else in the ERP can do, so it is only
/// possible while the books hold nothing but the import and nothing else uses what it brought over. What it brought over is read from the audit log, which cannot be changed.
/// </summary>
public class TallyImportUndoService(RajexDbContext db, JournalService journals, AuditWriter audit)
{
    private const string Imported = "tally.backup_imported", Undone = "tally.import_undone";
    private const string AccountCreated = "account.created", CustomerCreated = "customer.created", SupplierCreated = "supplier.created", ItemCreated = "item.created", UnitCreated = "unit.created";
    private static readonly string[] Created = [AccountCreated, CustomerCreated, SupplierCreated, ItemCreated, UnitCreated];
    private static readonly Type[] BroughtOver = [typeof(Account), typeof(Customer), typeof(Supplier), typeof(Item), typeof(Unit), typeof(Journal), typeof(JournalLine)];

    public static void Authorize(Actor actor)
    {
        TallyBackupService.Authorize(actor);
        actor.Require(Permissions.CompanyManage);
    }

    private sealed record Import(AuditLog Entry, ILookup<string, Guid> Records)
    {
        public List<Guid> Of(string action) => Records[action].ToList();
    }

    /// <summary>The latest import into the company that was not undone. Every record it created is in the audit log under the same reference.</summary>
    private async Task<Import?> FindAsync(Guid company, CancellationToken ct)
    {
        var undone = await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == company && a.Action == Undone).Select(a => a.EntityId).ToListAsync(ct);
        var entry = (await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == company && a.Action == Imported && a.CorrelationId != null).OrderByDescending(a => a.Id).ToListAsync(ct))
            .FirstOrDefault(a => !undone.Contains(a.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        if (entry is null) return null;
        var records = await db.AuditLogs.AsNoTracking()
            .Where(a => a.CompanyId == company && a.CorrelationId == entry.CorrelationId && a.UserId == entry.UserId && a.Id < entry.Id && Created.Contains(a.Action) && a.EntityId != null)
            .Select(a => new { a.Action, a.EntityId }).ToListAsync(ct);
        return new(entry, records.ToLookup(r => r.Action, r => Guid.Parse(r.EntityId!)));
    }

    /// <summary>The import that can be undone; null when there is none.</summary>
    public async Task<TallyUndoPreview?> PreviewAsync(Actor actor, CancellationToken ct = default)
    {
        Authorize(actor);
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await FindAsync(actor.CompanyId, ct) is not { } import) return null;
        string? blocked = null;
        try { await RequireRemovableAsync(actor, import, ct); }
        catch (BusinessRuleException ex) { blocked = ex.Message; }
        var ids = import.Records.SelectMany(g => g).Select(id => id.ToString()).ToList();
        var changed = await db.AuditLogs.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.Id > import.Entry.Id && ids.Contains(a.EntityId!)).Select(a => a.EntityId).Distinct().CountAsync(ct);
        return new(import.Entry.Timestamp, await db.Users.Where(u => u.Id == import.Entry.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct),
            await db.Journals.CountAsync(j => j.CompanyId == actor.CompanyId && j.SourceType == JournalService.TallySource, ct),
            await LedgersAsync(import, ct), import.Records[CustomerCreated].Count(), import.Records[SupplierCreated].Count(), import.Records[ItemCreated].Count(), changed, blocked);
    }

    /// <summary><paramref name="confirm"/> is the code of the company, typed by the user.</summary>
    public async Task<TallyUndoResult> UndoAsync(Actor actor, string? confirm, CancellationToken ct = default)
    {
        Authorize(actor);
        var code = await db.Companies.Where(c => c.Id == actor.CompanyId).Select(c => c.Code).FirstAsync(ct);
        if (!string.Equals(confirm?.Trim(), code, StringComparison.OrdinalIgnoreCase))
            throw new BusinessRuleException("tally_backup.confirm", $"Type the company code {code} to confirm.");

        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        // The same lock as the import takes: neither runs while the other does.
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM companies WHERE id = {actor.CompanyId} FOR NO KEY UPDATE", ct);
        var import = await FindAsync(actor.CompanyId, ct) ?? throw new BusinessRuleException("tally_backup.nothing_to_undo", "There is no Tally import to undo in this company.");
        await RequireRemovableAsync(actor, import, ct);

        var removed = await journals.RemoveImportedAsync(actor, ct);
        List<Guid> itemIds = import.Of(ItemCreated), unitIds = import.Of(UnitCreated), customerIds = import.Of(CustomerCreated), supplierIds = import.Of(SupplierCreated), accountIds = import.Of(AccountCreated);
        var items = await db.Items.Where(x => x.CompanyId == actor.CompanyId && itemIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        await db.Units.Where(x => x.CompanyId == actor.CompanyId && unitIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var customers = await db.Customers.Where(x => x.CompanyId == actor.CompanyId && customerIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var suppliers = await db.Suppliers.Where(x => x.CompanyId == actor.CompanyId && supplierIds.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var ledgers = await LedgersAsync(import, ct);
        await db.Accounts.Where(x => x.CompanyId == actor.CompanyId && accountIds.Contains(x.Id)).ExecuteDeleteAsync(ct);

        var result = new TallyUndoResult(removed, ledgers, customers, suppliers, items);
        audit.Add(actor.CompanyId, Undone, nameof(AuditLog), import.Entry.Id, new { importedAt = import.Entry.Timestamp, result }, actor.UserId);
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return result;
    }

    /// <summary>Accounts without groups, as the import counts them.</summary>
    private Task<int> LedgersAsync(Import import, CancellationToken ct)
    {
        var ids = import.Of(AccountCreated);
        return db.Accounts.CountAsync(a => ids.Contains(a.Id) && !a.IsGroup, ct);
    }

    private async Task RequireRemovableAsync(Actor actor, Import import, CancellationToken ct)
    {
        await journals.RequireImportedRemovableAsync(actor, lockPeriods: false, ct);
        if (await UsedElsewhereAsync(actor.CompanyId, import, ct) is { } user)
            throw new BusinessRuleException("tally_backup.in_use", $"The import cannot be undone, since other records use what it brought over: {user}.");
    }

    /// <summary>
    /// The first table, as a reference such as "BANK ACCOUNTS", with a row that points at an imported record and is not itself part of the import. Every reference the data
    /// model knows is looked at, so a table added later is covered too. What belongs to a record, such as an item's other units, goes with it.
    /// </summary>
    private async Task<string?> UsedElsewhereAsync(Guid company, Import import, CancellationToken ct)
    {
        await db.Database.ExecuteSqlRawAsync("CREATE TEMP TABLE tally_undo (id uuid PRIMARY KEY) ON COMMIT DROP", ct);
        var records = import.Records.SelectMany(g => g).Distinct().ToArray();
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO tally_undo SELECT unnest({records})", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO tally_undo SELECT id FROM journals WHERE company_id = {company} AND source_type = {JournalService.TallySource}", ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO tally_undo SELECT l.id FROM journal_lines l JOIN journals j ON j.id = l.journal_id WHERE j.company_id = {company} AND j.source_type = {JournalService.TallySource}", ct);
        await db.Database.ExecuteSqlRawAsync("ANALYZE tally_undo", ct);

        var sql = new StringBuilder();
        foreach (var (table, column, hasId) in References())
        {
            if (sql.Length > 0) sql.Append(" UNION ALL ");
            sql.Append($"SELECT '{table}' AS \"Value\" WHERE EXISTS (SELECT 1 FROM \"{table}\" x JOIN tally_undo u ON u.id = x.\"{column}\"");
            if (hasId) sql.Append(" WHERE NOT EXISTS (SELECT 1 FROM tally_undo own WHERE own.id = x.id)");
            sql.Append(')');
        }
        // Only names of the data model stand in this text, nothing a user typed.
#pragma warning disable EF1002
        var used = await db.Database.SqlQueryRaw<string>(sql.ToString()).ToListAsync(ct);
#pragma warning restore EF1002
        return used.Order(StringComparer.Ordinal).FirstOrDefault()?.Replace('_', ' ').ToUpperInvariant();
    }

    private IEnumerable<(string Table, string Column, bool HasId)> References()
    {
        foreach (var type in db.Model.GetEntityTypes())
        {
            if (type.GetTableName() is not { } table || type.ClrType == typeof(Notification)) continue;
            var at = StoreObjectIdentifier.Table(table, type.GetSchema());
            var hasId = type.FindPrimaryKey()?.Properties is [{ Name: "Id" }];
            foreach (var p in type.GetProperties().Where(p => p.ClrType == typeof(Guid) || p.ClrType == typeof(Guid?)))
            {
                var keys = p.GetContainingForeignKeys().ToList();
                // A column that names a record of any kind (attachments, for example) has no foreign key; the ids are unique over all tables, so it is looked at as well.
                var points = keys.Count > 0 ? keys.Any(k => BroughtOver.Contains(k.PrincipalEntityType.ClrType) && k.DeleteBehavior != DeleteBehavior.Cascade)
                    : !p.IsPrimaryKey() && p.Name != "CompanyId" && !p.Name.EndsWith("By", StringComparison.Ordinal) && !p.Name.EndsWith("UserId", StringComparison.Ordinal);
                if (points && p.GetColumnName(at) is { } column) yield return (table, column, hasId);
            }
        }
    }
}
