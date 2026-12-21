using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

[Authorize(Roles = Roles.Customer)]
public class CustomerController : QFlowController
{
    private readonly IAppointmentService _appointments;
    private readonly INotificationService _notifications;
    private readonly IClock _clock;

    public CustomerController(IAppointmentService appointments, INotificationService notifications, IClock clock)
    {
        _appointments = appointments;
        _notifications = notifications;
        _clock = clock;
    }

    public async Task<IActionResult> Dashboard()
    {
        var upcoming = await _appointments.GetCustomerAppointmentsAsync(UserId, upcomingOnly: true);
        var history = await _appointments.GetCustomerAppointmentsAsync(UserId, upcomingOnly: false);
        var today = _clock.Today.ToString("yyyy-MM-dd");

        return View(new CustomerDashboardVm
        {
            Upcoming = upcoming,
            TodayActive = upcoming.FirstOrDefault(a => a.Date == today && a.TicketId != null),
            UnreadNotifications = await _notifications.UnreadCountAsync(UserId),
            CompletedCount = history.Count(a => a.Status == "Completed")
        });
    }
}

[Authorize(Roles = Roles.Customer)]
public class BookingController : QFlowController
{
    private readonly ICatalogueService _catalogue;
    private readonly IAppointmentService _appointments;

    public BookingController(ICatalogueService catalogue, IAppointmentService appointments)
    {
        _catalogue = catalogue;
        _appointments = appointments;
    }

    /// <summary>Steps 1-3: organisation, branch and service.</summary>
    public async Task<IActionResult> Index(int? branchId = null) =>
        View(new BookingStartPage { Branches = await _catalogue.GetBranchesAsync(), PreselectedBranchId = branchId });

    /// <summary>Steps 4-5: date and time (loaded live from the availability API).</summary>
    public async Task<IActionResult> Schedule(int branchId, int serviceId)
    {
        var branch = await _catalogue.GetBranchAsync(branchId);
        var service = branch?.Services.FirstOrDefault(s => s.ServiceId == serviceId);
        if (branch == null || service == null)
        {
            FlashError("Please choose a branch and service.");
            return RedirectToAction(nameof(Index));
        }

        return View(new BookingReviewVm
        {
            BranchId = branchId,
            ServiceId = serviceId,
            BranchName = branch.BranchName,
            OrganisationName = branch.OrganisationName,
            ServiceName = service.ServiceName,
            DurationMinutes = service.DurationMinutes
        });
    }

    /// <summary>Step 6: review.</summary>
    [HttpPost]
    public async Task<IActionResult> Review(int branchId, int serviceId, string date, string time)
    {
        var branch = await _catalogue.GetBranchAsync(branchId);
        var service = branch?.Services.FirstOrDefault(s => s.ServiceId == serviceId);
        if (branch == null || service == null || !DateParsing.TryParse(date, time, out var d, out var t))
        {
            FlashError("Please choose a valid date and time.");
            return RedirectToAction(nameof(Index));
        }

        var slots = await _appointments.GetAvailableSlotsAsync(branchId, serviceId, d);
        if (slots.All(s => s.Time != t.ToString("HH:mm")))
        {
            FlashError("That time slot is no longer available. Please choose another.");
            return RedirectToAction(nameof(Schedule), new { branchId, serviceId });
        }

        return View(new BookingReviewVm
        {
            BranchId = branchId,
            ServiceId = serviceId,
            Date = date,
            Time = time,
            BranchName = branch.BranchName,
            OrganisationName = branch.OrganisationName,
            ServiceName = service.ServiceName,
            DurationMinutes = service.DurationMinutes
        });
    }

    /// <summary>Step 7: confirm.</summary>
    [HttpPost]
    public async Task<IActionResult> Confirm(BookingRequest request)
    {
        var result = await _appointments.BookAsync(UserId, request);
        if (!result.Success)
        {
            FlashError(result.Error!);
            return RedirectToAction(nameof(Schedule), new { branchId = request.BranchId, serviceId = request.ServiceId });
        }

        return RedirectToAction(nameof(Confirmation), new { id = result.Data!.AppointmentId });
    }

    public async Task<IActionResult> Confirmation(int id)
    {
        var appointment = await _appointments.GetForCustomerAsync(UserId, id);
        return appointment == null ? NotFound() : View(appointment);
    }
}

public class BookingStartPage
{
    public List<CatalogueBranchDto> Branches { get; set; } = new();
    public int? PreselectedBranchId { get; set; }
}

[Authorize(Roles = Roles.Customer)]
public class AppointmentsController : QFlowController
{
    private readonly IAppointmentService _appointments;
    private readonly ICheckInService _checkIn;

    public AppointmentsController(IAppointmentService appointments, ICheckInService checkIn)
    {
        _appointments = appointments;
        _checkIn = checkIn;
    }

    public async Task<IActionResult> Details(int id)
    {
        var appointment = await _appointments.GetForCustomerAsync(UserId, id);
        return appointment == null ? NotFound() : View(appointment);
    }

    public async Task<IActionResult> History() =>
        View(await _appointments.GetCustomerAppointmentsAsync(UserId, upcomingOnly: false));

    [HttpPost]
    public async Task<IActionResult> Cancel(int id)
    {
        var result = await _appointments.CancelAsync(UserId, id);
        Flash(result, "Your appointment was cancelled.");
        return RedirectToAction(result.Success ? nameof(History) : nameof(Details), new { id });
    }

    [HttpPost]
    public async Task<IActionResult> CheckIn(int id)
    {
        var result = await _checkIn.CheckInCustomerAsync(UserId, id);
        if (result.Success) FlashSuccess(result.Data!.Message);
        else FlashError(result.Error!);
        return RedirectToAction(nameof(Details), new { id });
    }

    [HttpGet]
    public async Task<IActionResult> Reschedule(int id)
    {
        var appointment = await _appointments.GetForCustomerAsync(UserId, id);
        if (appointment == null) return NotFound();
        if (!appointment.CanReschedule)
        {
            FlashError("This appointment can no longer be rescheduled.");
            return RedirectToAction(nameof(Details), new { id });
        }

        return View(new RescheduleVm { Appointment = appointment });
    }

    [HttpPost]
    public async Task<IActionResult> Reschedule(int id, RescheduleRequest request)
    {
        var result = await _appointments.RescheduleAsync(UserId, id, request);
        if (!result.Success)
        {
            FlashError(result.Error!);
            return RedirectToAction(nameof(Reschedule), new { id });
        }

        FlashSuccess("Your appointment was rescheduled.");
        return RedirectToAction(nameof(Details), new { id });
    }
}

[Authorize]
public class NotificationsController : QFlowController
{
    private readonly INotificationService _notifications;

    public NotificationsController(INotificationService notifications) => _notifications = notifications;

    public async Task<IActionResult> Index() => View(await _notifications.GetAsync(UserId, 100));

    [HttpPost]
    public async Task<IActionResult> MarkAllRead()
    {
        await _notifications.MarkAllReadAsync(UserId);
        return RedirectToAction(nameof(Index));
    }
}

/// <summary>Public pages for branch screens: the TV display and the check-in kiosk.</summary>
public class DisplayController : QFlowController
{
    private readonly IQueueQueryService _queries;
    private readonly ICheckInService _checkIn;
    private readonly ICatalogueService _catalogue;

    public DisplayController(IQueueQueryService queries, ICheckInService checkIn, ICatalogueService catalogue)
    {
        _queries = queries;
        _checkIn = checkIn;
        _catalogue = catalogue;
    }

    /// <summary>Lists branches so staff can open the right screen.</summary>
    public async Task<IActionResult> Index() => View(await _catalogue.GetBranchesAsync());

    [Route("Display/Board/{branchId:int}")]
    public async Task<IActionResult> Board(int branchId)
    {
        var snapshot = await _queries.GetDisplayAsync(branchId);
        return snapshot == null ? NotFound() : View(snapshot);
    }

    [HttpGet, Route("Display/Kiosk/{branchId:int}")]
    public async Task<IActionResult> Kiosk(int branchId)
    {
        var branch = await _catalogue.GetBranchAsync(branchId);
        return branch == null ? NotFound() : View(branch);
    }

    [HttpPost, Route("Display/Kiosk/{branchId:int}")]
    public async Task<IActionResult> Kiosk(int branchId, string reference)
    {
        var branch = await _catalogue.GetBranchAsync(branchId);
        if (branch == null) return NotFound();

        var result = await _checkIn.CheckInAtKioskAsync(branchId, reference);
        ViewBag.Success = result.Success;
        ViewBag.Message = result.Success ? result.Data!.Message : result.Error;
        return View(branch);
    }
}
