using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Web.Services;

namespace QFlow.Web.Controllers.Api;

public abstract class QFlowApiController : ControllerBase
{
    protected IActionResult Failure(ServiceResult result)
    {
        var detail = result.Error ?? "The request could not be completed.";
        var problem = new ProblemDetails { Detail = detail };
        if (detail.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            problem.Status = StatusCodes.Status404NotFound;
            problem.Title = "Not found";
            return NotFound(problem);
        }

        problem.Status = StatusCodes.Status409Conflict;
        problem.Title = "Request could not be completed";
        return Conflict(problem);
    }
}

[ApiController]
[Route("api/branches")]
public class BranchesApiController : QFlowApiController
{
    private readonly ICatalogueService _catalogue;
    private readonly IQueueQueryService _queries;
    private readonly IClock _clock;

    public BranchesApiController(ICatalogueService catalogue, IQueueQueryService queries, IClock clock)
    {
        _catalogue = catalogue;
        _queries = queries;
        _clock = clock;
    }

    /// <summary>Public directory of active branches.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(List<CatalogueBranchDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll() => Ok(await _catalogue.GetBranchesAsync());

    [HttpGet("{id:int}")]
    [ProducesResponseType(typeof(CatalogueBranchDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id)
    {
        var branch = await _catalogue.GetBranchAsync(id);
        return branch == null ? NotFound() : Ok(branch);
    }

    [HttpGet("{id:int}/services")]
    [ProducesResponseType(typeof(List<CatalogueServiceDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetServices(int id)
    {
        var branch = await _catalogue.GetBranchAsync(id);
        return branch == null ? NotFound() : Ok(branch.Services);
    }

    /// <summary>Live queue for a branch (staff of that branch and administrators only).</summary>
    [HttpGet("{id:int}/queue")]
    [Authorize(Roles = Roles.AllStaff)]
    [ProducesResponseType(typeof(List<QueueItemDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> GetQueue(int id)
    {
        var actor = User.ToActor();
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, id)) return Forbid();
        return Ok(await _queries.GetBranchQueueAsync(id, _clock.Today));
    }
}

[ApiController]
[Route("api/appointments")]
[Authorize]
public class AppointmentsApiController : QFlowApiController
{
    private readonly IAppointmentService _appointments;
    private readonly ICheckInService _checkIn;

    public AppointmentsApiController(IAppointmentService appointments, ICheckInService checkIn)
    {
        _appointments = appointments;
        _checkIn = checkIn;
    }

    /// <summary>Available time slots for a branch, service and date (yyyy-MM-dd).</summary>
    [HttpGet("availability")]
    [ProducesResponseType(typeof(IReadOnlyList<SlotDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Availability([FromQuery] int branchId, [FromQuery] int serviceId, [FromQuery] string date)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var d)) return BadRequest(new ProblemDetails { Detail = "Date must be formatted yyyy-MM-dd." });
        return Ok(await _appointments.GetAvailableSlotsAsync(branchId, serviceId, d));
    }

    /// <summary>Dates (yyyy-MM-dd) that still have at least one free slot.</summary>
    [HttpGet("availability/dates")]
    [ProducesResponseType(typeof(IReadOnlyList<string>), StatusCodes.Status200OK)]
    public async Task<IActionResult> AvailableDates([FromQuery] int branchId, [FromQuery] int serviceId) =>
        Ok(await _appointments.GetAvailableDatesAsync(branchId, serviceId));

    [HttpPost]
    [Authorize(Roles = Roles.Customer)]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Book([FromBody] BookingRequest request)
    {
        var result = await _appointments.BookAsync(User.GetUserId(), request);
        if (!result.Success) return Failure(result);
        return CreatedAtAction(nameof(Get), new { id = result.Data!.AppointmentId }, result.Data);
    }

    [HttpGet("{id:int}")]
    [Authorize(Roles = Roles.Customer)]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int id)
    {
        var appointment = await _appointments.GetForCustomerAsync(User.GetUserId(), id);
        return appointment == null ? NotFound() : Ok(appointment);
    }

    [HttpPut("{id:int}/reschedule")]
    [Authorize(Roles = Roles.Customer)]
    [ProducesResponseType(typeof(AppointmentDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Reschedule(int id, [FromBody] RescheduleRequest request)
    {
        var result = await _appointments.RescheduleAsync(User.GetUserId(), id, request);
        return result.Success ? Ok(result.Data) : Failure(result);
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = Roles.Customer)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Cancel(int id)
    {
        var result = await _appointments.CancelAsync(User.GetUserId(), id);
        return result.Success ? NoContent() : Failure(result);
    }

    /// <summary>Customers check in to their own appointment; agents and managers check in customers of their branch.</summary>
    [HttpPost("{id:int}/check-in")]
    [ProducesResponseType(typeof(CheckInResultDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CheckIn(int id)
    {
        var result = User.IsInRole(Roles.Customer)
            ? await _checkIn.CheckInCustomerAsync(User.GetUserId(), id)
            : await _checkIn.CheckInByStaffAsync(User.ToActor(), id);
        return result.Success ? Ok(result.Data) : Failure(result);
    }
}

[ApiController]
[Route("api/queue")]
[Authorize]
public class QueueApiController : QFlowApiController
{
    private readonly IQueueService _queue;
    private readonly IWaitingTimeService _waiting;

    public QueueApiController(IQueueService queue, IWaitingTimeService waiting)
    {
        _queue = queue;
        _waiting = waiting;
    }

    /// <summary>Live tracker for a ticket. Customers see only their own tickets; staff only their branch.</summary>
    [HttpGet("{ticketId:int}")]
    [ProducesResponseType(typeof(TrackerDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(int ticketId)
    {
        var tracker = await _waiting.GetTrackerAsync(ticketId);
        if (tracker == null) return NotFound();

        var actor = User.ToActor();
        var isOwner = tracker.CustomerId == actor.Id;
        var isStaffOfBranch = !User.IsInRole(Roles.Customer) && Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, tracker.BranchId);
        return isOwner || isStaffOfBranch ? Ok(tracker) : NotFound(); // 404 so ticket ids cannot be probed
    }

    [HttpPost("call-next")]
    [Authorize(Roles = Roles.Agent)]
    [ProducesResponseType(typeof(QueueItemDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> CallNext()
    {
        var result = await _queue.CallNextAsync(User.ToActor());
        return result.Success ? Ok(result.Data) : Failure(result);
    }

    [HttpPost("{ticketId:int}/call")]
    [Authorize(Roles = Roles.Agent)]
    [ProducesResponseType(typeof(QueueItemDto), StatusCodes.Status200OK)]
    public async Task<IActionResult> Call(int ticketId)
    {
        var result = await _queue.CallTicketAsync(User.ToActor(), ticketId);
        return result.Success ? Ok(result.Data) : Failure(result);
    }

    [HttpPost("{ticketId:int}/start")]
    [Authorize(Roles = Roles.AgentOrManager)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Start(int ticketId)
    {
        var result = await _queue.StartAsync(User.ToActor(), ticketId);
        return result.Success ? NoContent() : Failure(result);
    }

    [HttpPost("{ticketId:int}/complete")]
    [Authorize(Roles = Roles.AgentOrManager)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Complete(int ticketId, [FromBody] CompleteRequest? request)
    {
        var result = await _queue.CompleteAsync(User.ToActor(), ticketId, request?.Notes);
        return result.Success ? NoContent() : Failure(result);
    }

    [HttpPost("{ticketId:int}/no-show")]
    [Authorize(Roles = Roles.AgentOrManager)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> NoShow(int ticketId)
    {
        var result = await _queue.NoShowAsync(User.ToActor(), ticketId);
        return result.Success ? NoContent() : Failure(result);
    }
}

public class CompleteRequest
{
    [System.ComponentModel.DataAnnotations.StringLength(500)]
    public string? Notes { get; set; }
}

[ApiController]
[Route("api/notifications")]
[Authorize]
public class NotificationsApiController : QFlowApiController
{
    private readonly INotificationService _notifications;

    public NotificationsApiController(INotificationService notifications) => _notifications = notifications;

    [HttpGet]
    [ProducesResponseType(typeof(List<NotificationDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> Get() => Ok(await _notifications.GetAsync(User.GetUserId()));

    [HttpGet("unread-count")]
    public async Task<IActionResult> UnreadCount() => Ok(new { count = await _notifications.UnreadCountAsync(User.GetUserId()) });

    [HttpPut("{id:int}/read")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> MarkRead(int id) =>
        await _notifications.MarkReadAsync(User.GetUserId(), id) ? NoContent() : NotFound();
}

[ApiController]
[Route("api/analytics")]
[Authorize(Roles = Roles.ManagerOrAdmin)]
public class AnalyticsApiController : QFlowApiController
{
    private readonly IAnalyticsService _analytics;
    private readonly IClock _clock;

    public AnalyticsApiController(IAnalyticsService analytics, IClock clock)
    {
        _analytics = analytics;
        _clock = clock;
    }

    [HttpGet("branch/{id:int}")]
    [ProducesResponseType(typeof(DashboardDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Branch(int id, [FromQuery] string? from, [FromQuery] string? to, [FromQuery] int? serviceId)
    {
        var actor = User.ToActor();
        if (!Access.CanAccessBranch(actor.IsAdmin, actor.BranchId, id)) return Forbid();

        var today = _clock.Today;
        var f = DateOnly.TryParseExact(from, "yyyy-MM-dd", out var fd) ? fd : today.AddDays(-13);
        var t = DateOnly.TryParseExact(to, "yyyy-MM-dd", out var td) ? td : today;
        return Ok(await _analytics.GetDashboardAsync(actor, new AnalyticsFilter { BranchId = id, ServiceId = serviceId, From = f, To = t }));
    }
}
