using Microsoft.AspNetCore.Mvc;
using QFlow.Core.DTOs;
using QFlow.Web.Services;

namespace QFlow.Web.Controllers;

public abstract class QFlowController : Controller
{
    protected string UserId => User.GetUserId();
    protected int? BranchId => User.GetBranchId();
    protected ActingUser Actor => User.ToActor();

    protected void Flash(ServiceResult result, string successMessage)
    {
        if (result.Success) TempData["Success"] = successMessage;
        else TempData["Error"] = result.Error ?? "Something went wrong. Please try again.";
    }

    protected void FlashError(string message) => TempData["Error"] = message;
    protected void FlashSuccess(string message) => TempData["Success"] = message;

    protected static DateOnly ParseDateOrToday(string? value, DateOnly today) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", out var d) ? d : today;
}
