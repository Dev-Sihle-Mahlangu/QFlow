using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

[Authorize(Roles = Roles.Admin)]
public class AdminController : QFlowController
{
    private readonly IAdminService _admin;
    private readonly IAnalyticsService _analytics;
    private readonly IBranchService _branches;
    private readonly IClock _clock;

    public AdminController(IAdminService admin, IAnalyticsService analytics, IBranchService branches, IClock clock)
    {
        _admin = admin;
        _analytics = analytics;
        _branches = branches;
        _clock = clock;
    }

    // ---------- System dashboard ----------

    public async Task<IActionResult> Dashboard(int? branchId, int? serviceId, string? from, string? to)
    {
        var today = _clock.Today;
        var f = ParseDateOrToday(from, today.AddDays(-13));
        var t = ParseDateOrToday(to, today);

        return View(new AnalyticsVm
        {
            IsAdmin = true,
            BranchId = branchId,
            ServiceId = serviceId,
            From = f.ToString("yyyy-MM-dd"),
            To = t.ToString("yyyy-MM-dd"),
            Branches = await _admin.GetAllBranchesAsync(),
            Services = await _admin.GetServicesAsync(),
            Data = await _analytics.GetDashboardAsync(Actor, new AnalyticsFilter { BranchId = branchId, ServiceId = serviceId, From = f, To = t })
        });
    }

    // ---------- Organisations ----------

    public async Task<IActionResult> Organisations() => View(await _admin.GetOrganisationsAsync());

    [HttpGet]
    public async Task<IActionResult> OrganisationEdit(int? id)
    {
        if (id == null) return View(new Organisation());
        var org = await _admin.GetOrganisationAsync(id.Value);
        return org == null ? NotFound() : View(org);
    }

    [HttpPost]
    public async Task<IActionResult> OrganisationEdit(Organisation org)
    {
        var result = await _admin.SaveOrganisationAsync(UserId, org);
        if (result.Success)
        {
            FlashSuccess("Organisation saved.");
            return RedirectToAction(nameof(Organisations));
        }

        ModelState.AddModelError(string.Empty, result.Error!);
        return View(org);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleOrganisation(int id)
    {
        Flash(await _admin.ToggleOrganisationAsync(UserId, id), "Organisation status updated.");
        return RedirectToAction(nameof(Organisations));
    }

    // ---------- Branches ----------

    public async Task<IActionResult> Branches() => View(await _admin.GetAllBranchesAsync());

    [HttpGet]
    public async Task<IActionResult> BranchEdit(int? id)
    {
        ViewBag.Organisations = await _admin.GetOrganisationsAsync();
        if (id == null) return View(new Branch());
        var branch = (await _admin.GetAllBranchesAsync()).FirstOrDefault(b => b.BranchId == id);
        return branch == null ? NotFound() : View(branch);
    }

    [HttpPost]
    public async Task<IActionResult> BranchEdit(Branch branch)
    {
        // Navigation properties are not posted; clear them so validation only covers the form fields.
        ModelState.Remove(nameof(Branch.Organisation));
        var result = await _admin.SaveBranchAsync(UserId, branch);
        if (result.Success)
        {
            FlashSuccess("Branch saved.");
            return RedirectToAction(nameof(Branches));
        }

        ModelState.AddModelError(string.Empty, result.Error!);
        ViewBag.Organisations = await _admin.GetOrganisationsAsync();
        return View(branch);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleBranch(int id)
    {
        Flash(await _admin.ToggleBranchAsync(UserId, id), "Branch status updated.");
        return RedirectToAction(nameof(Branches));
    }

    // ---------- Services ----------

    public async Task<IActionResult> Services() => View(await _admin.GetServicesAsync());

    [HttpGet]
    public async Task<IActionResult> ServiceEdit(int? id)
    {
        if (id == null) return View(new Service());
        var service = await _admin.GetServiceAsync(id.Value);
        return service == null ? NotFound() : View(service);
    }

    [HttpPost]
    public async Task<IActionResult> ServiceEdit(Service service)
    {
        var result = await _admin.SaveServiceAsync(UserId, service);
        if (result.Success)
        {
            FlashSuccess("Service saved.");
            return RedirectToAction(nameof(Services));
        }

        ModelState.AddModelError(string.Empty, result.Error!);
        return View(service);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleService(int id)
    {
        Flash(await _admin.ToggleServiceAsync(UserId, id), "Service status updated.");
        return RedirectToAction(nameof(Services));
    }

    // ---------- Users and roles ----------

    public async Task<IActionResult> Users(string? role, string? search)
    {
        ViewBag.Role = role;
        ViewBag.Search = search;
        return View(await _admin.GetUsersAsync(role, search));
    }

    [HttpGet]
    public async Task<IActionResult> UserCreate()
    {
        ViewBag.Branches = await _admin.GetAllBranchesAsync();
        return View(new StaffCreateVm { Role = Roles.Agent });
    }

    [HttpPost]
    public async Task<IActionResult> UserCreate(StaffCreateVm vm)
    {
        if (ModelState.IsValid)
        {
            var result = await _admin.CreateStaffAsync(UserId, vm.Email, vm.FirstName, vm.LastName, vm.Password, vm.Role, vm.BranchId);
            if (result.Success)
            {
                FlashSuccess("Staff account created.");
                return RedirectToAction(nameof(Users));
            }

            ModelState.AddModelError(string.Empty, result.Error!);
        }

        ViewBag.Branches = await _admin.GetAllBranchesAsync();
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> UserEdit(string id)
    {
        var entry = (await _admin.GetUsersAsync(null, null)).FirstOrDefault(u => u.User.Id == id);
        if (entry.User == null) return NotFound();

        ViewBag.Branches = await _admin.GetAllBranchesAsync();
        return View(new UserEditVm { UserId = id, Email = entry.User.Email ?? "", FullName = entry.User.FullName, Role = entry.Role, BranchId = entry.User.BranchId });
    }

    [HttpPost]
    public async Task<IActionResult> UserEdit(UserEditVm vm)
    {
        var result = await _admin.UpdateUserAsync(UserId, vm.UserId, vm.Role, vm.BranchId);
        if (result.Success)
        {
            FlashSuccess("User updated.");
            return RedirectToAction(nameof(Users));
        }

        ModelState.AddModelError(string.Empty, result.Error!);
        ViewBag.Branches = await _admin.GetAllBranchesAsync();
        return View(vm);
    }

    [HttpPost]
    public async Task<IActionResult> ToggleUser(string id)
    {
        Flash(await _admin.ToggleUserAsync(UserId, id), "User status updated.");
        return RedirectToAction(nameof(Users));
    }

    // ---------- Settings and logs ----------

    public async Task<IActionResult> Settings() => View(await _admin.GetSettingsAsync());

    [HttpPost]
    public async Task<IActionResult> Settings(string key, string value)
    {
        Flash(await _admin.SaveSettingAsync(UserId, key, value), "Setting saved.");
        return RedirectToAction(nameof(Settings));
    }

    public async Task<IActionResult> Logs(string? search)
    {
        ViewBag.Search = search;
        return View(await _admin.GetLogsAsync(200, search));
    }
}
