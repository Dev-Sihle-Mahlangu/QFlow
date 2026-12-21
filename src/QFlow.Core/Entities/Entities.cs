using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.AspNetCore.Identity;
using QFlow.Core.Enums;

namespace QFlow.Core.Entities;

public class ApplicationUser : IdentityUser
{
    [Required, MaxLength(50)]
    public string FirstName { get; set; } = string.Empty;

    [Required, MaxLength(50)]
    public string LastName { get; set; } = string.Empty;

    /// <summary>Only set for staff (agents and managers).</summary>
    public int? BranchId { get; set; }
    public Branch? Branch { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [NotMapped]
    public string FullName => $"{FirstName} {LastName}".Trim();
}

public class Organisation
{
    public int OrganisationId { get; set; }

    [Required, MaxLength(150)]
    public string OrganisationName { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public List<Branch> Branches { get; set; } = new();
}

public class Branch
{
    public int BranchId { get; set; }
    public int OrganisationId { get; set; }
    public Organisation Organisation { get; set; } = null!;

    [Required, MaxLength(150)]
    public string BranchName { get; set; } = string.Empty;

    [Required, MaxLength(250)]
    public string Address { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string City { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string Province { get; set; } = string.Empty;

    public bool IsActive { get; set; } = true;

    public BranchSettings? Settings { get; set; }
    public List<BranchOperatingHours> OperatingHours { get; set; } = new();
    public List<BranchClosure> Closures { get; set; } = new();
    public List<BranchService> BranchServices { get; set; } = new();
    public List<ServiceCounter> Counters { get; set; } = new();
    public List<ApplicationUser> Staff { get; set; } = new();
}

public class BranchOperatingHours
{
    public int OperatingHoursId { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly OpeningTime { get; set; }
    public TimeOnly ClosingTime { get; set; }
    public bool IsClosed { get; set; }
}

/// <summary>Per-branch configurable rules (one row per branch).</summary>
public class BranchSettings
{
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public int ArrivalBufferMinutes { get; set; } = 15;
    public int CheckInOpensMinutesBefore { get; set; } = 60;
    public int CheckInClosesMinutesAfter { get; set; } = 30;
    public int NoShowGraceMinutes { get; set; } = 15;
    public int CancelCutoffMinutes { get; set; } = 60;
    public int MaxAdvanceBookingDays { get; set; } = 30;
    public int SlotIntervalMinutes { get; set; } = 15;
}

public class BranchClosure
{
    public int BranchClosureId { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    /// <summary>Local branch time.</summary>
    public DateTime StartDateTime { get; set; }
    public DateTime EndDateTime { get; set; }

    [Required, MaxLength(250)]
    public string Reason { get; set; } = string.Empty;
}

public class Service
{
    public int ServiceId { get; set; }

    [Required, MaxLength(100)]
    public string ServiceName { get; set; } = string.Empty;

    [MaxLength(500)]
    public string? Description { get; set; }

    /// <summary>Single letter used for ticket numbers, e.g. A for A001.</summary>
    [Required, MaxLength(1)]
    public string TicketPrefix { get; set; } = "A";

    public int DefaultDurationMinutes { get; set; } = 10;
    public bool IsActive { get; set; } = true;
}

public class BranchService
{
    public int BranchServiceId { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;

    public int DurationMinutes { get; set; } = 10;

    /// <summary>Maximum appointments per day for this service at this branch. 0 = unlimited.</summary>
    public int DailyCapacity { get; set; }
    public bool IsActive { get; set; } = true;
}

public class ServiceCounter
{
    public int CounterId { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public int CounterNumber { get; set; }

    public string? AssignedAgentId { get; set; }
    public ApplicationUser? AssignedAgent { get; set; }

    public CounterStatus Status { get; set; } = CounterStatus.Closed;
    public byte[]? RowVersion { get; set; }

    public List<CounterService> Services { get; set; } = new();
}

public class CounterService
{
    public int CounterServiceId { get; set; }
    public int CounterId { get; set; }
    public ServiceCounter Counter { get; set; } = null!;
    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;
}

public class Appointment
{
    public int AppointmentId { get; set; }

    public string CustomerId { get; set; } = string.Empty;
    public ApplicationUser Customer { get; set; } = null!;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;

    [Required, MaxLength(12)]
    public string BookingReference { get; set; } = string.Empty;

    /// <summary>Local branch date and time (South Africa, UTC+2).</summary>
    public DateOnly AppointmentDate { get; set; }
    public TimeOnly AppointmentTime { get; set; }

    /// <summary>Snapshot of the service duration at booking time.</summary>
    public int DurationMinutes { get; set; }

    public AppointmentStatus Status { get; set; } = AppointmentStatus.Booked;
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    public byte[]? RowVersion { get; set; }

    public QueueTicket? Ticket { get; set; }

    [NotMapped]
    public DateTime StartLocal => AppointmentDate.ToDateTime(AppointmentTime);
}

public class TicketSequence
{
    public int TicketSequenceId { get; set; }
    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;
    public DateOnly QueueDate { get; set; }

    [Required, MaxLength(1)]
    public string Prefix { get; set; } = "A";
    public int LastNumber { get; set; }
    public byte[]? RowVersion { get; set; }
}

public class QueueTicket
{
    public int QueueTicketId { get; set; }

    public int AppointmentId { get; set; }
    public Appointment Appointment { get; set; } = null!;

    public int BranchId { get; set; }
    public Branch Branch { get; set; } = null!;

    public int ServiceId { get; set; }
    public Service Service { get; set; } = null!;

    [Required, MaxLength(10)]
    public string TicketNumber { get; set; } = string.Empty;

    public DateOnly QueueDate { get; set; }
    public QueueStatus QueueStatus { get; set; } = QueueStatus.Confirmed;

    // All timestamps below are UTC.
    public DateTime? CheckInTime { get; set; }
    public DateTime? CalledTime { get; set; }
    public DateTime? ServiceStartTime { get; set; }
    public DateTime? ServiceEndTime { get; set; }
    public DateTime? NoShowTime { get; set; }

    public int? CounterId { get; set; }
    public ServiceCounter? Counter { get; set; }

    [MaxLength(500)]
    public string? ServiceNotes { get; set; }
    public byte[]? RowVersion { get; set; }
}

public class Notification
{
    public int NotificationId { get; set; }

    public string UserId { get; set; } = string.Empty;
    public ApplicationUser User { get; set; } = null!;

    [Required, MaxLength(300)]
    public string Message { get; set; } = string.Empty;

    public NotificationType NotificationType { get; set; }
    public bool IsRead { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public int? RelatedAppointmentId { get; set; }

    /// <summary>Unique per user. Prevents duplicate notifications for the same event.</summary>
    [MaxLength(100)]
    public string? DedupKey { get; set; }
}

public class ActivityLog
{
    public int ActivityLogId { get; set; }
    public string? UserId { get; set; }

    [Required, MaxLength(100)]
    public string Action { get; set; } = string.Empty;

    [Required, MaxLength(100)]
    public string EntityType { get; set; } = string.Empty;

    [MaxLength(50)]
    public string? EntityId { get; set; }

    [MaxLength(500)]
    public string? Details { get; set; }

    [MaxLength(45)]
    public string? IpAddress { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}

public class SystemSetting
{
    [Key, MaxLength(100)]
    public string Key { get; set; } = string.Empty;

    [Required, MaxLength(500)]
    public string Value { get; set; } = string.Empty;
}
