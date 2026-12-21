using Microsoft.Extensions.Logging;
using QFlow.Core.Interfaces;

namespace QFlow.Infrastructure.Services;

public class QueueEvents : IQueueEvents
{
    private readonly INotificationService _notifications;
    private readonly IRealtimePublisher _publisher;
    private readonly ILogger<QueueEvents> _logger;

    public QueueEvents(INotificationService notifications, IRealtimePublisher publisher, ILogger<QueueEvents> logger)
    {
        _notifications = notifications;
        _publisher = publisher;
        _logger = logger;
    }

    /// <summary>Recalculates alerts and pushes fresh estimates. Failures here must never break the user's action.</summary>
    public async Task OnQueueChangedAsync(int branchId, DateOnly date)
    {
        try
        {
            await _notifications.SendPositionAlertsAsync(branchId, date);
            await _publisher.PublishQueueChangedAsync(branchId, date);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Queue change processing failed for branch {BranchId} on {Date}.", branchId, date);
        }
    }
}
