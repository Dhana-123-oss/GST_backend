using System.Security.Claims;
using System.Text.Json;
using KirubaGST.Domain;

namespace KirubaGST.Infrastructure.Services;

/// <summary>Adds audit rows to the current DbContext. They are saved with the business change.</summary>
public class AuditService(AppDbContext db)
{
    public void Add(ClaimsPrincipal user, string action, string entityType, string entityId, object? details = null)
    {
        db.AuditLogs.Add(new AuditLog
        {
            TimestampUtc = DateTime.UtcNow,
            UserName = user.Identity?.Name ?? "unknown",
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details is null ? null : JsonSerializer.Serialize(details)
        });
    }
}
