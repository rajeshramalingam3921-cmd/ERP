namespace Rajex.Domain.Audit;

/// <summary>Append-only record of a sensitive action. The database rejects updates and deletes.</summary>
public class AuditLog
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string? EntityId { get; set; }
    /// <summary>JSON payload describing the change (never contains secrets).</summary>
    public string? Data { get; set; }
    public string? CorrelationId { get; set; }
    public string? IpAddress { get; set; }
}
