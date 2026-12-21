using Microsoft.AspNetCore.SignalR;
using QFlow.Core.DTOs;
using QFlow.Core.Interfaces;
using QFlow.Web.Hubs;

namespace QFlow.Web.Services;

public class SignalRPublisher : IRealtimePublisher
{
    private readonly IHubContext<QueueHub> _queueHub;
    private readonly IHubContext<DisplayHub> _displayHub;
    private readonly IWaitingTimeService _waiting;
    private readonly IQueueQueryService _queries;
    private readonly IClock _clock;

    public SignalRPublisher(IHubContext<QueueHub> queueHub, IHubContext<DisplayHub> displayHub,
        IWaitingTimeService waiting, IQueueQueryService queries, IClock clock)
    {
        _queueHub = queueHub;
        _displayHub = displayHub;
        _waiting = waiting;
        _queries = queries;
        _clock = clock;
    }

    public Task PublishNotificationAsync(string userId, NotificationDto notification, int unreadCount) =>
        _queueHub.Clients.Group($"user-{userId}").SendAsync("NotificationReceived", notification, unreadCount);

    public async Task PublishQueueChangedAsync(int branchId, DateOnly date)
    {
        var trackers = await _waiting.GetBranchTrackersAsync(branchId, date);
        foreach (var tracker in trackers)
        {
            await _queueHub.Clients.Group($"user-{tracker.CustomerId}").SendAsync("QueueUpdated", tracker);
        }

        await _queueHub.Clients.Group($"branch-{branchId}-staff").SendAsync("BranchQueueChanged");

        if (date == _clock.Today)
        {
            var display = await _queries.GetDisplayAsync(branchId);
            if (display != null)
            {
                await _displayHub.Clients.Group($"display-{branchId}").SendAsync("DisplayUpdated", display);
            }
        }
    }
}
