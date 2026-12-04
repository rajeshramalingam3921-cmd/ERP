using System.Text.Json;
using Rajex.Domain.Audit;
using Rajex.Infrastructure.Persistence;

namespace Rajex.Infrastructure.Services;

/// <summary>Adds audit records to the current unit of work so they commit atomically with the change.</summary>
public class AuditWriter(RajexDbContext db, ICurrentUserAccessor? current = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public void Add(Guid? companyId, string action, string entityType, object? entityId, object? data = null, Guid? userId = null) =>
        db.AuditLogs.Add(new AuditLog
        {
            Timestamp = DateTimeOffset.UtcNow,
            CompanyId = companyId,
            UserId = userId ?? current?.UserId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId?.ToString(),
            Data = data is null ? null : JsonSerializer.Serialize(data, Json),
            CorrelationId = current?.CorrelationId,
            IpAddress = current?.IpAddress,
        });
}
