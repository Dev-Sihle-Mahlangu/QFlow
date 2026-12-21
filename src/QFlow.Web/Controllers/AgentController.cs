using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

[Authorize(Roles = Roles.Agent)]
public class AgentController : QFlowController
{
    private readonly IQueueService _queue;
    private readonly IQueueQueryService _queries;
    private readonly IBranchService _branches;
    private readonly IAppointmentService _appointments;
    private readonly ICheckInService _checkIn;
    private readonly IClock _clock;

    public AgentController(IQueueService queue, IQueueQueryService queries, IBranchService branches,
        IAppointmentService appointments, ICheckInService checkIn, IClock clock)
    {
        _queue = queue;
        _queries = queries;
        _branches = branches;
        _appointments = appointments;
        _checkIn = checkIn;
        _clock = clock;
    }

    private async Task<AgentDashboardVm> BuildAsync()
    {
        var vm = new AgentDashboardVm();
        if (BranchId == null) return vm;

        var counters = await _branches.GetCountersAsync(Actor, BranchId.Value);
        vm.Counter = counters.FirstOrDefault(c => c.AssignedAgentId == UserId);
        vm.Queue = await _queries.GetBranchQueueAsync(BranchId.Value, _clock.Today);
        vm.Stats = await _queries.GetAgentStatsAsync(UserId, _clock.Today);

        if (vm.Counter != null)
        {
            var number = vm.Counter.CounterNumber.ToString();
            vm.Current = vm.Queue.FirstOrDefault(q => q.CounterNumber == number && q.Status is "Called" or "InService");
        }

        return vm;
    }

    public async Task<IActionResult> Dashboard() => View(await BuildAsync());

    /// <summary>Fetched by the page whenever SignalR reports a queue change.</summary>
    public async Task<IActionResult> QueuePartial() => PartialView("_AgentQueue", await BuildAsync());

    [HttpPost]
    public async Task<IActionResult> CallNext()
    {
        var result = await _queue.CallNextAsync(Actor);
        if (result.Success) FlashSuccess($"Calling {result.Data!.TicketNumber} - {result.Data.CustomerName}.");
        else FlashError(result.Error!);
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> CallTicket(int ticketId)
    {
        var result = await _queue.CallTicketAsync(Actor, ticketId);
        if (result.Success) FlashSuccess($"Calling {result.Data!.TicketNumber} - {result.Data.CustomerName}.");
        else FlashError(result.Error!);
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> Start(int ticketId)
    {
        Flash(await _queue.StartAsync(Actor, ticketId), "Service started.");
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> Complete(int ticketId, string? notes)
    {
        Flash(await _queue.CompleteAsync(Actor, ticketId, notes), "Service completed.");
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> NoShow(int ticketId)
    {
        Flash(await _queue.NoShowAsync(Actor, ticketId), "Customer marked as absent.");
        return RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> CheckIn(int appointmentId, string? returnTo)
    {
        var result = await _checkIn.CheckInByStaffAsync(Actor, appointmentId);
        if (result.Success) FlashSuccess(result.Data!.Message);
        else FlashError(result.Error!);
        return returnTo == "appointments" ? RedirectToAction(nameof(Appointments)) : RedirectToAction(nameof(Dashboard));
    }

    [HttpPost]
    public async Task<IActionResult> SetCounterStatus(int counterId, CounterStatus status)
    {
        Flash(await _branches.SetCounterStatusAsync(Actor, counterId, status), $"Counter is now {status}.");
        return RedirectToAction(nameof(Dashboard));
    }

    public async Task<IActionResult> Appointments(string? date)
    {
        var selected = ParseDateOrToday(date, _clock.Today);
        ViewBag.Date = selected.ToString("yyyy-MM-dd");
        var list = BranchId == null
            ? Array.Empty<AppointmentDto>()
            : await _appointments.GetBranchAppointmentsAsync(Actor, BranchId.Value, selected);
        return View(list);
    }

    public async Task<IActionResult> History() => View(await _queries.GetAgentHistoryAsync(UserId, 7));
}
