using System.Net;
using System.Text.Json.Nodes;
using Npgsql;

namespace Rajex.Tests.Integration;

[Collection("api")]
public class BankReconciliationTests(ApiFixture fx)
{
    private static Guid Id(JsonNode n) => n["id"]!.GetValue<Guid>();
    private static decimal D(JsonNode n, string p) => n[p]!.GetValue<decimal>();

    private static readonly object Mapping = new
    {
        dateColumn = 0, descriptionColumn = 1, referenceColumn = 2, withdrawalColumn = 3, depositColumn = 4, balanceColumn = 5, dateFormat = "dd/MM/yyyy", hasHeader = true,
    };

    // Newest first, as many banks export; Indian digit grouping.
    private const string April =
        "Date,Narration,Ref,Withdrawal,Deposit,Balance\n" +
        "30/04/2026,Bank charges incl GST,,118.00,,\"92,882.00\"\n" +
        "21/04/2026,Cash deposit,,,\"8,000.00\",\"93,000.00\"\n" +
        "06/04/2026,CHQ 100231 rent,100231,\"15,000.00\",,\"85,000.00\"\n" +
        "01/04/2026,Capital introduced,,,\"1,00,000.00\",\"1,00,000.00\"\n";

    private static Guid BankLine(CompanyCtx co, JsonNode journal) =>
        journal["lines"]!.AsArray().First(l => l!["accountId"]!.GetValue<Guid>() == co.Accounts["1121"])!["id"]!.GetValue<Guid>();

    private static string Base(CompanyCtx co) => $"{co.Base}/bank";

    [PgFact]
    public async Task Statement_import_matching_and_reconciliation()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var bank = co.Accounts["1121"];
        var j1 = await co.PostJournalAsync("2026-04-01", new Line("1121", 100000, 0), new Line("3100", 0, 100000));
        var j2 = await co.PostJournalAsync("2026-04-05", new Line("5400", 15000, 0), new Line("1121", 0, 15000));
        var j3 = await co.PostJournalAsync("2026-04-20", new Line("1121", 8000, 0), new Line("4100", 0, 8000));
        var j4 = await co.PostJournalAsync("2026-04-28", new Line("5500", 2500, 0), new Line("1121", 0, 2500)); // cheque not yet presented

        var accounts = (await co.Admin.GetAsync($"{Base(co)}/accounts")).Body!.AsArray();
        var acc = accounts.Single(a => Id(a!) == bank)!;
        Assert.Equal(90500m, D(acc, "bookBalance"));
        Assert.Equal(4, acc["unmatchedBookLines"]!.GetValue<int>());

        // Preview: first the raw rows to choose columns, then the parsed lines.
        var raw = (await co.Admin.PostAsync($"{Base(co)}/statements/preview", new { bankAccountId = bank, csv = April })).Body!;
        Assert.Equal(5, raw["totalRows"]!.GetValue<int>());
        var pv = (await co.Admin.PostAsync($"{Base(co)}/statements/preview", new { bankAccountId = bank, csv = April, mapping = Mapping })).Body!;
        Assert.Empty(pv["errors"]!.AsArray());
        Assert.Equal(4, pv["lineCount"]!.GetValue<int>());
        Assert.Equal(0m, D(pv, "openingBalance"));
        Assert.Equal(92882m, D(pv, "closingBalance"));
        Assert.True(pv["reversed"]!.GetValue<bool>());

        var imp = await co.Admin.PostAsync($"{Base(co)}/statements", new { bankAccountId = bank, fileName = "april.csv", csv = April, mapping = Mapping });
        imp.EnsureOk();
        var statementId = Id(imp.Body!);
        Assert.Equal(4, imp.Body!["lines"]!.GetValue<int>());
        Assert.Equal("statement.duplicate", (await co.Admin.PostAsync($"{Base(co)}/statements", new { bankAccountId = bank, csv = April, mapping = Mapping })).Code);

        // Suggestions pair the three entries that are in both; nothing is matched until accepted.
        var sugR = await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/suggestions?from=2026-04-01&to=2026-04-30");
        sugR.EnsureOk();
        var sug = sugR.Body!.AsArray();
        Assert.Equal(3, sug.Count);
        Assert.Contains(sug, s => s!["reason"]!.GetValue<string>() == "Same amount and date");
        var acc2 = (await co.Admin.PostAsync($"{Base(co)}/matches/accept", new
        {
            bankAccountId = bank,
            pairs = sug.Select(s => new { statementLineId = s!["statementLineId"]!.GetValue<Guid>(), journalLineId = s["journalLineId"]!.GetValue<Guid>() }),
        }));
        acc2.EnsureOk();
        Assert.Equal(3, acc2.Body!["matched"]!.GetValue<int>());

        // Reconciliation at month end: the unpresented cheque and the bank charges explain the difference.
        var r = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/reconciliation?asOf=2026-04-30")).Body!;
        Assert.Equal(90500m, D(r, "bookBalance"));
        Assert.Equal(-2500m, D(r["paymentsNotPresented"]!.AsArray().Single()!, "amount"));
        Assert.Equal(-118m, D(r["bankDebitsNotInBooks"]!.AsArray().Single()!, "amount"));
        Assert.Empty(r["depositsNotCredited"]!.AsArray());
        Assert.Equal(92882m, D(r, "calculatedBankBalance"));
        Assert.Equal(92882m, D(r, "statementBalance"));
        Assert.Equal(0m, D(r, "difference"));
        var mid = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/reconciliation?asOf=2026-04-10")).Body!;
        Assert.Equal(85000m, D(mid, "bookBalance"));
        Assert.Equal(0m, D(mid, "difference"));

        // Record the charges in the books and match them by hand.
        var ws = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/workspace?from=2026-04-01&to=2026-04-30")).Body!;
        var charges = ws["statementLines"]!.AsArray().Single()!;
        Assert.Equal(-118m, D(charges, "amount"));
        Assert.Single(ws["bookLines"]!.AsArray()); // the unpresented cheque
        Assert.Equal(3, ws["matches"]!.AsArray().Count);
        var j5 = await co.PostJournalAsync("2026-04-30", new Line("5700", 118, 0), new Line("1121", 0, 118));
        Assert.Equal("bank_match.amount", (await co.Admin.PostAsync($"{Base(co)}/matches",
            new { bankAccountId = bank, statementLineIds = new[] { Id(charges) }, journalLineIds = new[] { BankLine(co, j4) } })).Code);
        var m = await co.Admin.PostAsync($"{Base(co)}/matches", new { bankAccountId = bank, statementLineIds = new[] { Id(charges) }, journalLineIds = new[] { BankLine(co, j5) } });
        m.EnsureOk();
        Assert.Equal(HttpStatusCode.Conflict, (await co.Admin.PostAsync($"{Base(co)}/matches",
            new { bankAccountId = bank, statementLineIds = new[] { Id(charges) }, journalLineIds = new[] { BankLine(co, j5) } })).Status);
        // A ledger line of another account cannot be matched.
        var rentLine = j2["lines"]!.AsArray().First(l => l!["accountId"]!.GetValue<Guid>() == co.Accounts["5400"])!["id"]!.GetValue<Guid>();
        Assert.Equal("bank_match.line", (await co.Admin.PostAsync($"{Base(co)}/matches",
            new { bankAccountId = bank, journalLineIds = new[] { rentLine, BankLine(co, j4) } })).Code);
        r = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/reconciliation?asOf=2026-04-30")).Body!;
        Assert.Empty(r["bankDebitsNotInBooks"]!.AsArray());
        Assert.Equal(0m, D(r, "difference"));

        // An entry and its reversal cancel out and can be matched together without a statement line.
        var j6 = await co.PostJournalAsync("2026-04-29", new Line("5800", 700, 0), new Line("1121", 0, 700));
        var rev = await co.Admin.PostAsync($"{co.Base}/journals/{Id(j6)}/reverse", new { reversalDate = "2026-04-29", reason = "Duplicate" });
        rev.EnsureOk();
        (await co.Admin.PostAsync($"{Base(co)}/matches", new { bankAccountId = bank, journalLineIds = new[] { BankLine(co, j6), BankLine(co, rev.Body!) } })).EnsureOk();

        // Unmatch puts the lines back.
        (await co.Admin.DeleteAsync($"{Base(co)}/matches/{Id(m.Body!)}")).EnsureStatus(HttpStatusCode.NoContent);
        ws = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/workspace?from=2026-04-01&to=2026-04-30")).Body!;
        Assert.Single(ws["statementLines"]!.AsArray());
        Assert.Equal(2, ws["bookLines"]!.AsArray().Count);

        // Statements follow each other: May's must open with April's closing balance.
        const string may = "Date,Narration,Ref,Amount\n03/05/2026,NEFT from customer,UTR555,5000.00\n";
        var mayMap = new { dateColumn = 0, descriptionColumn = 1, referenceColumn = 2, amountColumn = 3, dateFormat = "dd/MM/yyyy" };
        Assert.Equal("statement.balance", (await co.Admin.PostAsync($"{Base(co)}/statements", new { bankAccountId = bank, csv = may, mapping = mayMap })).Code);
        Assert.Equal("statement.continuity", (await co.Admin.PostAsync($"{Base(co)}/statements",
            new { bankAccountId = bank, csv = may, mapping = mayMap, openingBalance = 90000, closingBalance = 95000 })).Code);
        Assert.Equal("statement.balance", (await co.Admin.PostAsync($"{Base(co)}/statements",
            new { bankAccountId = bank, csv = may, mapping = mayMap, openingBalance = 92882, closingBalance = 99999 })).Code);
        var mayImp = await co.Admin.PostAsync($"{Base(co)}/statements", new { bankAccountId = bank, csv = may, mapping = mayMap, openingBalance = 92882, closingBalance = 97882 });
        mayImp.EnsureOk();
        Assert.Equal("statement.invalid", (await co.Admin.PostAsync($"{Base(co)}/statements",
            new { bankAccountId = bank, csv = "Date,Narration,Ref,Amount\n40/05/2026,x,,1\n", mapping = mayMap, openingBalance = 97882, closingBalance = 97883 })).Code);

        // Only the latest statement, and only while unmatched, can be removed.
        Assert.Equal("statement.not_latest", (await co.Admin.DeleteAsync($"{Base(co)}/statements/{statementId}")).Code);
        (await co.Admin.DeleteAsync($"{Base(co)}/statements/{Id(mayImp.Body!)}")).EnsureStatus(HttpStatusCode.NoContent);
        var stmts = (await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/statements")).Body!.AsArray();
        Assert.Single(stmts);
        Assert.False(stmts[0]!["canDelete"]!.GetValue<bool>()); // has matched lines

        // CSV export.
        var csv = await co.Admin.Http.GetAsync($"{Base(co)}/accounts/{bank}/reconciliation?asOf=2026-04-30&format=csv");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Contains("Balance per bank statement", await csv.Content.ReadAsStringAsync());

        // The database refuses edits to statement lines and unbalanced matches, even outside the application.
        await using var conn = new NpgsqlConnection(fx.ConnectionString);
        await conn.OpenAsync();
        var ex = await Assert.ThrowsAsync<PostgresException>(() =>
            new NpgsqlCommand($"UPDATE bank_statement_lines SET amount = 1 WHERE statement_id = '{statementId}'", conn).ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex.MessageText);
        var matchId = Guid.NewGuid();
        var ex2 = await Assert.ThrowsAsync<PostgresException>(() => new NpgsqlCommand(
            $"BEGIN; INSERT INTO bank_matches (id, company_id, bank_account_id, amount, suggested, created_at) VALUES ('{matchId}', '{co.Id}', '{bank}', 5, false, now()); " +
            $"INSERT INTO bank_match_journal_lines (match_id, journal_line_id) VALUES ('{matchId}', '{BankLine(co, j4)}'); COMMIT;", conn).ExecuteNonQueryAsync());
        Assert.Contains("ledger_integrity", ex2.MessageText);
    }

    [PgFact]
    public async Task Permissions_branch_scope_and_unconfigured_provider()
    {
        var co = await fx.NewCompanyAsync(requireApproval: false);
        var bank = co.Accounts["1121"];
        var (viewer, _) = await co.UserAsync("Viewer");
        (await viewer.GetAsync($"{Base(co)}/accounts")).EnsureOk();
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.PostAsync($"{Base(co)}/statements/preview", new { bankAccountId = bank, csv = April })).Status);
        var (hr, _) = await co.UserAsync("HR");
        Assert.Equal(HttpStatusCode.Forbidden, (await hr.GetAsync($"{Base(co)}/accounts")).Status);

        var blr = Id((await co.Admin.PostAsync($"{co.Base}/branches", new { code = "BLR", name = "Bengaluru" })).Body!);
        var email = $"b{Guid.NewGuid():N}@test.rajex";
        (await co.Admin.PostAsync($"{co.Base}/users", new { email, fullName = "Branch accountant", initialPassword = ApiFixture.UserPassword,
            roles = new[] { new { roleId = co.Roles["Accountant"], branchId = (Guid?)blr } } })).EnsureOk();
        var branchUser = await fx.LoginAsync(email, ApiFixture.UserPassword);
        Assert.Equal(HttpStatusCode.Forbidden, (await branchUser.GetAsync($"{Base(co)}/accounts")).Status);

        // Only bank ledgers can be reconciled.
        Assert.Equal(HttpStatusCode.NotFound, (await co.Admin.GetAsync($"{Base(co)}/accounts/{co.Accounts["1110"]}/statements")).Status);

        // No banking connection is configured: the status says so and a fetch is refused, never simulated.
        var p = (await co.Admin.GetAsync($"{Base(co)}/provider")).Body!;
        Assert.False(p["isConfigured"]!.GetValue<bool>());
        var f = await co.Admin.PostAsync($"{Base(co)}/statements/fetch", new { bankAccountId = bank, from = "2026-04-01", to = "2026-04-30" });
        Assert.Equal(HttpStatusCode.ServiceUnavailable, f.Status);
        Assert.Equal("banking.not_configured", f.Code);
        Assert.Empty((await co.Admin.GetAsync($"{Base(co)}/accounts/{bank}/statements")).Body!.AsArray());
    }
}
