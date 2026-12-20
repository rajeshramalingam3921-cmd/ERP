namespace Rajex.Domain.Organization;

/// <summary>
/// Optional modules a company can switch off. Core accounting, purchasing, sales, inventory, tax, HR and administration are always on.
/// Each module lists the API route segments (after /companies/{id}/) it owns; the API refuses them while the module is off.
/// </summary>
public static class ModuleSwitches
{
    public record Module(string Code, string Name, string[] RouteSegments);

    public static readonly IReadOnlyList<Module> Optional =
    [
        // Report routes owned by a module are listed as "reports/<name>". Material reservations stay core: production and maintenance both use them.
        new("PP", "Production (BOMs, MRP, shop floor)", ["manufacturing", "job-work", "standard-costs", "reports/production-yield", "reports/batch-genealogy"]),
        new("QM", "Quality", ["quality", "reports/rejection-rate"]),
        new("PM", "Plant maintenance", ["maintenance"]),
        new("PLM", "Engineering changes", ["engineering-changes"]),
        new("SCM", "Supply chain planning", ["supply-chain"]),
        new("PS", "Projects", ["projects"]),
        new("TM", "Transport", ["transport"]),
        new("CRM", "CRM and service", ["crm", "service-contracts"]),
        new("EHS", "Environment, health and safety", ["ehs"]),
    ];

    public static IReadOnlySet<string> Parse(string? stored) =>
        (stored ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>The optional module that owns a route segment, or null for core routes.</summary>
    public static Module? ForSegment(string segment) =>
        Optional.FirstOrDefault(m => m.RouteSegments.Contains(segment, StringComparer.OrdinalIgnoreCase));

    /// <summary>The optional module that owns a company route, given the path segments after /companies/{id}/; checks "reports/&lt;name&gt;" before the first segment.</summary>
    public static Module? ForPath(IReadOnlyList<string> segments)
    {
        if (segments.Count == 0) return null;
        if (segments.Count > 1 && ForSegment($"{segments[0]}/{segments[1]}") is { } nested) return nested;
        return ForSegment(segments[0]);
    }
}
