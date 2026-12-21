using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

/// <summary>Branch management. Managers are locked to their own branch; administrators pick a branch with ?branchId=.</summary>
[Authorize(Roles = Roles.ManagerOrAdmin)]
public class ManagerController : QFlowController
{
    private readonly IBranchService _branches;
    private readonly IAnalyticsService _analytics;
    private readonly IQueueQueryService _queries;
    private readonly IAppointmentService _appointments;
    private readonly ICheckInService _checkIn;
    private readonly IQueueService _queue;
    private readonly IAdminService _admin;
    private readonly IClock _clock;

    public ManagerController(IBranchService branches, IAnalyticsService analytics, IQueueQueryService queries,
        IAppointmentService appointments, ICheckInService checkIn, IQueueService queue, IAdminService admin, IClock clock)
    {
        _branches = branches;
        _analytics = analytics;
        _queries = queries;
        _appointments = appointments;
        _checkIn = checkIn;
        _queue = queue;
        _admin = admin;
        _clock = clock;
    }

    private int? Resolve(int? requested) => User.IsInRole(Roles.Admin) ? requested : BranchId;

    private IActionResult NeedBranch()
    {
        FlashError("Please choose a branch first.");
        return RedirectToAction("Branches", "Admin");
    }

    private async Task<string> BranchNameAsync(int branchId) =>
        (await _branches.GetBranchAsync(Actor, branchId))?.BranchName ?? "Branch";

    private void SetBranch(int branchId) => ViewBag.BranchId = branchId;

    // ---------- Dashboard ----------

    public async Task<IActionResult> Dashboard(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);
        return View(await BuildDashboardAsync(id.Value));
    }

    public async Task<IActionResult> QueuePartial(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NotFound();
        SetBranch(id.Value);
        return PartialView("_ManagerQueue", await BuildDashboardAsync(id.Value));
    }

    private async Task<ManagerDashboardVm> BuildDashboardAsync(int branchId)
    {
        var today = _clock.Today;
        return new ManagerDashboardVm
        {
            BranchId = branchId,
            BranchName = await BranchNameAsync(branchId),
            Kpis = await _analytics.GetDashboardAsync(Actor, new AnalyticsFilter { BranchId = branchId, From = today, To = today }),
            Queue = await _queries.GetBranchQueueAsync(branchId, today),
            Workloads = await _branches.GetWorkloadsAsync(Actor, branchId, today)
        };
    }

    // ---------- Analytics and reports ----------

    public async Task<IActionResult> Analytics(int? branchId, int? serviceId, string? from, string? to)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);

        var today = _clock.Today;
        var f = ParseDateOrToday(from, today.AddDays(-13));
        var t = ParseDateOrToday(to, today);

        return View(new AnalyticsVm
        {
            IsAdmin = false,
            BranchId = id,
            ServiceId = serviceId,
            From = f.ToString("yyyy-MM-dd"),
            To = t.ToString("yyyy-MM-dd"),
            Services = await _admin.GetServicesAsync(),
            Data = await _analytics.GetDashboardAsync(Actor, new AnalyticsFilter { BranchId = id, ServiceId = serviceId, From = f, To = t })
        });
    }

    public async Task<IActionResult> ExportCsv(int? branchId, int? serviceId, string? from, string? to)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();

        var today = _clock.Today;
        var csv = await _analytics.ExportCsvAsync(Actor, new AnalyticsFilter
        {
            BranchId = id,
            ServiceId = serviceId,
            From = ParseDateOrToday(from, today.AddDays(-13)),
            To = ParseDateOrToday(to, today)
        });

        var bytes = new UTF8Encoding(true).GetPreamble().Concat(Encoding.UTF8.GetBytes(csv)).ToArray();
        return File(bytes, "text/csv", $"qflow-report-{today:yyyyMMdd}.csv");
    }

    // ---------- Appointments ----------

    public async Task<IActionResult> Appointments(int? branchId, string? date)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);
        var selected = ParseDateOrToday(date, _clock.Today);
        ViewBag.Date = selected.ToString("yyyy-MM-dd");
        return View(await _appointments.GetBranchAppointmentsAsync(Actor, id.Value, selected));
    }

    [HttpPost]
    public async Task<IActionResult> CheckInCustomer(int appointmentId, int? branchId)
    {
        var result = await _checkIn.CheckInByStaffAsync(Actor, appointmentId);
        if (result.Success) FlashSuccess(result.Data!.Message); else FlashError(result.Error!);
        return RedirectToAction(nameof(Appointments), new { branchId });
    }

    [HttpPost]
    public async Task<IActionResult> CancelAppointment(int appointmentId, int? branchId)
    {
        Flash(await _appointments.CancelByStaffAsync(Actor, appointmentId), "Appointment cancelled and the customer was notified.");
        return RedirectToAction(nameof(Appointments), new { branchId });
    }

    [HttpPost]
    public async Task<IActionResult> MarkNoShow(int ticketId, int? branchId)
    {
        Flash(await _queue.NoShowAsync(Actor, ticketId), "Customer marked as a no-show.");
        return RedirectToAction(nameof(Dashboard), new { branchId });
    }

    // ---------- Services ----------

    public async Task<IActionResult> Services(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);
        return View(await _branches.GetBranchServicesAsync(Actor, id.Value));
    }

    [HttpPost]
    public async Task<IActionResult> SaveService(int branchId, int serviceId, int durationMinutes, int dailyCapacity, bool isActive)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        Flash(await _branches.SaveBranchServiceAsync(Actor, id.Value, serviceId, durationMinutes, dailyCapacity, isActive), "Service settings saved.");
        return RedirectToAction(nameof(Services), new { branchId = id });
    }

    // ---------- Counters ----------

    public async Task<IActionResult> Counters(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);
        return View(await _branches.GetCountersAsync(Actor, id.Value));
    }

    [HttpGet]
    public async Task<IActionResult> CounterEdit(int? branchId, int? counterId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);

        var vm = new CounterEditVm { BranchId = id.Value, CounterId = counterId };
        if (counterId.HasValue)
        {
            var counter = await _branches.GetCounterAsync(Actor, counterId.Value);
            if (counter == null) return NotFound();
            vm.CounterNumber = counter.CounterNumber;
            vm.AgentId = counter.AssignedAgentId;
            vm.ServiceIds = counter.Services.Select(s => s.ServiceId).ToList();
        }
        else
        {
            var existing = await _branches.GetCountersAsync(Actor, id.Value);
            vm.CounterNumber = (existing.Count == 0 ? 0 : existing.Max(c => c.CounterNumber)) + 1;
        }

        await FillCounterListsAsync(vm);
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> CounterEdit(CounterEditVm vm)
    {
        var id = Resolve(vm.BranchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);

        var result = await _branches.SaveCounterAsync(Actor, id.Value, vm.CounterId, vm.CounterNumber, vm.AgentId, vm.ServiceIds ?? new List<int>());
        if (result.Success)
        {
            FlashSuccess("Counter saved.");
            return RedirectToAction(nameof(Counters), new { branchId = id });
        }

        ModelState.AddModelError(string.Empty, result.Error!);
        vm.BranchId = id.Value;
        await FillCounterListsAsync(vm);
        return View(vm);
    }

    private async Task FillCounterListsAsync(CounterEditVm vm)
    {
        var employees = await _branches.GetEmployeesAsync(Actor, vm.BranchId);
        vm.Agents = employees.Where(e => e.IsActive).ToList();
        vm.Services = (await _branches.GetBranchServicesAsync(Actor, vm.BranchId)).Where(s => s.IsOffered && s.IsActive).ToList();
    }

    [HttpPost]
    public async Task<IActionResult> CounterStatus(int counterId, CounterStatus status, int? branchId)
    {
        Flash(await _branches.SetCounterStatusAsync(Actor, counterId, status), $"Counter is now {status}.");
        return RedirectToAction(nameof(Counters), new { branchId });
    }

    // ---------- Hours, settings and closures ----------

    public async Task<IActionResult> Hours(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);

        return View(new HoursVm
        {
            BranchId = id.Value,
            Hours = await _branches.GetHoursAsync(Actor, id.Value),
            Settings = await _branches.GetSettingsAsync(Actor, id.Value),
            Closures = await _branches.GetClosuresAsync(Actor, id.Value)
        });
    }

    [HttpPost]
    public async Task<IActionResult> Hours(int branchId, List<HourRowInput> rows, BranchSettings settings)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();

        var hours = new List<BranchOperatingHours>();
        foreach (var r in rows)
        {
            if (!TimeOnly.TryParseExact(r.Opening, "HH:mm", out var open) || !TimeOnly.TryParseExact(r.Closing, "HH:mm", out var close))
            {
                FlashError($"{r.DayOfWeek}: please enter times as HH:mm.");
                return RedirectToAction(nameof(Hours), new { branchId = id });
            }

            hours.Add(new BranchOperatingHours { DayOfWeek = r.DayOfWeek, IsClosed = r.IsClosed, OpeningTime = open, ClosingTime = close });
        }

        Flash(await _branches.SaveHoursAsync(Actor, id.Value, hours, settings), "Operating hours and booking rules saved.");
        return RedirectToAction(nameof(Hours), new { branchId = id });
    }

    [HttpPost]
    public async Task<IActionResult> AddClosure(int branchId, string start, string end, string reason)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();

        if (!DateTime.TryParse(start, out var s) || !DateTime.TryParse(end, out var e))
        {
            FlashError("Please enter valid start and end date/times.");
        }
        else
        {
            Flash(await _branches.AddClosureAsync(Actor, id.Value, s, e, reason), "Closure added. Affected customers were notified.");
        }

        return RedirectToAction(nameof(Hours), new { branchId = id });
    }

    [HttpPost]
    public async Task<IActionResult> RemoveClosure(int closureId, int? branchId)
    {
        Flash(await _branches.RemoveClosureAsync(Actor, closureId), "Closure removed.");
        return RedirectToAction(nameof(Hours), new { branchId });
    }

    // ---------- Employees ----------

    public async Task<IActionResult> Employees(int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();
        SetBranch(id.Value);
        return View(await _branches.GetEmployeesAsync(Actor, id.Value));
    }

    [HttpPost]
    public async Task<IActionResult> CreateAgent(StaffCreateVm vm, int? branchId)
    {
        var id = Resolve(branchId ?? vm.BranchId);
        if (id == null) return NeedBranch();

        // Managers can only create service agents for their own branch.
        var result = await _admin.CreateStaffAsync(UserId, vm.Email, vm.FirstName, vm.LastName, vm.Password, Roles.Agent, id);
        Flash(result, "Service agent account created.");
        return RedirectToAction(nameof(Employees), new { branchId = id });
    }

    [HttpPost]
    public async Task<IActionResult> ToggleEmployee(string userId, int? branchId)
    {
        var id = Resolve(branchId);
        if (id == null) return NeedBranch();

        var employees = await _branches.GetEmployeesAsync(Actor, id.Value);
        if (employees.All(e => e.Id != userId))
        {
            FlashError("Employee not found at this branch.");
        }
        else
        {
            Flash(await _admin.ToggleUserAsync(UserId, userId), "Employee status updated.");
        }

        return RedirectToAction(nameof(Employees), new { branchId = id });
    }
}
