using QFlow.Core.Entities;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

public class ActivityLogService : IActivityLogService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;

    public ActivityLogService(ApplicationDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    public async Task LogAsync(string? userId, string action, string entityType, string? entityId = null, string? details = null)
    {
        _db.ActivityLogs.Add(new ActivityLog
        {
            UserId = userId,
            Action = action,
            EntityType = entityType,
            EntityId = entityId,
            Details = details is { Length: > 500 } ? details[..500] : details,
            CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();
    }
}
