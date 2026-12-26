using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public class SequenceService(RajexDbContext db)
{
    /// <summary>
    /// Atomically allocates the next number for (company, branch, FY, document type).
    /// Must run inside the caller's transaction: the row lock is held until commit, so a rolled-back
    /// transaction releases its number and numbering stays gap-free.
    /// </summary>
    public async Task<string> NextAsync(Guid companyId, Guid branchId, Guid financialYearId, string documentType, string prefix, CancellationToken ct = default) =>
        (await NextManyAsync(companyId, branchId, financialYearId, documentType, prefix, 1, ct))[0];

    /// <summary>The next <paramref name="count"/> numbers in order, for documents created together; the same rules as for one number.</summary>
    public async Task<IReadOnlyList<string>> NextManyAsync(Guid companyId, Guid branchId, Guid financialYearId, string documentType, string prefix, int count, CancellationToken ct = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(count, 1);
        if (db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Document numbers must be allocated inside a transaction.");

        var conn = db.Database.GetDbConnection();
        await using DbCommand cmd = conn.CreateCommand();
        cmd.Transaction = db.Database.CurrentTransaction.GetDbTransaction();
        cmd.CommandText = """
            INSERT INTO document_sequences (id, company_id, branch_id, financial_year_id, document_type, prefix, last_number, created_at)
            VALUES (@id, @c, @b, @fy, @t, @p, @n, now())
            ON CONFLICT (company_id, branch_id, financial_year_id, document_type)
            DO UPDATE SET last_number = document_sequences.last_number + @n, updated_at = now()
            RETURNING last_number, prefix
            """;
        void P(string n, object v) { var p = cmd.CreateParameter(); p.ParameterName = n; p.Value = v; cmd.Parameters.Add(p); }
        P("id", Guid.NewGuid()); P("c", companyId); P("b", branchId); P("fy", financialYearId); P("t", documentType); P("p", prefix); P("n", (long)count);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        var last = reader.GetInt64(0);
        var storedPrefix = reader.GetString(1);
        await reader.CloseAsync();

        var (branchCode, fyCode) = await (
            from b in db.Branches
            from f in db.FinancialYears
            where b.Id == branchId && f.Id == financialYearId
            select new ValueTuple<string, string>(b.Code, f.Code)).FirstAsync(ct);

        return Enumerable.Range(0, count).Select(i => $"{storedPrefix}/{branchCode}/{fyCode}/{last - count + 1 + i:000000}").ToList();
    }
}
