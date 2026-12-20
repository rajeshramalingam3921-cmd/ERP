using Rajex.Domain.Common;

namespace Rajex.Domain.Reporting;

/// <summary>Saved custom report definition created in the Report Builder (Module 11.9).</summary>
public class SavedReport : Entity, ICompanyOwned
{
    public Guid CompanyId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public string DataSource { get; set; } = "";
    public string ColumnsJson { get; set; } = "[]";
    public string FiltersJson { get; set; } = "{}";
    public string? GroupBy { get; set; }
    public string? SortBy { get; set; }
    public bool SortDescending { get; set; } = true;
    public bool IsShared { get; set; } = true;
}
