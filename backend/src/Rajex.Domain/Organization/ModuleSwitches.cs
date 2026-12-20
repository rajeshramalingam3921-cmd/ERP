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
        new("PP", "Production (BOMs, MRP, shop floor)", ["manufacturing", "job-work"]),
        new("QM", "Quality", ["quality"]),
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
}
