using Microsoft.EntityFrameworkCore;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>Runs every minute from a hosted worker: "appointment approaching" notices and delay refreshes.</summary>
public class MaintenanceService : IMaintenanceService
{
    private readonly ApplicationDbContext _db;
    private readonly IClock _clock;
    private readonly IWaitingTimeService _waiting;
    private readonly INotificationService _notifications;
    private readonly IQueueEvents _events;

    public MaintenanceService(ApplicationDbContext db, IClock clock, IWaitingTimeService waiting,
        INotificationService notifications, IQueueEvents events)
    {
        _db = db;
        _clock = clock;
        _waiting = waiting;
        _notifications = notifications;
        _events = events;
    }

    public async Task RunAsync()
    {
        var today = _clock.Today;
        var nowLocal = _clock.LocalNow;

        var upcoming = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueDate == today && t.QueueStatus == QueueStatus.Confirmed)
            .Select(t => new { t.QueueTicketId, t.AppointmentId, t.Appointment.CustomerId, t.Appointment.AppointmentTime })
            .ToListAsync();

        foreach (var t in upcoming)
        {
            var minutes = (today.ToDateTime(t.AppointmentTime) - nowLocal).TotalMinutes;
            if (minutes > 60 || minutes < -30) continue;

            var tracker = await _waiting.GetTrackerAsync(t.QueueTicketId);
            if (tracker == null || string.IsNullOrEmpty(tracker.ArrivalMessage)) continue;

            await _notifications.NotifyAsync(t.CustomerId, NotificationType.Approaching, tracker.ArrivalMessage,
                $"approaching:{t.QueueTicketId}", t.AppointmentId);
        }

        var activeBranches = await _db.QueueTickets.AsNoTracking()
            .Where(t => t.QueueDate == today && (t.QueueStatus == QueueStatus.Waiting || t.QueueStatus == QueueStatus.Confirmed))
            .Select(t => t.BranchId).Distinct().ToListAsync();

        foreach (var branchId in activeBranches)
        {
            await _events.OnQueueChangedAsync(branchId, today);
        }
    }
}
