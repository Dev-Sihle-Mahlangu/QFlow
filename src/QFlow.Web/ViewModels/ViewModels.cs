using System.ComponentModel.DataAnnotations;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Interfaces;

namespace QFlow.Web.ViewModels;

public class LoginVm
{
    [Required, EmailAddress]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    [Display(Name = "Remember me")]
    public bool RememberMe { get; set; }

    public string? ReturnUrl { get; set; }
}

public class RegisterVm
{
    [Required, StringLength(50), Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(50), Display(Name = "Last name")]
    public string LastName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Phone, StringLength(20), Display(Name = "Mobile number (optional)")]
    public string? PhoneNumber { get; set; }

    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 8)]
    public string Password { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(Password)), Display(Name = "Confirm password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class ProfileVm
{
    [Required, StringLength(50), Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(50), Display(Name = "Last name")]
    public string LastName { get; set; } = string.Empty;

    [Phone, StringLength(20), Display(Name = "Mobile number")]
    public string? PhoneNumber { get; set; }

    public string Email { get; set; } = string.Empty;
}

public class ChangePasswordVm
{
    [Required, DataType(DataType.Password), Display(Name = "Current password")]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 8), Display(Name = "New password")]
    public string NewPassword { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), Compare(nameof(NewPassword)), Display(Name = "Confirm new password")]
    public string ConfirmPassword { get; set; } = string.Empty;
}

public class BookingReviewVm
{
    public int BranchId { get; set; }
    public int ServiceId { get; set; }
    public string Date { get; set; } = string.Empty;
    public string Time { get; set; } = string.Empty;
    public string BranchName { get; set; } = string.Empty;
    public string OrganisationName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public int DurationMinutes { get; set; }
}

public class RescheduleVm
{
    public AppointmentDto Appointment { get; set; } = new();
}

public class CustomerDashboardVm
{
    public IReadOnlyList<AppointmentDto> Upcoming { get; set; } = Array.Empty<AppointmentDto>();
    public AppointmentDto? TodayActive { get; set; }
    public int UnreadNotifications { get; set; }
    public int CompletedCount { get; set; }
}

public class AgentDashboardVm
{
    public ServiceCounter? Counter { get; set; }
    public QueueItemDto? Current { get; set; }
    public AgentStatsDto Stats { get; set; } = new();
    public List<QueueItemDto> Queue { get; set; } = new();
}

public class ManagerDashboardVm
{
    public int BranchId { get; set; }
    public string BranchName { get; set; } = string.Empty;
    public DashboardDto Kpis { get; set; } = new();
    public List<QueueItemDto> Queue { get; set; } = new();
    public List<EmployeeWorkload> Workloads { get; set; } = new();
}

public class AnalyticsVm
{
    public bool IsAdmin { get; set; }
    public int? BranchId { get; set; }
    public int? ServiceId { get; set; }
    public string From { get; set; } = string.Empty;
    public string To { get; set; } = string.Empty;
    public List<Branch> Branches { get; set; } = new();
    public List<Service> Services { get; set; } = new();
    public DashboardDto Data { get; set; } = new();
}

public class CounterEditVm
{
    public int? CounterId { get; set; }
    public int BranchId { get; set; }

    [Range(1, 99), Display(Name = "Counter number")]
    public int CounterNumber { get; set; }

    [Display(Name = "Assigned agent")]
    public string? AgentId { get; set; }

    public List<int> ServiceIds { get; set; } = new();
    public List<ApplicationUser> Agents { get; set; } = new();
    public List<BranchServiceRow> Services { get; set; } = new();
}

public class HoursVm
{
    public int BranchId { get; set; }
    public List<BranchOperatingHours> Hours { get; set; } = new();
    public BranchSettings Settings { get; set; } = new();
    public List<BranchClosure> Closures { get; set; } = new();
}

public class HourRowInput
{
    public DayOfWeek DayOfWeek { get; set; }
    public bool IsClosed { get; set; }
    public string Opening { get; set; } = "08:00";
    public string Closing { get; set; } = "16:00";
}

public class StaffCreateVm
{
    [Required, StringLength(50), Display(Name = "First name")]
    public string FirstName { get; set; } = string.Empty;

    [Required, StringLength(50), Display(Name = "Last name")]
    public string LastName { get; set; } = string.Empty;

    [Required, EmailAddress, StringLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, DataType(DataType.Password), StringLength(100, MinimumLength = 8), Display(Name = "Temporary password")]
    public string Password { get; set; } = string.Empty;

    [Required]
    public string Role { get; set; } = string.Empty;

    [Display(Name = "Branch")]
    public int? BranchId { get; set; }
}

public class UserEditVm
{
    public string UserId { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;

    [Required]
    public string Role { get; set; } = string.Empty;

    public int? BranchId { get; set; }
}

public class SimpleErrorVm
{
    public int Code { get; set; }
    public string Title { get; set; } = "Something went wrong";
    public string Message { get; set; } = "Please try again.";
}
