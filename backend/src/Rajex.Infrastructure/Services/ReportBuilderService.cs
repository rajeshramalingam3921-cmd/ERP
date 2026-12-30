using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Rajex.Domain.Accounting;
using Rajex.Domain.Common;
using Rajex.Domain.Documents;
using Rajex.Domain.Ehs;
using Rajex.Domain.Enterprise;
using Rajex.Domain.Hr;
using Rajex.Domain.Identity;
using Rajex.Domain.Logistics;
using Rajex.Domain.Manufacturing;
using Rajex.Domain.Purchasing;
using Rajex.Domain.Reporting;
using Rajex.Domain.Sales;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

public record ReportColumnDef(string Key, string Label, string Type, bool Aggregatable = false);

public record ReportSourceDef(
    string Key,
    string Label,
    string Module,
    string RequiredPermission,
    IReadOnlyList<ReportColumnDef> Columns);

public record ReportBuilderQuery(
    string DataSource,
    IReadOnlyList<string>? Columns = null,
    DateOnly? From = null,
    DateOnly? To = null,
    string? Status = null,
    string? Search = null,
    string? GroupBy = null,
    string? SortBy = null,
    bool SortDescending = true,
    int Limit = 500);

public record ReportBuilderResult(
    string DataSource,
    string SourceLabel,
    IReadOnlyList<ReportColumnDef> Columns,
    IReadOnlyList<Dictionary<string, object?>> Rows,
    Dictionary<string, decimal> Totals,
    int RowCount,
    bool Truncated,
    string? GroupBy,
    DateTimeOffset GeneratedAtUtc,
    string Currency);

public record SavedReportFilters(
    DateOnly? From = null,
    DateOnly? To = null,
    string? Status = null,
    string? Search = null);

public record SaveReportInput(
    string Name = "",
    string? Description = null,
    string DataSource = "",
    IReadOnlyList<string>? Columns = null,
    SavedReportFilters? Filters = null,
    string? GroupBy = null,
    string? SortBy = null,
    bool SortDescending = true,
    bool IsShared = true);

public record SavedReportDto(
    Guid Id,
    string Name,
    string? Description,
    string DataSource,
    IReadOnlyList<string> Columns,
    SavedReportFilters Filters,
    string? GroupBy,
    string? SortBy,
    bool SortDescending,
    bool IsShared,
    Guid? CreatedBy,
    string? CreatedByName,
    DateTimeOffset CreatedAt,
    DateTimeOffset? UpdatedAt);

/// <summary>
/// Custom Report Builder &amp; Saved Reports (Module 11.9).
/// Queries real PostgreSQL tables strictly scoped to <see cref="Actor.CompanyId"/> and <see cref="Actor.BranchScope"/>,
/// enforcing per-source view permissions and document confidentiality rules.
/// </summary>
public class ReportBuilderService(RajexDbContext db, AuditWriter audit)
{
    public const int MaxRows = 500;
    private const int SqlReadCap = 10_000;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static readonly string[] NameColumns = ["status", "kind", "severity", "employmentType", "category"];
    /// <summary>A cell as a downloaded or mailed report shows it: a date is a date, and a name from the program is told in words, as the page does.</summary>
    public static object? Shown(ReportColumnDef column, object? value) => value switch
    {
        string day when column.Type == "date" && DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) => date,
        string name when NameColumns.Contains(column.Key) => Wording.Words(name),
        _ => value,
    };

    private static readonly string[] SaveWritePermissions =
    [
        Permissions.CompanyManage,
        Permissions.AccountsManage,
        Permissions.JournalCreate,
        Permissions.JournalApprove,
        Permissions.PurchaseCreate,
        Permissions.PurchaseApprove,
        Permissions.SalesCreate,
        Permissions.SalesApprove,
        Permissions.InventoryAdjust,
        Permissions.BudgetManage,
        Permissions.HrManage,
        Permissions.PayrollManage,
        Permissions.QualityManage,
        Permissions.MaintenanceManage,
        Permissions.EhsManage,
        Permissions.DocumentsManage,
    ];

    private static readonly ReportSourceDef[] Sources =
    [
        new("journals", "Journals", "Finance", Permissions.JournalView,
        [
            new("number", "Number", "string"),
            new("entryDate", "Entry date", "date"),
            new("status", "Status", "string"),
            new("narration", "Narration", "string"),
            new("totalDebit", "Total debit", "number", Aggregatable: true),
            new("branchCode", "Branch", "string"),
        ]),
        new("sales-invoices", "Sales invoices", "Sales", Permissions.SalesView,
        [
            new("number", "Number", "string"),
            new("invoiceDate", "Invoice date", "date"),
            new("status", "Status", "string"),
            new("customerName", "Customer", "string"),
            new("subtotal", "Subtotal", "number", Aggregatable: true),
            new("taxAmount", "Tax amount", "number", Aggregatable: true),
            new("total", "Total", "number", Aggregatable: true),
            new("branchCode", "Branch", "string"),
        ]),
        new("supplier-invoices", "Supplier invoices", "Procurement", Permissions.PurchaseView,
        [
            new("number", "Number", "string"),
            new("invoiceDate", "Invoice date", "date"),
            new("status", "Status", "string"),
            new("supplierName", "Supplier", "string"),
            new("subtotal", "Subtotal", "number", Aggregatable: true),
            new("taxAmount", "Tax amount", "number", Aggregatable: true),
            new("total", "Total", "number", Aggregatable: true),
            new("branchCode", "Branch", "string"),
        ]),
        new("purchase-orders", "Purchase orders", "Procurement", Permissions.PurchaseView,
        [
            new("number", "Number", "string"),
            new("orderDate", "Order date", "date"),
            new("status", "Status", "string"),
            new("supplierName", "Supplier", "string"),
            new("total", "Total", "number", Aggregatable: true),
            new("branchCode", "Branch", "string"),
        ]),
        new("sales-orders", "Sales orders", "Sales", Permissions.SalesView,
        [
            new("number", "Number", "string"),
            new("orderDate", "Order date", "date"),
            new("status", "Status", "string"),
            new("customerName", "Customer", "string"),
            new("total", "Total", "number", Aggregatable: true),
            new("branchCode", "Branch", "string"),
        ]),
        new("production-orders", "Production orders", "Manufacturing", Permissions.InventoryView,
        [
            new("number", "Number", "string"),
            new("plannedStart", "Planned start", "date"),
            new("status", "Status", "string"),
            new("itemCode", "Item code", "string"),
            new("plannedQty", "Planned qty", "number", Aggregatable: true),
            new("completedQty", "Completed qty", "number", Aggregatable: true),
            new("scrapQty", "Scrap qty", "number", Aggregatable: true),
        ]),
        new("employees", "Employees", "HR", Permissions.HrView,
        [
            new("code", "Code", "string"),
            new("name", "Name", "string"),
            new("employmentType", "Employment type", "string"),
            new("status", "Status", "string"),
            new("dateOfJoining", "Date of joining", "date"),
            new("departmentName", "Department", "string"),
        ]),
        new("shipments", "Shipments", "Logistics", Permissions.SalesView,
        [
            new("number", "Number", "string"),
            new("plannedDate", "Planned date", "date"),
            new("status", "Status", "string"),
            new("carrierName", "Carrier", "string"),
            new("vehicleNumber", "Vehicle number", "string"),
            new("freightAmount", "Freight amount", "number", Aggregatable: true),
        ]),
        new("projects", "Projects", "Projects", Permissions.ReportsView,
        [
            new("code", "Code", "string"),
            new("name", "Name", "string"),
            new("status", "Status", "string"),
            new("startDate", "Start date", "date"),
            new("targetEndDate", "Target end date", "date"),
            new("budgetAmount", "Budget amount", "number", Aggregatable: true),
        ]),
        new("ehs-incidents", "EHS incidents", "EHS", Permissions.EhsView,
        [
            new("number", "Number", "string"),
            new("kind", "Kind", "string"),
            new("occurredAt", "Occurred at", "date"),
            new("location", "Location", "string"),
            new("severity", "Severity", "string"),
            new("status", "Status", "string"),
            new("injuryReported", "Injury reported", "string"),
        ]),
        new("documents", "Controlled documents", "Documents", Permissions.DocumentsView,
        [
            new("docNumber", "Doc number", "string"),
            new("title", "Title", "string"),
            new("category", "Category", "string"),
            new("status", "Status", "string"),
            new("currentVersionNo", "Version", "number", Aggregatable: false),
            new("expiryDate", "Expiry date", "date"),
        ]),
    ];

    private static readonly Dictionary<string, ReportSourceDef> SourceMap =
        Sources.ToDictionary(s => s.Key, StringComparer.OrdinalIgnoreCase);

    /// <summary>Returns only data sources the caller has permission to query.</summary>
    public IReadOnlyList<ReportSourceDef> GetSources(Actor actor)
    {
        actor.Require(Permissions.CompanyView);
        return Sources.Where(s => actor.Has(s.RequiredPermission)).ToList();
    }

    /// <summary>Runs a live, parameterized query over an authorized data source with optional filtering, grouping and sorting.</summary>
    public async Task<ReportBuilderResult> RunAsync(Actor actor, ReportBuilderQuery query, CancellationToken ct = default)
    {
        actor.Require(Permissions.CompanyView);
        var sourceKey = query.DataSource?.Trim() ?? "";
        if (!SourceMap.TryGetValue(sourceKey, out var source))
            throw new BusinessRuleException("report.invalid_source", $"Unknown data source '{sourceKey}'.");

        actor.Require(source.RequiredPermission);

        if (query.From.HasValue && query.To.HasValue && query.From.Value > query.To.Value)
            throw new BusinessRuleException("report.invalid_dates", "From date cannot be after To date.");

        var selectedColumns = ResolveColumns(source, query.Columns);

        ReportColumnDef? groupCol = null;
        if (!string.IsNullOrWhiteSpace(query.GroupBy))
        {
            var gKey = query.GroupBy.Trim();
            groupCol = source.Columns.FirstOrDefault(c => c.Key.Equals(gKey, StringComparison.OrdinalIgnoreCase))
                ?? throw new BusinessRuleException("report.invalid_group_by", $"Column '{gKey}' is not valid for grouping on '{source.Key}'.");
        }

        var rawRows = await FetchRowsAsync(actor, source.Key, query.From, query.To, query.Status?.Trim(), ct);

        // Case-insensitive search across all string/date cells of the row.
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim();
            rawRows = rawRows.Where(row => row.Values.Any(v => v is not null && FormatSearchText(v).Contains(term, StringComparison.OrdinalIgnoreCase))).ToList();
        }

        IReadOnlyList<ReportColumnDef> outputColumns;
        List<Dictionary<string, object?>> workingRows;

        if (groupCol is not null)
        {
            var aggCols = selectedColumns.Where(c => c.Aggregatable).ToList();
            if (aggCols.Count == 0)
                aggCols = source.Columns.Where(c => c.Aggregatable).ToList();

            var countCol = new ReportColumnDef("count", "Count", "number", Aggregatable: true);
            outputColumns = new[] { groupCol, countCol }.Concat(aggCols).ToList();

            workingRows = rawRows
                .GroupBy(r => GroupKeyOf(r, groupCol.Key), StringComparer.OrdinalIgnoreCase)
                .Select(g =>
                {
                    var dict = new Dictionary<string, object?>
                    {
                        [groupCol.Key] = g.Key,
                        ["count"] = g.Count(),
                    };
                    foreach (var col in aggCols)
                    {
                        dict[col.Key] = Math.Round(g.Sum(row => ToDecimal(row.GetValueOrDefault(col.Key))), 2, MidpointRounding.AwayFromZero);
                    }
                    return dict;
                })
                .ToList();
        }
        else
        {
            outputColumns = selectedColumns;
            workingRows = rawRows.Select(r =>
            {
                var projected = new Dictionary<string, object?>(outputColumns.Count);
                foreach (var col in outputColumns)
                    projected[col.Key] = r.GetValueOrDefault(col.Key);
                return projected;
            }).ToList();
        }

        // Sorting
        var sortCol = ResolveSortColumn(outputColumns, query.SortBy, groupCol is not null);
        workingRows = SortRows(workingRows, sortCol, query.SortDescending);

        var limit = Math.Clamp(query.Limit <= 0 ? MaxRows : query.Limit, 1, MaxRows);
        var truncated = workingRows.Count > limit;
        var finalRows = truncated ? workingRows.Take(limit).ToList() : workingRows;

        // Totals across returned rows for every aggregatable column in the result.
        var totals = new Dictionary<string, decimal>();
        foreach (var col in outputColumns.Where(c => c.Aggregatable))
        {
            var sum = finalRows.Sum(r => ToDecimal(r.GetValueOrDefault(col.Key)));
            totals[col.Key] = Math.Round(sum, 2, MidpointRounding.AwayFromZero);
        }

        var currency = await db.Companies.AsNoTracking()
            .Where(x => x.Id == actor.CompanyId)
            .Select(x => x.BaseCurrency)
            .FirstOrDefaultAsync(ct) ?? "INR";

        return new ReportBuilderResult(
            source.Key,
            source.Label,
            outputColumns,
            finalRows,
            totals,
            finalRows.Count,
            truncated,
            groupCol?.Key,
            DateTimeOffset.UtcNow,
            currency);
    }

    // ------------------------------------------------------------------ Saved Reports CRUD

    public async Task<IReadOnlyList<SavedReportDto>> ListSavedAsync(Actor actor, CancellationToken ct = default)
    {
        actor.Require(Permissions.ReportsView);
        var rows = await db.SavedReports.AsNoTracking()
            .Where(x => x.CompanyId == actor.CompanyId && (x.IsShared || x.CreatedBy == actor.UserId))
            .OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            .ToListAsync(ct);

        var userIds = rows.Where(x => x.CreatedBy.HasValue).Select(x => x.CreatedBy!.Value).Distinct().ToList();
        var users = userIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        return rows.Select(r => ToDto(r, r.CreatedBy.HasValue ? users.GetValueOrDefault(r.CreatedBy.Value) : null)).ToList();
    }

    public async Task<SavedReportDto> CreateSavedAsync(Actor actor, SaveReportInput input, CancellationToken ct = default)
    {
        RequireCanSaveReport(actor);
        var (name, desc, source, cols, groupBy, sortBy) = ValidateSaveInput(actor, input);

        var exists = await db.SavedReports.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Name == name, ct);
        if (exists)
            throw new ConflictException("report.duplicate_name", $"A saved report named '{name}' already exists.");

        var entity = new SavedReport
        {
            CompanyId = actor.CompanyId,
            Name = name,
            Description = desc,
            DataSource = source.Key,
            ColumnsJson = JsonSerializer.Serialize(cols, Json),
            FiltersJson = JsonSerializer.Serialize(input.Filters ?? new SavedReportFilters(), Json),
            GroupBy = groupBy,
            SortBy = sortBy,
            SortDescending = input.SortDescending,
            IsShared = input.IsShared,
        };
        db.SavedReports.Add(entity);
        audit.Add(actor.CompanyId, "saved_report.created", "SavedReport", entity.Id, new { entity.Name, entity.DataSource, entity.IsShared });
        await db.SaveChangesAsync(ct);

        var creatorName = await db.Users.AsNoTracking().Where(u => u.Id == actor.UserId).Select(u => u.FullName).FirstOrDefaultAsync(ct);
        return ToDto(entity, creatorName);
    }

    public async Task<SavedReportDto> UpdateSavedAsync(Actor actor, Guid id, SaveReportInput input, CancellationToken ct = default)
    {
        RequireCanSaveReport(actor);
        var entity = await db.SavedReports.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Saved report not found.");

        if (!entity.IsShared && entity.CreatedBy != actor.UserId && !actor.Has(Permissions.CompanyManage))
            throw new NotFoundException("Saved report not found.");

        var (name, desc, source, cols, groupBy, sortBy) = ValidateSaveInput(actor, input);

        var duplicate = await db.SavedReports.AnyAsync(x => x.CompanyId == actor.CompanyId && x.Name == name && x.Id != id, ct);
        if (duplicate)
            throw new ConflictException("report.duplicate_name", $"A saved report named '{name}' already exists.");

        entity.Name = name;
        entity.Description = desc;
        entity.DataSource = source.Key;
        entity.ColumnsJson = JsonSerializer.Serialize(cols, Json);
        entity.FiltersJson = JsonSerializer.Serialize(input.Filters ?? new SavedReportFilters(), Json);
        entity.GroupBy = groupBy;
        entity.SortBy = sortBy;
        entity.SortDescending = input.SortDescending;
        entity.IsShared = input.IsShared;

        audit.Add(actor.CompanyId, "saved_report.updated", "SavedReport", entity.Id, new { entity.Name, entity.DataSource, entity.IsShared });
        await db.SaveChangesAsync(ct);

        var creatorName = entity.CreatedBy.HasValue
            ? await db.Users.AsNoTracking().Where(u => u.Id == entity.CreatedBy.Value).Select(u => u.FullName).FirstOrDefaultAsync(ct)
            : null;
        return ToDto(entity, creatorName);
    }

    public async Task DeleteSavedAsync(Actor actor, Guid id, CancellationToken ct = default)
    {
        RequireCanSaveReport(actor);
        var entity = await db.SavedReports.FirstOrDefaultAsync(x => x.Id == id && x.CompanyId == actor.CompanyId, ct)
            ?? throw new NotFoundException("Saved report not found.");

        if (!entity.IsShared && entity.CreatedBy != actor.UserId && !actor.Has(Permissions.CompanyManage))
            throw new NotFoundException("Saved report not found.");

        db.SavedReports.Remove(entity);
        audit.Add(actor.CompanyId, "saved_report.deleted", "SavedReport", entity.Id, new { entity.Name, entity.DataSource });
        await db.SaveChangesAsync(ct);
    }

    private static void RequireCanSaveReport(Actor actor)
    {
        actor.Require(Permissions.ReportsView);
        if (!SaveWritePermissions.Any(actor.Has))
            throw new ForbiddenException("Saving or modifying reports requires write permissions.");
    }

    private static (string Name, string? Description, ReportSourceDef Source, List<string> Columns, string? GroupBy, string? SortBy)
        ValidateSaveInput(Actor actor, SaveReportInput input)
    {
        var name = input.Name?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name))
            throw new BusinessRuleException("report.name_required", "Report name is required.");
        if (name.Length > 140)
            throw new BusinessRuleException("report.name_length", "Report name must be 140 characters or fewer.");

        var desc = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        if (desc is not null && desc.Length > 500)
            throw new BusinessRuleException("report.description_length", "Description must be 500 characters or fewer.");

        var sourceKey = input.DataSource?.Trim() ?? "";
        if (!SourceMap.TryGetValue(sourceKey, out var source))
            throw new BusinessRuleException("report.invalid_source", $"Unknown data source '{sourceKey}'.");
        actor.Require(source.RequiredPermission);

        var cols = ResolveColumns(source, input.Columns).Select(c => c.Key).ToList();

        string? groupBy = null;
        if (!string.IsNullOrWhiteSpace(input.GroupBy))
        {
            var g = source.Columns.FirstOrDefault(c => c.Key.Equals(input.GroupBy.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw new BusinessRuleException("report.invalid_group_by", $"Invalid group-by column '{input.GroupBy}'.");
            groupBy = g.Key;
        }

        string? sortBy = null;
        if (!string.IsNullOrWhiteSpace(input.SortBy))
        {
            var trimmedSort = input.SortBy.Trim();
            if (groupBy is not null && trimmedSort.Equals("count", StringComparison.OrdinalIgnoreCase))
                sortBy = "count";
            else
            {
                var s = source.Columns.FirstOrDefault(c => c.Key.Equals(trimmedSort, StringComparison.OrdinalIgnoreCase))
                    ?? throw new BusinessRuleException("report.invalid_sort_by", $"Invalid sort column '{input.SortBy}'.");
                sortBy = s.Key;
            }
        }

        return (name, desc, source, cols, groupBy, sortBy);
    }

    private static SavedReportDto ToDto(SavedReport r, string? createdByName)
    {
        IReadOnlyList<string> cols;
        try { cols = JsonSerializer.Deserialize<List<string>>(r.ColumnsJson, Json) ?? []; }
        catch { cols = []; }

        SavedReportFilters filters;
        try { filters = JsonSerializer.Deserialize<SavedReportFilters>(r.FiltersJson, Json) ?? new SavedReportFilters(); }
        catch { filters = new SavedReportFilters(); }

        return new SavedReportDto(
            r.Id,
            r.Name,
            r.Description,
            r.DataSource,
            cols,
            filters,
            r.GroupBy,
            r.SortBy,
            r.SortDescending,
            r.IsShared,
            r.CreatedBy,
            createdByName,
            r.CreatedAt,
            r.UpdatedAt);
    }

    // ------------------------------------------------------------------ Data Source Queries

    private async Task<List<Dictionary<string, object?>>> FetchRowsAsync(
        Actor actor, string sourceKey, DateOnly? from, DateOnly? to, string? status, CancellationToken ct)
    {
        var c = actor.CompanyId;
        var br = actor.BranchScope;

        switch (sourceKey)
        {
            case "journals":
            {
                var q = db.Journals.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.JournalDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.JournalDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<JournalStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.JournalDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.JournalDate, x.Status, x.Narration, x.TotalDebit, x.BranchId })
                    .ToListAsync(ct);
                var branches = await BranchMapAsync(c, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["entryDate"] = Iso(x.JournalDate),
                    ["status"] = x.Status.ToString(),
                    ["narration"] = x.Narration,
                    ["totalDebit"] = x.TotalDebit,
                    ["branchCode"] = branches.GetValueOrDefault(x.BranchId, ""),
                }).ToList();
            }

            case "sales-invoices":
            {
                var q = db.SalesInvoices.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.InvoiceDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.InvoiceDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<SalesInvoiceStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.InvoiceDate, x.Status, x.CustomerId, x.TaxableAmount, Tax = x.Cgst + x.Sgst + x.Igst, x.TotalAmount, x.BranchId })
                    .ToListAsync(ct);
                var branches = await BranchMapAsync(c, ct);
                var custIds = list.Select(x => x.CustomerId).Distinct().ToList();
                var customers = custIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Customers.AsNoTracking().Where(x => x.CompanyId == c && custIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["invoiceDate"] = Iso(x.InvoiceDate),
                    ["status"] = x.Status.ToString(),
                    ["customerName"] = customers.GetValueOrDefault(x.CustomerId, ""),
                    ["subtotal"] = x.TaxableAmount,
                    ["taxAmount"] = x.Tax,
                    ["total"] = x.TotalAmount,
                    ["branchCode"] = branches.GetValueOrDefault(x.BranchId, ""),
                }).ToList();
            }

            case "supplier-invoices":
            {
                var q = db.SupplierInvoices.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.InvoiceDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.InvoiceDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<SupplierInvoiceStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.SupplierInvoiceNumber, x.InvoiceDate, x.Status, x.SupplierId, x.TaxableAmount, Tax = x.Cgst + x.Sgst + x.Igst, x.TotalAmount, x.BranchId })
                    .ToListAsync(ct);
                var branches = await BranchMapAsync(c, ct);
                var supIds = list.Select(x => x.SupplierId).Distinct().ToList();
                var suppliers = supIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Suppliers.AsNoTracking().Where(x => x.CompanyId == c && supIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? (string.IsNullOrWhiteSpace(x.SupplierInvoiceNumber) ? "(Draft)" : x.SupplierInvoiceNumber),
                    ["invoiceDate"] = Iso(x.InvoiceDate),
                    ["status"] = x.Status.ToString(),
                    ["supplierName"] = suppliers.GetValueOrDefault(x.SupplierId, ""),
                    ["subtotal"] = x.TaxableAmount,
                    ["taxAmount"] = x.Tax,
                    ["total"] = x.TotalAmount,
                    ["branchCode"] = branches.GetValueOrDefault(x.BranchId, ""),
                }).ToList();
            }

            case "purchase-orders":
            {
                var q = db.PurchaseOrders.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.OrderDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.OrderDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<PurchaseOrderStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.OrderDate, x.Status, x.SupplierId, x.TotalAmount, x.BranchId })
                    .ToListAsync(ct);
                var branches = await BranchMapAsync(c, ct);
                var supIds = list.Select(x => x.SupplierId).Distinct().ToList();
                var suppliers = supIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Suppliers.AsNoTracking().Where(x => x.CompanyId == c && supIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["orderDate"] = Iso(x.OrderDate),
                    ["status"] = x.Status.ToString(),
                    ["supplierName"] = suppliers.GetValueOrDefault(x.SupplierId, ""),
                    ["total"] = x.TotalAmount,
                    ["branchCode"] = branches.GetValueOrDefault(x.BranchId, ""),
                }).ToList();
            }

            case "sales-orders":
            {
                var q = db.SalesOrders.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.OrderDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.OrderDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<SalesOrderStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.OrderDate, x.Status, x.CustomerId, x.TotalAmount, x.BranchId })
                    .ToListAsync(ct);
                var branches = await BranchMapAsync(c, ct);
                var custIds = list.Select(x => x.CustomerId).Distinct().ToList();
                var customers = custIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Customers.AsNoTracking().Where(x => x.CompanyId == c && custIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["orderDate"] = Iso(x.OrderDate),
                    ["status"] = x.Status.ToString(),
                    ["customerName"] = customers.GetValueOrDefault(x.CustomerId, ""),
                    ["total"] = x.TotalAmount,
                    ["branchCode"] = branches.GetValueOrDefault(x.BranchId, ""),
                }).ToList();
            }

            case "production-orders":
            {
                var q = db.ProductionOrders.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => (x.PlannedDate ?? x.OrderDate) >= from.Value);
                if (to.HasValue) q = q.Where(x => (x.PlannedDate ?? x.OrderDate) <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<ProductionOrderStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.PlannedDate ?? x.OrderDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, PlannedStart = x.PlannedDate ?? x.OrderDate, x.Status, x.FinishedItemId, x.PlannedQuantity, x.CompletedQuantity, x.ScrapQuantity })
                    .ToListAsync(ct);
                var itemIds = list.Select(x => x.FinishedItemId).Distinct().ToList();
                var items = itemIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Items.AsNoTracking().Where(x => x.CompanyId == c && itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Code, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["plannedStart"] = Iso(x.PlannedStart),
                    ["status"] = x.Status.ToString(),
                    ["itemCode"] = items.GetValueOrDefault(x.FinishedItemId, ""),
                    ["plannedQty"] = x.PlannedQuantity,
                    ["completedQty"] = x.CompletedQuantity,
                    ["scrapQty"] = x.ScrapQuantity,
                }).ToList();
            }

            case "employees":
            {
                var q = db.Employees.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.DateOfJoining >= from.Value);
                if (to.HasValue) q = q.Where(x => x.DateOfJoining <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<EmployeeStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.DateOfJoining).ThenBy(x => x.Code).Take(SqlReadCap)
                    .Select(x => new { x.Code, x.Name, x.EmploymentType, x.Status, x.DateOfJoining, x.DepartmentId })
                    .ToListAsync(ct);
                var deptIds = list.Where(x => x.DepartmentId.HasValue).Select(x => x.DepartmentId!.Value).Distinct().ToList();
                var depts = deptIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Departments.AsNoTracking().Where(x => x.CompanyId == c && deptIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["code"] = x.Code,
                    ["name"] = x.Name,
                    ["employmentType"] = x.EmploymentType.ToString(),
                    ["status"] = x.Status.ToString(),
                    ["dateOfJoining"] = Iso(x.DateOfJoining),
                    ["departmentName"] = x.DepartmentId.HasValue ? depts.GetValueOrDefault(x.DepartmentId.Value, "") : "",
                }).ToList();
            }

            case "shipments":
            {
                var q = db.Shipments.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue) q = q.Where(x => x.PlannedDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.PlannedDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<ShipmentStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.PlannedDate).ThenByDescending(x => x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.PlannedDate, x.Status, x.CarrierId, x.VehicleNumber, x.FreightAmount })
                    .ToListAsync(ct);
                var carrierIds = list.Select(x => x.CarrierId).Distinct().ToList();
                var carriers = carrierIds.Count == 0
                    ? new Dictionary<Guid, string>()
                    : await db.Carriers.AsNoTracking().Where(x => x.CompanyId == c && carrierIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Name, ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number ?? "(Draft)",
                    ["plannedDate"] = Iso(x.PlannedDate),
                    ["status"] = x.Status.ToString(),
                    ["carrierName"] = carriers.GetValueOrDefault(x.CarrierId, ""),
                    ["vehicleNumber"] = x.VehicleNumber ?? "",
                    ["freightAmount"] = x.FreightAmount,
                }).ToList();
            }

            case "projects":
            {
                var q = db.Projects.AsNoTracking()
                    .Where(x => x.CompanyId == c && (br == null || (x.BranchId != null && br.Contains(x.BranchId.Value))));
                if (from.HasValue) q = q.Where(x => x.StartDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.StartDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<ProjectStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.StartDate).ThenBy(x => x.Code).Take(SqlReadCap)
                    .Select(x => new { x.Code, x.Name, x.Status, x.StartDate, x.TargetEndDate, x.BudgetCost })
                    .ToListAsync(ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["code"] = x.Code,
                    ["name"] = x.Name,
                    ["status"] = x.Status.ToString(),
                    ["startDate"] = Iso(x.StartDate),
                    ["targetEndDate"] = x.TargetEndDate.HasValue ? Iso(x.TargetEndDate.Value) : null,
                    ["budgetAmount"] = x.BudgetCost,
                }).ToList();
            }

            case "ehs-incidents":
            {
                var q = db.EhsIncidents.AsNoTracking().Where(x => x.CompanyId == c && (br == null || br.Contains(x.BranchId)));
                if (from.HasValue)
                {
                    var fromUtc = CompanyClock.StartOf(from.Value);
                    q = q.Where(x => x.OccurredAt >= fromUtc);
                }
                if (to.HasValue)
                {
                    var toExclusiveUtc = CompanyClock.StartOf(to.Value.AddDays(1));
                    q = q.Where(x => x.OccurredAt < toExclusiveUtc);
                }
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<IncidentStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.OccurredAt).Take(SqlReadCap)
                    .Select(x => new { x.Number, x.Kind, x.OccurredAt, x.Location, x.Severity, x.Status, x.LostTime })
                    .ToListAsync(ct);
                return list.Select(x => new Dictionary<string, object?>
                {
                    ["number"] = x.Number,
                    ["kind"] = x.Kind.ToString(),
                    ["occurredAt"] = CompanyClock.DateOf(x.OccurredAt).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                    ["location"] = x.Location ?? "",
                    ["severity"] = x.Severity.ToString(),
                    ["status"] = x.Status.ToString(),
                    ["injuryReported"] = x.LostTime ? "Yes" : "No",
                }).ToList();
            }

            case "documents":
            {
                var q = db.ControlledDocuments.AsNoTracking().Where(x => x.CompanyId == c);
                if (from.HasValue) q = q.Where(x => x.ExpiryDate != null && x.ExpiryDate >= from.Value);
                if (to.HasValue) q = q.Where(x => x.ExpiryDate != null && x.ExpiryDate <= to.Value);
                if (!string.IsNullOrEmpty(status))
                {
                    if (!Enum.TryParse<ControlledDocumentStatus>(status, true, out var st)) return [];
                    q = q.Where(x => x.Status == st);
                }
                var list = await q.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt).Take(SqlReadCap)
                    .Select(x => new { x.DocNumber, x.Title, x.Category, x.Status, x.CurrentVersionNo, x.ExpiryDate, x.AccessScope, x.RequiredPermission, x.CreatedBy })
                    .ToListAsync(ct);
                return list
                    .Where(x => CanViewDocument(actor, x.AccessScope, x.RequiredPermission, x.CreatedBy))
                    .Select(x => new Dictionary<string, object?>
                    {
                        ["docNumber"] = x.DocNumber,
                        ["title"] = x.Title,
                        ["category"] = x.Category.ToString(),
                        ["status"] = x.Status.ToString(),
                        ["currentVersionNo"] = x.CurrentVersionNo,
                        ["expiryDate"] = x.ExpiryDate.HasValue ? Iso(x.ExpiryDate.Value) : null,
                    }).ToList();
            }

            default:
                throw new BusinessRuleException("report.invalid_source", $"Unknown data source '{sourceKey}'.");
        }
    }

    private Task<Dictionary<Guid, string>> BranchMapAsync(Guid companyId, CancellationToken ct) =>
        db.Branches.AsNoTracking().Where(b => b.CompanyId == companyId).ToDictionaryAsync(b => b.Id, b => b.Code, ct);

    private static bool CanViewDocument(Actor actor, DocumentAccessScope scope, string? requiredPermission, Guid? createdBy)
    {
        if (scope == DocumentAccessScope.Company) return true;
        if (actor.Has(Permissions.DocumentsApprove) || (createdBy.HasValue && createdBy.Value == actor.UserId)) return true;
        if (scope == DocumentAccessScope.Confidential) return false;
        if (string.IsNullOrWhiteSpace(requiredPermission)) return false;
        return requiredPermission
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Any(actor.Has);
    }

    // ------------------------------------------------------------------ Helpers

    private static List<ReportColumnDef> ResolveColumns(ReportSourceDef source, IReadOnlyList<string>? requested)
    {
        if (requested is null || requested.Count == 0)
            return source.Columns.ToList();

        var colByKey = source.Columns.ToDictionary(c => c.Key, StringComparer.OrdinalIgnoreCase);
        var resolved = new List<ReportColumnDef>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var raw in requested)
        {
            var key = raw?.Trim();
            if (string.IsNullOrEmpty(key)) continue;
            if (colByKey.TryGetValue(key, out var def) && seen.Add(def.Key))
                resolved.Add(def);
        }

        if (resolved.Count == 0)
            throw new BusinessRuleException("report.invalid_columns", $"Select at least one valid column for '{source.Key}'.");

        return resolved;
    }

    private static ReportColumnDef ResolveSortColumn(IReadOnlyList<ReportColumnDef> columns, string? sortBy, bool isGrouped)
    {
        if (!string.IsNullOrWhiteSpace(sortBy))
        {
            var match = columns.FirstOrDefault(c => c.Key.Equals(sortBy.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        if (isGrouped) return columns.FirstOrDefault(c => c.Key == "count") ?? columns[0];
        return columns.FirstOrDefault(c => c.Type == "date") ?? columns[0];
    }

    private static List<Dictionary<string, object?>> SortRows(
        List<Dictionary<string, object?>> rows, ReportColumnDef sortCol, bool desc)
    {
        if (rows.Count <= 1) return rows;

        if (sortCol.Type == "number")
        {
            return desc
                ? rows.OrderByDescending(r => ToDecimal(r.GetValueOrDefault(sortCol.Key))).ToList()
                : rows.OrderBy(r => ToDecimal(r.GetValueOrDefault(sortCol.Key))).ToList();
        }

        return desc
            ? rows.OrderByDescending(r => FormatSearchText(r.GetValueOrDefault(sortCol.Key)), StringComparer.OrdinalIgnoreCase).ToList()
            : rows.OrderBy(r => FormatSearchText(r.GetValueOrDefault(sortCol.Key)), StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static string Iso(DateOnly d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string GroupKeyOf(Dictionary<string, object?> row, string key)
    {
        var v = row.GetValueOrDefault(key);
        if (v is null) return "(Blank)";
        var s = FormatSearchText(v).Trim();
        return string.IsNullOrEmpty(s) ? "(Blank)" : s;
    }

    private static string FormatSearchText(object? value) => value switch
    {
        null => "",
        string s => s,
        decimal d => d.ToString(CultureInfo.InvariantCulture),
        int i => i.ToString(CultureInfo.InvariantCulture),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString() ?? "",
    };

    private static decimal ToDecimal(object? value) => value switch
    {
        decimal d => d,
        int i => i,
        long l => l,
        double dbl => (decimal)dbl,
        float fl => (decimal)fl,
        _ => 0m,
    };
}
