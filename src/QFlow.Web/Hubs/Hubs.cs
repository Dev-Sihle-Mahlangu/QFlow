using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Interfaces;
using QFlow.Web.Services;

namespace QFlow.Web.Hubs;

/// <summary>
/// Authenticated hub. A connection can only join its own user group and (for staff) its own branch group.
/// Clients can never choose which groups to join, so customers only receive their own data.
/// </summary>
[Authorize]
public class QueueHub : Hub
{
    public override async Task OnConnectedAsync()
    {
        var user = Context.User!;
        await Groups.AddToGroupAsync(Context.ConnectionId, $"user-{user.GetUserId()}");

        var branchId = user.GetBranchId();
        if (branchId.HasValue && (user.IsInRole(Roles.Agent) || user.IsInRole(Roles.Manager)))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, $"branch-{branchId}-staff");
        }

        await base.OnConnectedAsync();
    }
}

/// <summary>Public hub for branch TVs. Only sends the privacy-safe DisplayDto.</summary>
public class DisplayHub : Hub
{
    private readonly IQueueQueryService _queries;

    public DisplayHub(IQueueQueryService queries) => _queries = queries;

    public async Task JoinDisplay(int branchId)
    {
        var snapshot = await _queries.GetDisplayAsync(branchId);
        if (snapshot == null) return;

        await Groups.AddToGroupAsync(Context.ConnectionId, $"display-{branchId}");
        await Clients.Caller.SendAsync("DisplayUpdated", snapshot);
    }
}
