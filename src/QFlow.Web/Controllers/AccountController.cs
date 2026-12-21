using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using QFlow.Core.Constants;
using QFlow.Core.Entities;
using QFlow.Core.Interfaces;
using QFlow.Web.ViewModels;

namespace QFlow.Web.Controllers;

public class AccountController : QFlowController
{
    private readonly UserManager<ApplicationUser> _users;
    private readonly SignInManager<ApplicationUser> _signIn;
    private readonly IActivityLogService _log;
    private readonly IClock _clock;

    public AccountController(UserManager<ApplicationUser> users, SignInManager<ApplicationUser> signIn,
        IActivityLogService log, IClock clock)
    {
        _users = users;
        _signIn = signIn;
        _log = log;
        _clock = clock;
    }

    [HttpGet]
    public IActionResult Login(string? returnUrl = null)
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Dashboard", "Home");
        return View(new LoginVm { ReturnUrl = returnUrl });
    }

    [HttpPost]
    public async Task<IActionResult> Login(LoginVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var user = await _users.FindByEmailAsync(vm.Email.Trim());
        if (user == null)
        {
            ModelState.AddModelError(string.Empty, "Invalid email or password.");
            return View(vm);
        }

        if (!user.IsActive)
        {
            ModelState.AddModelError(string.Empty, "This account has been deactivated. Please contact support.");
            return View(vm);
        }

        var result = await _signIn.PasswordSignInAsync(user, vm.Password, vm.RememberMe, lockoutOnFailure: true);
        if (result.Succeeded)
        {
            await _log.LogAsync(user.Id, "Signed in", nameof(ApplicationUser), user.Id);
            return !string.IsNullOrEmpty(vm.ReturnUrl) && Url.IsLocalUrl(vm.ReturnUrl)
                ? LocalRedirect(vm.ReturnUrl)
                : RedirectToAction("Dashboard", "Home");
        }

        ModelState.AddModelError(string.Empty, result.IsLockedOut
            ? "Too many failed attempts. Please try again in a few minutes."
            : "Invalid email or password.");
        return View(vm);
    }

    [HttpGet]
    public IActionResult Register()
    {
        if (User.Identity?.IsAuthenticated == true) return RedirectToAction("Dashboard", "Home");
        return View(new RegisterVm());
    }

    [HttpPost]
    public async Task<IActionResult> Register(RegisterVm vm)
    {
        if (!ModelState.IsValid) return View(vm);

        var user = new ApplicationUser
        {
            UserName = vm.Email.Trim(),
            Email = vm.Email.Trim(),
            FirstName = vm.FirstName.Trim(),
            LastName = vm.LastName.Trim(),
            PhoneNumber = string.IsNullOrWhiteSpace(vm.PhoneNumber) ? null : vm.PhoneNumber.Trim(),
            EmailConfirmed = true, // email verification is a future enhancement
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };

        var result = await _users.CreateAsync(user, vm.Password);
        if (!result.Succeeded)
        {
            foreach (var error in result.Errors) ModelState.AddModelError(string.Empty, error.Description);
            return View(vm);
        }

        await _users.AddToRoleAsync(user, Roles.Customer);
        await _log.LogAsync(user.Id, "Registered", nameof(ApplicationUser), user.Id);
        await _signIn.SignInAsync(user, isPersistent: false);
        FlashSuccess("Welcome to QFlow! Your account is ready.");
        return RedirectToAction("Dashboard", "Home");
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Logout()
    {
        await _signIn.SignOutAsync();
        return RedirectToAction("Index", "Home");
    }

    public IActionResult AccessDenied() => View();

    [HttpGet, Authorize]
    public async Task<IActionResult> Profile()
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));
        return View(new ProfileVm { FirstName = user.FirstName, LastName = user.LastName, PhoneNumber = user.PhoneNumber, Email = user.Email ?? "" });
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> Profile(ProfileVm vm)
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));
        vm.Email = user.Email ?? "";
        if (!ModelState.IsValid) return View(vm);

        user.FirstName = vm.FirstName.Trim();
        user.LastName = vm.LastName.Trim();
        user.PhoneNumber = string.IsNullOrWhiteSpace(vm.PhoneNumber) ? null : vm.PhoneNumber.Trim();
        var result = await _users.UpdateAsync(user);
        if (!result.Succeeded)
        {
            foreach (var e in result.Errors) ModelState.AddModelError(string.Empty, e.Description);
            return View(vm);
        }

        await _signIn.RefreshSignInAsync(user);
        FlashSuccess("Your profile was updated.");
        return RedirectToAction(nameof(Profile));
    }

    [HttpPost, Authorize]
    public async Task<IActionResult> ChangePassword(ChangePasswordVm vm)
    {
        var user = await _users.GetUserAsync(User);
        if (user == null) return RedirectToAction(nameof(Login));

        if (!ModelState.IsValid)
        {
            FlashError("Your new password did not meet the requirements, or the confirmation did not match.");
            return RedirectToAction(nameof(Profile));
        }

        var result = await _users.ChangePasswordAsync(user, vm.CurrentPassword, vm.NewPassword);
        if (!result.Succeeded)
        {
            FlashError(string.Join(" ", result.Errors.Select(e => e.Description)));
            return RedirectToAction(nameof(Profile));
        }

        await _signIn.RefreshSignInAsync(user);
        FlashSuccess("Your password was changed.");
        return RedirectToAction(nameof(Profile));
    }
}
