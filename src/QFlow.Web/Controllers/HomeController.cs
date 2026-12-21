using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

public class HomeController : QFlowController
{
    private readonly ICatalogueService _catalogue;

    public HomeController(ICatalogueService catalogue) => _catalogue = catalogue;

    public IActionResult Index() => View();

    public IActionResult About() => View();

    public async Task<IActionResult> Branches() => View(await _catalogue.GetBranchesAsync());

    [Authorize]
    public IActionResult Dashboard()
    {
        if (User.IsInRole(Roles.Admin)) return RedirectToAction("Dashboard", "Admin");
        if (User.IsInRole(Roles.Manager)) return RedirectToAction("Dashboard", "Manager");
        if (User.IsInRole(Roles.Agent)) return RedirectToAction("Dashboard", "Agent");
        return RedirectToAction("Dashboard", "Customer");
    }

    [Route("Home/HttpStatus")]
    public IActionResult HttpStatus(int code)
    {
        var model = code switch
        {
            404 => new SimpleErrorVm { Code = 404, Title = "Page not found", Message = "We could not find the page you were looking for." },
            403 => new SimpleErrorVm { Code = 403, Title = "Access denied", Message = "You do not have permission to view this page." },
            _ => new SimpleErrorVm { Code = code, Title = "Something went wrong", Message = "Please try again in a moment." }
        };
        Response.StatusCode = code;
        return View("Error", model);
    }

    [Route("Home/Error")]
    public IActionResult Error() =>
        View(new SimpleErrorVm { Code = 500, Title = "Something went wrong", Message = "An unexpected error occurred. We have logged it. Please try again." });
}
