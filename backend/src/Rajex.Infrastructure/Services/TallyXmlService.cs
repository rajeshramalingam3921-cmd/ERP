using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Identity;
using Rajex.Domain.Inventory;
using Rajex.Infrastructure.Persistence;
using Rajex.Infrastructure.Services.Inventory;
using Rajex.Infrastructure.Services.Purchasing;
using Rajex.Infrastructure.Services.Sales;

namespace Rajex.Infrastructure.Services;

public record TallyXmlImportError(int Index, string Kind, string Name, [property: ServerText] string Message);
public record TallyXmlImportResult(bool DryRun, int AccountsImported, int CustomersImported, int SuppliersImported,
    int ItemsImported, int SkippedDuplicates, IReadOnlyList<TallyXmlImportError> Errors);

/// <summary>
/// TallyPrime / Tally.ERP 9 XML Import &amp; Export service.
/// Generates genuine Tally Import Envelope XML for Masters (Ledgers, Sundry Debtors/Creditors, Stock Items)
/// and Vouchers (Sales, Purchase, Receipt, Payment, Contra, Journal), and imports Tally XML masters
/// through the existing domain services with dry-run preview and atomic commit.
/// </summary>
public class TallyXmlService(
    RajexDbContext db,
    ItemService items,
    CustomerService customers,
    SupplierService suppliers,
    MasterDataService masters,
    AuditWriter audit)
{
    public async Task<(byte[] Bytes, string FileName)> ExportMastersXmlAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var accounts = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId && a.IsActive).OrderBy(a => a.Code).ToListAsync(ct);
        var acctById = accounts.ToDictionary(a => a.Id);
        var custs = await db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.IsActive).OrderBy(c => c.Code).ToListAsync(ct);
        var sups = await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId && s.IsActive).OrderBy(s => s.Code).ToListAsync(ct);
        var units = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId && u.IsActive).OrderBy(u => u.Code).ToListAsync(ct);
        var unitMap = units.ToDictionary(u => u.Id, u => u.Code);
        var itemList = await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId && i.IsActive).OrderBy(i => i.Code).ToListAsync(ct);

        var requestData = new XElement("REQUESTDATA");

        foreach (var u in units)
        {
            requestData.Add(new XElement("TALLYMESSAGE",
                new XElement("UNIT", new XAttribute("NAME", u.Code), new XAttribute("ACTION", "Create"),
                    new XElement("NAME", u.Code),
                    new XElement("ISSIMPLEUNIT", "Yes"),
                    new XElement("DECIMALPLACES", 2))));
        }

        foreach (var a in accounts.Where(x => !x.IsGroup))
        {
            var parentName = a.ParentId is { } pid && acctById.TryGetValue(pid, out var p) ? p.Name : TallyGroupOf(a.Type);
            requestData.Add(new XElement("TALLYMESSAGE",
                new XElement("LEDGER", new XAttribute("NAME", a.Name), new XAttribute("ACTION", "Create"),
                    new XElement("NAME", a.Name),
                    new XElement("PARENT", parentName),
                    new XElement("LANGUAGENAME.LIST", new XElement("NAME.LIST", new XElement("NAME", a.Name), new XElement("NAME", a.Code))))));
        }

        foreach (var c in custs)
        {
            var el = new XElement("LEDGER", new XAttribute("NAME", c.Name), new XAttribute("ACTION", "Create"),
                new XElement("NAME", c.Name),
                new XElement("PARENT", "Sundry Debtors"),
                new XElement("MAILINGNAME", c.LegalName ?? c.Name),
                new XElement("ISBILLWISEON", "Yes"));
            if (!string.IsNullOrWhiteSpace(c.Gstin)) el.Add(new XElement("PARTYGSTIN", c.Gstin));
            if (!string.IsNullOrWhiteSpace(c.StateCode)) el.Add(new XElement("LEDSTATENAME", c.StateCode));
            if (!string.IsNullOrWhiteSpace(c.Email)) el.Add(new XElement("EMAIL", c.Email));
            if (!string.IsNullOrWhiteSpace(c.Phone)) el.Add(new XElement("LEDGERPHONE", c.Phone));
            el.Add(new XElement("LANGUAGENAME.LIST", new XElement("NAME.LIST", new XElement("NAME", c.Name), new XElement("NAME", c.Code))));
            requestData.Add(new XElement("TALLYMESSAGE", el));
        }

        foreach (var s in sups)
        {
            var el = new XElement("LEDGER", new XAttribute("NAME", s.Name), new XAttribute("ACTION", "Create"),
                new XElement("NAME", s.Name),
                new XElement("PARENT", "Sundry Creditors"),
                new XElement("MAILINGNAME", s.LegalName ?? s.Name),
                new XElement("ISBILLWISEON", "Yes"));
            if (!string.IsNullOrWhiteSpace(s.Gstin)) el.Add(new XElement("PARTYGSTIN", s.Gstin));
            if (!string.IsNullOrWhiteSpace(s.StateCode)) el.Add(new XElement("LEDSTATENAME", s.StateCode));
            if (!string.IsNullOrWhiteSpace(s.Email)) el.Add(new XElement("EMAIL", s.Email));
            if (!string.IsNullOrWhiteSpace(s.Phone)) el.Add(new XElement("LEDGERPHONE", s.Phone));
            el.Add(new XElement("LANGUAGENAME.LIST", new XElement("NAME.LIST", new XElement("NAME", s.Name), new XElement("NAME", s.Code))));
            requestData.Add(new XElement("TALLYMESSAGE", el));
        }

        foreach (var i in itemList)
        {
            var el = new XElement("STOCKITEM", new XAttribute("NAME", i.Name), new XAttribute("ACTION", "Create"),
                new XElement("NAME", i.Name),
                new XElement("BASEUNITS", unitMap.GetValueOrDefault(i.UnitId, "NOS")),
                new XElement("GSTAPPLICABLE", "Applicable"),
                new XElement("GSTTYPEOFSUPPLY", i.Type == ItemType.Service ? "Services" : "Goods"));
            if (!string.IsNullOrWhiteSpace(i.HsnCode)) el.Add(new XElement("HSNCODE", i.HsnCode));
            if (i.GstRate > 0) el.Add(new XElement("GSTRATE", i.GstRate.ToString("0.##", CultureInfo.InvariantCulture)));
            if (i.SalesRate is { } sr) el.Add(new XElement("STANDARDPRICE", sr.ToString("0.00", CultureInfo.InvariantCulture)));
            if (i.PurchaseRate is { } pr) el.Add(new XElement("STANDARDCOST", pr.ToString("0.00", CultureInfo.InvariantCulture)));
            el.Add(new XElement("LANGUAGENAME.LIST", new XElement("NAME.LIST", new XElement("NAME", i.Name), new XElement("NAME", i.Code))));
            requestData.Add(new XElement("TALLYMESSAGE", el));
        }

        var doc = WrapEnvelope(company.Name, "All Masters", requestData);
        var xml = doc.Declaration + Environment.NewLine + doc;
        return (Encoding.UTF8.GetBytes(xml), $"tally-masters_{company.Code}.xml");
    }

    public async Task<(byte[] Bytes, string FileName)> ExportVouchersXmlAsync(Actor actor, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        if (to < from) throw new BusinessRuleException("tally.dates", "'To' date must be on or after 'from' date.");
        var company = await db.Companies.AsNoTracking().FirstAsync(c => c.Id == actor.CompanyId, ct);
        var acctMap = await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToDictionaryAsync(a => a.Id, a => a.Name, ct);

        var q = db.Journals.AsNoTracking().Include(j => j.Lines)
            .Where(j => j.CompanyId == actor.CompanyId && j.Status == JournalStatus.Posted && j.JournalDate >= from && j.JournalDate <= to);
        if (actor.BranchScope is { } scope) q = q.Where(j => scope.Contains(j.BranchId));
        var list = await q.OrderBy(j => j.JournalDate).ThenBy(j => j.Number).Take(5000).ToListAsync(ct);

        var requestData = new XElement("REQUESTDATA");
        foreach (var j in list)
        {
            var vchType = MapVoucherType(j.SourceType);
            var vch = new XElement("VOUCHER",
                new XAttribute("VCHTYPE", vchType),
                new XAttribute("ACTION", "Create"),
                new XElement("DATE", j.JournalDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)),
                new XElement("VOUCHERTYPENAME", vchType),
                new XElement("VOUCHERNUMBER", j.Number ?? j.Id.ToString("N")[..8]),
                new XElement("NARRATION", j.Narration ?? ""));
            if (!string.IsNullOrWhiteSpace(j.Reference)) vch.Add(new XElement("REFERENCE", j.Reference));

            foreach (var l in j.Lines.OrderBy(x => x.LineNo))
            {
                // Tally XML convention: Debit is negative with ISDEEMEDPOSITIVE=Yes; Credit is positive with ISDEEMEDPOSITIVE=No.
                var isDr = l.Debit > 0;
                var amt = isDr ? -l.Debit : l.Credit;
                vch.Add(new XElement("ALLLEDGERENTRIES.LIST",
                    new XElement("LEDGERNAME", acctMap.GetValueOrDefault(l.AccountId, l.AccountId.ToString())),
                    new XElement("ISDEEMEDPOSITIVE", isDr ? "Yes" : "No"),
                    new XElement("AMOUNT", amt.ToString("0.00", CultureInfo.InvariantCulture))));
            }
            requestData.Add(new XElement("TALLYMESSAGE", vch));
        }

        var doc = WrapEnvelope(company.Name, "Vouchers", requestData);
        var xml = doc.Declaration + Environment.NewLine + doc;
        return (Encoding.UTF8.GetBytes(xml), $"tally-vouchers_{company.Code}_{from:yyyyMMdd}_{to:yyyyMMdd}.xml");
    }

    public async Task<TallyXmlImportResult> ImportMastersXmlAsync(Actor actor, string xmlContent, bool dryRun, bool skipExisting = true, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(xmlContent)) throw new BusinessRuleException("tally.empty", "Paste or upload a Tally XML file.");
        if (xmlContent.Length > 5_000_000) throw new BusinessRuleException("tally.size", "Tally XML exceeds the 5 MB limit.");

        XDocument xdoc;
        try { xdoc = XDocument.Parse(xmlContent); }
        catch (Exception ex) { throw new BusinessRuleException("tally.parse", $"Invalid XML: {ex.Message}"); }

        var ledgers = xdoc.Descendants().Where(e => e.Name.LocalName.Equals("LEDGER", StringComparison.OrdinalIgnoreCase)).ToList();
        var stockItems = xdoc.Descendants().Where(e => e.Name.LocalName.Equals("STOCKITEM", StringComparison.OrdinalIgnoreCase)).ToList();
        if (ledgers.Count == 0 && stockItems.Count == 0)
            throw new BusinessRuleException("tally.no_masters", "No <LEDGER> or <STOCKITEM> elements found in the Tally XML.");

        // Enforce permissions for whatever master kinds are present.
        if (ledgers.Any(l => IsDebtorParent(El(l, "PARENT")))) actor.Require(Permissions.CustomersManage);
        if (ledgers.Any(l => IsCreditorParent(El(l, "PARENT")))) actor.Require(Permissions.SuppliersManage);
        if (ledgers.Any(l => !IsDebtorParent(El(l, "PARENT")) && !IsCreditorParent(El(l, "PARENT")))) actor.Require(Permissions.AccountsManage);
        if (stockItems.Count > 0) actor.Require(Permissions.ItemsManage);

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var existingAccts = (await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToListAsync(ct));
        var acctCodes = existingAccts.Select(a => a.Code).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var acctNames = existingAccts.Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var custCodes = (await db.Customers.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId).Select(c => c.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var supCodes = (await db.Suppliers.AsNoTracking().Where(s => s.CompanyId == actor.CompanyId).Select(s => s.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var itemCodes = (await db.Items.AsNoTracking().Where(i => i.CompanyId == actor.CompanyId).Select(i => i.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var unitMap = await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId && u.IsActive).ToDictionaryAsync(u => u.Code.ToUpperInvariant(), u => u.Id, ct);
        var parentByType = existingAccts.Where(a => a.IsGroup && a.ParentId is null).GroupBy(a => a.Type).ToDictionary(g => g.Key, g => g.First().Id);

        int accCount = 0, custCount = 0, supCount = 0, itemCount = 0, skipped = 0, idx = 0;
        var errors = new List<TallyXmlImportError>();

        foreach (var l in ledgers)
        {
            idx++;
            var name = (l.Attribute("NAME")?.Value ?? El(l, "NAME") ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name)) { errors.Add(new(idx, "LEDGER", "", "Ledger NAME is missing.")); continue; }
            var parent = (El(l, "PARENT") ?? "").Trim();
            var aliasCode = AliasCode(l) ?? MakeCode(name, IsDebtorParent(parent) ? "C" : IsCreditorParent(parent) ? "S" : "L", idx);
            var gstin = Opt(El(l, "PARTYGSTIN"));
            var state = NormalizeState(El(l, "LEDSTATENAME"), gstin);
            var email = Opt(El(l, "EMAIL"));
            var phone = Opt(El(l, "LEDGERPHONE"));

            try
            {
                if (IsDebtorParent(parent))
                {
                    if (custCodes.Contains(aliasCode)) { if (skipExisting) { skipped++; continue; } throw new BusinessRuleException("dup", $"Customer code '{aliasCode}' exists."); }
                    await customers.SaveAsync(actor, null, new CustomerInput(aliasCode, name, Opt(El(l, "MAILINGNAME")),
                        gstin, null, state, null, null, email, phone, 30, null), ct);
                    custCodes.Add(aliasCode); custCount++;
                }
                else if (IsCreditorParent(parent))
                {
                    if (supCodes.Contains(aliasCode)) { if (skipExisting) { skipped++; continue; } throw new BusinessRuleException("dup", $"Supplier code '{aliasCode}' exists."); }
                    await suppliers.SaveAsync(actor, null, new SupplierInput(aliasCode, name, Opt(El(l, "MAILINGNAME")),
                        gstin, null, state, null, email, phone, 30), ct);
                    supCodes.Add(aliasCode); supCount++;
                }
                else
                {
                    if (acctCodes.Contains(aliasCode) || acctNames.Contains(name))
                    {
                        if (skipExisting) { skipped++; continue; }
                        throw new BusinessRuleException("dup", $"Account '{aliasCode}' / '{name}' exists.");
                    }
                    var type = InferAccountType(parent);
                    var parentId = parentByType.GetValueOrDefault(type);
                    await masters.SaveAccountAsync(actor, null, new AccountInput(aliasCode, name, type, AccountSubtype.None,
                        parentId == Guid.Empty ? null : parentId, false, $"Imported from Tally ({parent})"), ct);
                    acctCodes.Add(aliasCode); acctNames.Add(name); accCount++;
                }
            }
            catch (Exception ex) when (ex is BusinessRuleException or ConflictException or NotFoundException or ForbiddenException)
            {
                errors.Add(new(idx, "LEDGER", name, ex.Message));
            }
        }

        foreach (var s in stockItems)
        {
            idx++;
            var name = (s.Attribute("NAME")?.Value ?? El(s, "NAME") ?? "").Trim();
            if (string.IsNullOrWhiteSpace(name)) { errors.Add(new(idx, "STOCKITEM", "", "Stock item NAME is missing.")); continue; }
            var code = AliasCode(s) ?? MakeCode(name, "IT", idx);
            if (itemCodes.Contains(code))
            {
                if (skipExisting) { skipped++; continue; }
                errors.Add(new(idx, "STOCKITEM", name, $"Item code '{code}' already exists.")); continue;
            }
            try
            {
                var uom = (El(s, "BASEUNITS") ?? "NOS").Trim().ToUpperInvariant();
                if (!unitMap.TryGetValue(uom, out var unitId) && !unitMap.TryGetValue("NOS", out unitId))
                    unitId = unitMap.Values.First();
                var isSvc = string.Equals(El(s, "GSTTYPEOFSUPPLY"), "Services", StringComparison.OrdinalIgnoreCase);
                var hsn = Opt(El(s, "HSNCODE"));
                var gst = Dec(El(s, "GSTRATE"), 0m);
                var salesRate = OptDec(El(s, "STANDARDPRICE"));
                var purchRate = OptDec(El(s, "STANDARDCOST"));
                await items.SaveAsync(actor, null, new ItemInput(code, null, name, null, null, unitId,
                    isSvc ? ItemType.Service : ItemType.Stock, hsn, gst, salesRate, purchRate, false, false, 0m, 0m,
                    null, null, null, null), ct);
                itemCodes.Add(code); itemCount++;
            }
            catch (Exception ex) when (ex is BusinessRuleException or ConflictException or NotFoundException or ForbiddenException)
            {
                errors.Add(new(idx, "STOCKITEM", name, ex.Message));
            }
        }

        if (dryRun || errors.Count > 0)
        {
            await tx.RollbackAsync(ct);
            return new(dryRun, accCount, custCount, supCount, itemCount, skipped, errors);
        }

        audit.Add(actor.CompanyId, "tally_xml.imported", "Company", actor.CompanyId,
            new { accCount, custCount, supCount, itemCount, skipped });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(false, accCount, custCount, supCount, itemCount, skipped, errors);
    }

    private static XDocument WrapEnvelope(string companyName, string reportName, XElement requestData) =>
        new(new XDeclaration("1.0", "utf-8", null),
            new XElement("ENVELOPE",
                new XElement("HEADER", new XElement("TALLYREQUEST", "Import Data")),
                new XElement("BODY",
                    new XElement("IMPORTDATA",
                        new XElement("REQUESTDESC",
                            new XElement("REPORTNAME", reportName),
                            new XElement("STATICVARIABLES", new XElement("SVCURRENTCOMPANY", companyName))),
                        requestData))));

    private static string TallyGroupOf(AccountType t) => t switch
    {
        AccountType.Asset => "Current Assets",
        AccountType.Liability => "Current Liabilities",
        AccountType.Equity => "Capital Account",
        AccountType.Income => "Sales Accounts",
        _ => "Indirect Expenses",
    };

    private static string MapVoucherType(string? src) => (src ?? "").ToLowerInvariant() switch
    {
        "salesinvoice" => "Sales",
        "supplierinvoice" => "Purchase",
        "customerreceipt" => "Receipt",
        "supplierpayment" => "Payment",
        "contravoucher" => "Contra",
        "customernote" => "Credit Note",
        "supplierdebitnote" => "Debit Note",
        _ => "Journal",
    };

    private static string? El(XElement parent, string name) =>
        parent.Elements().FirstOrDefault(e => e.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value;

    private static string? AliasCode(XElement el)
    {
        var names = el.Descendants().Where(e => e.Name.LocalName.Equals("NAME", StringComparison.OrdinalIgnoreCase))
            .Select(e => e.Value.Trim()).Where(v => !string.IsNullOrEmpty(v)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (names.Count >= 2 && names[1].Length <= 30 && names[1].All(ch => char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.'))
            return names[1].ToUpperInvariant();
        return null;
    }

    private static string MakeCode(string name, string prefix, int idx)
    {
        var clean = new string(name.Where(char.IsLetterOrDigit).Take(8).ToArray()).ToUpperInvariant();
        return $"{prefix}-{clean}-{idx}";
    }

    private static bool IsDebtorParent(string? p) => p is not null && p.Contains("Debtor", StringComparison.OrdinalIgnoreCase);
    private static bool IsCreditorParent(string? p) => p is not null && p.Contains("Creditor", StringComparison.OrdinalIgnoreCase);

    private static AccountType InferAccountType(string? parent)
    {
        var p = (parent ?? "").ToLowerInvariant();
        if (p.Contains("asset") || p.Contains("cash") || p.Contains("bank") || p.Contains("deposit") || p.Contains("stock")) return AccountType.Asset;
        if (p.Contains("liab") || p.Contains("loan") || p.Contains("duties") || p.Contains("tax") || p.Contains("payable")) return AccountType.Liability;
        if (p.Contains("capital") || p.Contains("reserve") || p.Contains("equity")) return AccountType.Equity;
        if (p.Contains("income") || p.Contains("sales") || p.Contains("revenue")) return AccountType.Income;
        return AccountType.Expense;
    }

    private static string? NormalizeState(string? raw, string? gstin)
    {
        if (!string.IsNullOrWhiteSpace(raw) && raw.Trim().Length == 2 && raw.Trim().All(char.IsDigit)) return raw.Trim();
        if (!string.IsNullOrWhiteSpace(gstin) && gstin.Length >= 2 && char.IsDigit(gstin[0]) && char.IsDigit(gstin[1])) return gstin[..2];
        return null;
    }

    private static string? Opt(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
    private static decimal Dec(string? s, decimal fallback) => decimal.TryParse(s?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : fallback;
    private static decimal? OptDec(string? s) => string.IsNullOrWhiteSpace(s) ? null : (decimal.TryParse(s.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null);
}
