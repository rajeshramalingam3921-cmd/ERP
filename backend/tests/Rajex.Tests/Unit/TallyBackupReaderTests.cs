using System.Text;
using Rajex.Domain.Common;
using Rajex.Infrastructure.Services.Tally;
using static Rajex.Tests.Unit.TallySample;

namespace Rajex.Tests.Unit;

/// <summary>Reading a Tally backup: everything in it that counts is read, and what is damaged, incomplete or unknown is refused.</summary>
public class TallyBackupReaderTests
{
    private static string Refusal(byte[] file) => Assert.Throws<BusinessRuleException>(() => TallyBackupReader.Read(file)).Code;

    [Fact]
    public void Reads_the_company_its_masters_and_its_books()
    {
        var b = TallyBackupReader.Read(new TallySample().Build());

        Assert.Equal(("Sample Traders", new DateOnly(2026, 4, 1)), (b.CompanyName, b.BooksFrom));
        Assert.Equal([12, 5, 2], b.Groups.Single(g => g.Name == "South customers").Path);
        Assert.Equal(10, b.Ledgers.Count);
        Assert.Equal(180m, b.Ledgers.Sum(l => l.Opening));
        var anbu = b.Ledgers.Single(l => l.Id == Anbu);
        Assert.Equal((-1180m, "33AABCA1234B1Z5", "12 Market Street, Salem, 636001", 45, -1180m), (anbu.Opening, anbu.Gstin, anbu.Address, anbu.CreditDays, anbu.OpeningBills));
        var bharat = b.Ledgers.Single(l => l.Id == Bharat);
        Assert.Equal(("29AABCB1234B1Z", "Karnataka", 2000m), (bharat.Gstin, bharat.State, bharat.OpeningBills));
        Assert.Equal(new TallyItem(32, "Ponni rice", "Rice", "KGS", "10063010", 5m, -900m), b.Items[0]);
        Assert.Equal(new TallyItem(33, "Delivery", null, null, "996511", null, 0m), b.Items[1]);

        // Not taken: the open cheques of the bank reconciliation, a memorandum, an optional journal and a cancelled payment.
        Assert.Equal([2, 3, 4, 5, 9, 10], b.Vouchers.Select(v => v.Id));
        Assert.Equal((1, 2), (b.CancelledVouchers, b.VouchersOutsideBooks));
        var sale = b.Vouchers[0];
        Assert.Equal(("GST sales", "S/1", new DateOnly(2026, 4, 2), "Rice for the feast"), (sale.Type, sale.Number, sale.Date, sale.Narration));
        Assert.Equal([new(Anbu, -1050m), new(Sales, 1000m), new(Tax, 50m)], sale.Entries);
        Assert.Equal(3, b.Vouchers[^1].Entries.Count);
    }

    [Fact]
    public void Takes_the_backup_out_of_a_zip_or_rar_archive()
    {
        var file = new TallySample().Build();
        const string name = "Tally 05-06-2026/TDBK1800_100005.001";
        foreach (var archive in new[] { Zip(("readme.txt", [1, 2, 3]), (name, file)), Rar(name.Replace('/', '\\'), file) })
            Assert.Equal(6, TallyBackupReader.Read(archive).Vouchers.Count);

        Assert.Equal("tally_backup.several", Refusal(Zip(("a.001", file), ("b.001", file))));
        Assert.Equal("tally_backup.not_a_backup", Refusal(Zip(("books.xml", file))));
        Assert.Equal("tally_backup.damaged", Refusal(Zip((name, file))[..^400]));
    }

    [Fact]
    public void Refuses_a_file_that_is_no_backup()
    {
        foreach (var file in new[] { [], Encoding.UTF8.GetBytes("<ENVELOPE><BODY/></ENVELOPE>"), "Apex Traders"u8.ToArray(), Noise(), new byte[5000], Compress(Encoding.UTF8.GetBytes(new string('x', 9000))) })
            Assert.Equal("tally_backup.not_a_backup", Refusal(file));
    }

    [Fact]
    public void Refuses_a_damaged_or_incomplete_backup()
    {
        var data = new TallySample().Data();
        var file = Compress(data);
        Assert.Equal("tally_backup.damaged", Refusal(file[..(file.Length / 2)]));
        Assert.Equal("tally_backup.damaged", Refusal(Compress(data[..^300])));
        Assert.Equal("tally_backup.unknown", Refusal([.. file, .. new byte[200_000]]));                     // something follows that would be left out
        Assert.Equal("tally_backup.unknown", Refusal(Compress([.. data, .. data])));                         // two companies
        Assert.Equal("tally_backup.size", Assert.Throws<BusinessRuleException>(() => TallyBackupFile.Open(file, 20_000)).Code);
    }

    [Fact]
    public void Refuses_books_that_do_not_agree_with_the_totals_Tally_keeps()
    {
        Assert.Equal("tally_backup.unknown", Refusal(new TallySample { Lost = 5 }.Build()));                  // a voucher that others point at is missing
        Assert.Equal("tally_backup.unknown", Refusal(new TallySample { Misread = (3, 10) }.Build()));         // balanced, but not what Tally added up
        Assert.Equal("tally_backup.unknown", Refusal(With(s => s.Vouchers.Add(new(11, JournalType, "3", new(2026, 5, 4), null, (Rent, -10), (Cash, 9))))));
        Assert.Equal("tally_backup.unknown", Refusal(With(s => s.Vouchers.Add(new(11, JournalType, "3", new(2026, 5, 4), null, (Rent, -10), (999, 10))))));
        Assert.Equal("tally_backup.unknown", Refusal(With(s => s.Vouchers.Add(new(11, JournalType, "3", new(2026, 3, 4), null, (Rent, -10), (Cash, 10))))));     // before the books
        Assert.Equal("tally_backup.unknown", Refusal(With(s => s.Masters.Add(new(50, 3, "Half paise", 11, Money(0xa2b, 0.005m))))));
        Assert.Equal("tally_backup.unknown", Refusal(With(s => s.Masters.Add(new(50, 3, "New kind of field", 11, [[0, 0, 5, 0, 0, 0x33, 1, 2]])))));
    }
    /// <summary>A picture or any other packed file: every pair of bytes stands in it somewhere, also those that look like the start of the data.</summary>
    private static byte[] Noise() { var b = new byte[300_000]; new Random(1).NextBytes(b); return b; }
    private static byte[] With(Action<TallySample> change) { var s = new TallySample(); change(s); return s.Build(); }

    [Fact]
    public void Plans_what_the_ERP_gets()
    {
        var plan = new TallyImportPlan(TallyBackupReader.Read(new TallySample().Build()));

        Assert.Equal(("C24", "33", 45), (plan.Customers.Single().Code, plan.Customers.Single().State, plan.Customers.Single().Days));
        Assert.Equal(("S25", null, "29"), (plan.Suppliers.Single().Code, plan.Suppliers.Single().Gstin, plan.Suppliers.Single().State));
        Assert.Equal([new("Bharat Foods", "Gstin", "29AABCB1234B1Z")], plan.Notes);
        Assert.DoesNotContain(plan.Accounts, a => a.Name is "Investments" or "Sundry Debtors" or "Sundry Creditors");                 // nothing is under them
        Assert.Equal(("G2", "1100"), (plan.Accounts.Single(a => a.Name == "Current Assets").Code, plan.Accounts.Single(a => a.Name == "Current Assets").ParentCode));
        Assert.Equal(("G4", "Bank"), (plan.Accounts.Single(a => a.Name == "HDFC Bank").ParentCode, plan.Accounts.Single(a => a.Name == "HDFC Bank").Subtype.ToString()));
        Assert.All(plan.Accounts, a => Assert.True(!a.ParentCode.StartsWith('G') || plan.Accounts.FindIndex(p => p.Code == a.ParentCode) < plan.Accounts.IndexOf(a), a.Name));
        Assert.Equal([("I32", "KG", false, 5m), ("I33", "NOS", true, 0m)], plan.Items.Select(i => (i.Code, i.Unit, i.IsService, i.GstRate)));
        Assert.Equal("tally_backup.unknown", Assert.Throws<BusinessRuleException>(() => new TallyImportPlan(TallyBackupReader.Read(With(s =>
        {
            s.Masters.Add(new(50, 2, "A primary group of one's own"));
            s.Masters.Add(new(51, 3, "Ledger in it", 50));
        })))).Code);
    }
}
