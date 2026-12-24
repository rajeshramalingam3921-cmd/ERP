using System.Globalization;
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

public record ImportRowError(int RowNumber, string Code, [property: ServerText] string Message);
public record BulkImportResult(string Entity, bool DryRun, int TotalRows, int ValidRows, int ImportedCount, int SkippedDuplicates, IReadOnlyList<ImportRowError> Errors);

/// <summary>
/// Tally/Excel CSV bulk master importer for Items, Customers, Suppliers and Accounts.
/// Supports dry-run preview and atomic commit, delegating every row through the existing domain services so all
/// GSTIN/PAN/duplicate/account checks and audit entries apply identically.
/// </summary>
public class BulkImportService(
    RajexDbContext db,
    ItemService items,
    CustomerService customers,
    SupplierService suppliers,
    MasterDataService masters,
    AuditWriter audit)
{
    public static readonly IReadOnlyDictionary<string, string> Templates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["items"] = "code,name,type,unit_code,hsn_code,gst_rate,sales_rate,purchase_rate,category_code,reorder_level,reorder_quantity\nITEM-001,Steel Bolt M8,Stock,NOS,73181500,18,15.00,10.00,,50,200\n",
        ["customers"] = "code,name,legal_name,gstin,pan,state_code,payment_terms_days,credit_limit,email,phone,billing_address\nCUST-001,Acme Traders,Acme Traders Pvt Ltd,,,27,30,100000,accounts@acme.example,9876543210,Mumbai\n",
        ["suppliers"] = "code,name,legal_name,gstin,pan,state_code,payment_terms_days,email,phone,address\nSUP-001,Bharat Steels,Bharat Steels LLP,,,29,30,sales@bharat.example,9876500001,Bengaluru\n",
        ["accounts"] = "code,name,type,parent_code,is_group,description\n5810,Packaging Expenses,Expense,5000,false,Corrugated boxes and tapes\n",
    };

    public async Task<BulkImportResult> ImportAsync(Actor actor, string entity, string csvContent, bool dryRun, bool skipExisting = true, CancellationToken ct = default)
    {
        var key = (entity ?? "").Trim().ToLowerInvariant();
        if (!Templates.ContainsKey(key))
            throw new BusinessRuleException("import.entity", "Supported import entities: items, customers, suppliers, accounts.");

        // Check permission up front.
        switch (key)
        {
            case "items": actor.Require(Permissions.ItemsManage); break;
            case "customers": actor.Require(Permissions.CustomersManage); break;
            case "suppliers": actor.Require(Permissions.SuppliersManage); break;
            case "accounts": actor.Require(Permissions.AccountsManage); break;
        }

        var rows = ParseCsv(csvContent);
        if (rows.Count < 2) throw new BusinessRuleException("import.empty", "CSV must contain a header row and at least one data row.");
        if (rows.Count > 2001) throw new BusinessRuleException("import.limit", "At most 2,000 rows may be imported per file.");

        var headers = rows[0].Select(h => h.Trim().ToLowerInvariant()).ToArray();
        int Col(string name) => Array.IndexOf(headers, name);
        string Cell(string[] r, string name) { var i = Col(name); return i >= 0 && i < r.Length ? r[i].Trim() : ""; }

        var errors = new List<ImportRowError>();
        var imported = 0;
        var skipped = 0;

        // Always run inside a transaction; roll back on dryRun or when any error occurs during commit.
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        var unitMap = key == "items"
            ? await db.Units.AsNoTracking().Where(u => u.CompanyId == actor.CompanyId && u.IsActive).ToDictionaryAsync(u => u.Code.ToUpperInvariant(), u => u.Id, ct)
            : [];
        var catMap = key == "items"
            ? await db.ItemCategories.AsNoTracking().Where(c => c.CompanyId == actor.CompanyId && c.IsActive).ToDictionaryAsync(c => c.Code.ToUpperInvariant(), c => c.Id, ct)
            : [];
        var acctMap = key == "accounts"
            ? await db.Accounts.AsNoTracking().Where(a => a.CompanyId == actor.CompanyId).ToDictionaryAsync(a => a.Code.ToUpperInvariant(), a => a.Id, ct)
            : [];
        var existingCodes = key switch
        {
            "items" => (await db.Items.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase),
            "customers" => (await db.Customers.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase),
            "suppliers" => (await db.Suppliers.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase),
            _ => (await db.Accounts.AsNoTracking().Where(x => x.CompanyId == actor.CompanyId).Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase),
        };

        var totalData = 0;
        for (var idx = 1; idx < rows.Count; idx++)
        {
            var r = rows[idx];
            if (r.All(string.IsNullOrWhiteSpace)) continue;
            totalData++;
            var rowNo = idx + 1;
            var code = Cell(r, "code");
            if (string.IsNullOrWhiteSpace(code)) { errors.Add(new(rowNo, "", "Code is required.")); continue; }
            if (existingCodes.Contains(code))
            {
                if (skipExisting) { skipped++; continue; }
                errors.Add(new(rowNo, code, $"Code '{code}' already exists.")); continue;
            }

            try
            {
                switch (key)
                {
                    case "items":
                    {
                        var name = Cell(r, "name");
                        if (string.IsNullOrWhiteSpace(name)) throw new BusinessRuleException("import.name", "Name is required.");
                        var typeText = Cell(r, "type");
                        var type = string.Equals(typeText, "Service", StringComparison.OrdinalIgnoreCase) ? ItemType.Service : ItemType.Stock;
                        var unitCode = Cell(r, "unit_code").ToUpperInvariant();
                        if (!unitMap.TryGetValue(string.IsNullOrWhiteSpace(unitCode) ? "NOS" : unitCode, out var unitId))
                            throw new BusinessRuleException("import.unit", $"Unit '{unitCode}' not found.");
                        Guid? catId = null;
                        var catCode = Cell(r, "category_code").ToUpperInvariant();
                        if (!string.IsNullOrWhiteSpace(catCode))
                        {
                            if (!catMap.TryGetValue(catCode, out var cid)) throw new BusinessRuleException("import.category", $"Category '{catCode}' not found.");
                            catId = cid;
                        }
                        var gst = Dec(Cell(r, "gst_rate"), 0m);
                        var salesRate = OptDec(Cell(r, "sales_rate"));
                        var purchRate = OptDec(Cell(r, "purchase_rate"));
                        var reorderLvl = Dec(Cell(r, "reorder_level"), 0m);
                        var reorderQty = Dec(Cell(r, "reorder_quantity"), 0m);
                        await items.SaveAsync(actor, null, new ItemInput(code, null, name, null, catId, unitId, type,
                            Opt(Cell(r, "hsn_code")), gst, salesRate, purchRate, false, false, reorderLvl, reorderQty,
                            null, null, null, null), ct);
                        break;
                    }
                    case "customers":
                    {
                        var name = Cell(r, "name");
                        if (string.IsNullOrWhiteSpace(name)) throw new BusinessRuleException("import.name", "Name is required.");
                        var terms = Int(Cell(r, "payment_terms_days"), 30);
                        await customers.SaveAsync(actor, null, new CustomerInput(code, name, Opt(Cell(r, "legal_name")),
                            Opt(Cell(r, "gstin")), Opt(Cell(r, "pan")), Opt(Cell(r, "state_code")),
                            Opt(Cell(r, "billing_address")), Opt(Cell(r, "shipping_address")),
                            Opt(Cell(r, "email")), Opt(Cell(r, "phone")), terms, OptDec(Cell(r, "credit_limit"))), ct);
                        break;
                    }
                    case "suppliers":
                    {
                        var name = Cell(r, "name");
                        if (string.IsNullOrWhiteSpace(name)) throw new BusinessRuleException("import.name", "Name is required.");
                        var terms = Int(Cell(r, "payment_terms_days"), 30);
                        await suppliers.SaveAsync(actor, null, new SupplierInput(code, name, Opt(Cell(r, "legal_name")),
                            Opt(Cell(r, "gstin")), Opt(Cell(r, "pan")), Opt(Cell(r, "state_code")),
                            Opt(Cell(r, "address")), Opt(Cell(r, "email")), Opt(Cell(r, "phone")), terms), ct);
                        break;
                    }
                    case "accounts":
                    {
                        var name = Cell(r, "name");
                        if (string.IsNullOrWhiteSpace(name)) throw new BusinessRuleException("import.name", "Name is required.");
                        if (!Enum.TryParse<AccountType>(Cell(r, "type"), true, out var accType))
                            throw new BusinessRuleException("import.type", "Type must be Asset, Liability, Equity, Income, or Expense.");
                        Guid? parentId = null;
                        var pCode = Cell(r, "parent_code").ToUpperInvariant();
                        if (!string.IsNullOrWhiteSpace(pCode))
                        {
                            if (!acctMap.TryGetValue(pCode, out var pid)) throw new BusinessRuleException("import.parent", $"Parent account '{pCode}' not found.");
                            parentId = pid;
                        }
                        var isGroup = bool.TryParse(Cell(r, "is_group"), out var g) && g;
                        var saved = await masters.SaveAccountAsync(actor, null, new AccountInput(code, name, accType, AccountSubtype.None,
                            parentId, isGroup, Opt(Cell(r, "description"))), ct);
                        acctMap[code.ToUpperInvariant()] = saved.Id;
                        break;
                    }
                }
                existingCodes.Add(code);
                imported++;
            }
            catch (Exception ex) when (ex is BusinessRuleException or ConflictException or NotFoundException or ForbiddenException)
            {
                errors.Add(new(rowNo, code, ex.Message));
            }
        }

        if (dryRun || errors.Count > 0)
        {
            await tx.RollbackAsync(ct);
            return new(key, dryRun, totalData, imported, 0, skipped, errors);
        }

        audit.Add(actor.CompanyId, "bulk_import.completed", "Company", actor.CompanyId, new { entity = key, imported, skipped });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return new(key, false, totalData, imported, imported, skipped, errors);
    }

    private static string? Opt(string s) => string.IsNullOrWhiteSpace(s) ? null : s;
    private static decimal Dec(string s, decimal fallback) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : fallback;
    private static decimal? OptDec(string s) => string.IsNullOrWhiteSpace(s) ? null : (decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : throw new BusinessRuleException("import.number", $"Invalid number '{s}'."));
    private static int Int(string s, int fallback) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? i : fallback;

    public static List<string[]> ParseCsv(string content)
    {
        var rows = new List<string[]>();
        var current = new List<string>();
        var field = new System.Text.StringBuilder();
        var inQuotes = false;
        var text = (content ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(ch);
            }
            else
            {
                if (ch == '"') inQuotes = true;
                else if (ch == ',') { current.Add(field.ToString()); field.Clear(); }
                else if (ch == '\n') { current.Add(field.ToString()); field.Clear(); rows.Add(current.ToArray()); current.Clear(); }
                else field.Append(ch);
            }
        }
        if (field.Length > 0 || current.Count > 0) { current.Add(field.ToString()); rows.Add(current.ToArray()); }
        return rows;
    }
}
