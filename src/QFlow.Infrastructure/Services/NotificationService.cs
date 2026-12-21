using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

public class NotificationService : INotificationService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IRealtimePublisher _publisher;
    private readonly IWaitingTimeService _waiting;
    private readonly ILogger<NotificationService> _logger;

    public NotificationService(ApplicationDbContext db, IClock clock, IRealtimePublisher publisher,
        IWaitingTimeService waiting, ILogger<NotificationService> logger)
    {
        _db = db;
        _clock = clock;
        _publisher = publisher;
        _waiting = waiting;
        _logger = logger;
    }

    public async Task NotifyAsync(string userId, NotificationType type, string message, string? dedupKey = null, int? appointmentId = null)
    {
        if (dedupKey != null && await _db.Notifications.AnyAsync(n => n.UserId == userId && n.DedupKey == dedupKey))
        {
            return;
        }

        var notification = new Notification
        {
            UserId = userId,
            NotificationType = type,
            Message = message.Length > 300 ? message[..300] : message,
            CreatedAt = _clock.UtcNow,
            DedupKey = dedupKey,
            RelatedAppointmentId = appointmentId
        };

        _db.Notifications.Add(notification);
        try
        {
            await _db.SaveChangesAsync();
        }
        catch (DbUpdateException)
        {
            // Another request created the same notification first (unique index on user + dedup key).
            _db.Entry(notification).State = EntityState.Detached;
            return;
        }

        try
        {
            var unread = await UnreadCountAsync(userId);
            await _publisher.PublishNotificationAsync(userId, ToDto(notification), unread);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not push notification {Id} in real time.", notification.NotificationId);
        }
    }

    public async Task<List<NotificationDto>> GetAsync(string userId, int take = 50)
    {
        var rows = await _db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.NotificationId)
            .Take(take)
            .ToListAsync();
        return rows.Select(ToDto).ToList();
    }

    public Task<int> UnreadCountAsync(string userId) =>
        _db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead);

    public async Task<bool> MarkReadAsync(string userId, int notificationId)
    {
        var rows = await _db.Notifications
            .Where(n => n.NotificationId == notificationId && n.UserId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
        return rows > 0;
    }

    public async Task MarkAllReadAsync(string userId)
    {
        await _db.Notifications.Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true));
    }

    /// <summary>
    /// Sends "getting close" and "branch delay" notifications. De-duplicated by key, so calling it
    /// after every queue change never produces repeats.
    /// </summary>
    public async Task SendPositionAlertsAsync(int branchId, DateOnly date)
    {
        var trackers = await _waiting.GetBranchTrackersAsync(branchId, date);

        foreach (var t in trackers)
        {
            if (t.Status == nameof(QueueStatus.Waiting) && t.CustomersAhead is 5 or 2 or 0)
            {
                var message = t.CustomersAhead == 0
                    ? $"You are next in line. Ticket {t.TicketNumber} will be called shortly."
                    : $"Your queue position has moved up. {t.CustomersAhead} customers are ahead of ticket {t.TicketNumber}.";
                await NotifyAsync(t.CustomerId, NotificationType.PositionChanged, message,
                    $"pos:{t.TicketId}:{t.CustomersAhead}", t.AppointmentId);
            }

            var waitingOrExpected = t.Status is nameof(QueueStatus.Waiting) or nameof(QueueStatus.Confirmed);
            if (waitingOrExpected && t.BranchDelayMinutes >= 15)
            {
                var bucket = t.BranchDelayMinutes / 15;
                var estimate = t.EstimatedServiceTime != null ? $" Your estimated service time is now about {t.EstimatedServiceTime}." : string.Empty;
                await NotifyAsync(t.CustomerId, NotificationType.Delay,
                    $"The branch is running about {t.BranchDelayMinutes} minutes behind schedule.{estimate}",
                    $"delay:{t.TicketId}:{bucket}", t.AppointmentId);
            }
        }
    }

    private NotificationDto ToDto(Notification n) => new()
    {
        NotificationId = n.NotificationId,
        Message = n.Message,
        Type = n.NotificationType.ToString(),
        IsRead = n.IsRead,
        CreatedAt = _clock.ToLocal(n.CreatedAt).ToString("dd MMM HH:mm"),
        AppointmentId = n.RelatedAppointmentId
    };
}
