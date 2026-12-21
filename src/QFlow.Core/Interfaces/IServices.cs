using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Rules;

namespace QFlow.Core.Interfaces;

public interface IAppointmentService
{
    Task<IReadOnlyList<string>> GetAvailableDatesAsync(int branchId, int serviceId);
    Task<IReadOnlyList<SlotDto>> GetAvailableSlotsAsync(int branchId, int serviceId, DateOnly date);
    Task<ServiceResult<AppointmentDto>> BookAsync(string customerId, BookingRequest request);
    Task<ServiceResult> CancelAsync(string customerId, int appointmentId);
    Task<ServiceResult> CancelByStaffAsync(ActingUser actor, int appointmentId);
    Task<ServiceResult<AppointmentDto>> RescheduleAsync(string customerId, int appointmentId, RescheduleRequest request);
    Task<AppointmentDto?> GetForCustomerAsync(string customerId, int appointmentId);
    Task<IReadOnlyList<AppointmentDto>> GetCustomerAppointmentsAsync(string customerId, bool upcomingOnly);
    Task<IReadOnlyList<AppointmentDto>> GetBranchAppointmentsAsync(ActingUser actor, int branchId, DateOnly date);
}

public interface ITicketNumberService
{
    /// <summary>Must be called inside the booking lock/transaction.</summary>
    Task<string> NextTicketNumberAsync(int branchId, DateOnly date, string prefix);
}

public interface ICheckInService
{
    Task<ServiceResult<CheckInResultDto>> CheckInCustomerAsync(string customerId, int appointmentId);
    Task<ServiceResult<CheckInResultDto>> CheckInAtKioskAsync(int branchId, string referenceOrTicket);
    Task<ServiceResult<CheckInResultDto>> CheckInByStaffAsync(ActingUser actor, int appointmentId);
}

public interface IQueueService
{
    Task<ServiceResult<QueueItemDto>> CallNextAsync(ActingUser actor);
    Task<ServiceResult<QueueItemDto>> CallTicketAsync(ActingUser actor, int ticketId);
    Task<ServiceResult> StartAsync(ActingUser actor, int ticketId);
    Task<ServiceResult> CompleteAsync(ActingUser actor, int ticketId, string? notes);
    Task<ServiceResult> NoShowAsync(ActingUser actor, int ticketId);
}

public interface IQueueQueryService
{
    Task<List<QueueCandidate>> GetWaitingOrderedAsync(int branchId, DateOnly date);
    Task<List<QueueItemDto>> GetBranchQueueAsync(int branchId, DateOnly date);
    Task<DisplayDto?> GetDisplayAsync(int branchId);
    Task<AgentStatsDto> GetAgentStatsAsync(string agentId, DateOnly date);
    Task<List<QueueItemDto>> GetAgentHistoryAsync(string agentId, int days);
}

public interface IWaitingTimeService
{
    Task<TrackerDto?> GetTrackerAsync(int ticketId);
    Task<List<TrackerDto>> GetBranchTrackersAsync(int branchId, DateOnly date);
}

public interface INotificationService
{
    Task NotifyAsync(string userId, NotificationType type, string message, string? dedupKey = null, int? appointmentId = null);
    Task<List<NotificationDto>> GetAsync(string userId, int take = 50);
    Task<int> UnreadCountAsync(string userId);
    Task<bool> MarkReadAsync(string userId, int notificationId);
    Task MarkAllReadAsync(string userId);
    Task SendPositionAlertsAsync(int branchId, DateOnly date);
}

/// <summary>Pushes live updates to browsers. Implemented with SignalR in the web project.</summary>
public interface IRealtimePublisher
{
    Task PublishNotificationAsync(string userId, NotificationDto notification, int unreadCount);
    Task PublishQueueChangedAsync(int branchId, DateOnly date);
}

/// <summary>Called after anything that changes a queue so estimates, alerts and screens refresh.</summary>
public interface IQueueEvents
{
    Task OnQueueChangedAsync(int branchId, DateOnly date);
}

public interface IActivityLogService
{
    Task LogAsync(string? userId, string action, string entityType, string? entityId = null, string? details = null);
}

public interface IBranchService
{
    Task<List<Branch>> GetBranchesAsync(ActingUser actor);
    Task<Branch?> GetBranchAsync(ActingUser actor, int branchId);

    Task<List<BranchServiceRow>> GetBranchServicesAsync(ActingUser actor, int branchId);
    Task<ServiceResult> SaveBranchServiceAsync(ActingUser actor, int branchId, int serviceId, int durationMinutes, int dailyCapacity, bool isActive);

    Task<List<ServiceCounter>> GetCountersAsync(ActingUser actor, int branchId);
    Task<ServiceCounter?> GetCounterAsync(ActingUser actor, int counterId);
    Task<ServiceResult> SaveCounterAsync(ActingUser actor, int branchId, int? counterId, int counterNumber, string? agentId, IEnumerable<int> serviceIds);
    Task<ServiceResult> SetCounterStatusAsync(ActingUser actor, int counterId, CounterStatus status);

    Task<List<BranchOperatingHours>> GetHoursAsync(ActingUser actor, int branchId);
    Task<ServiceResult> SaveHoursAsync(ActingUser actor, int branchId, List<BranchOperatingHours> hours, BranchSettings settings);
    Task<BranchSettings> GetSettingsAsync(ActingUser actor, int branchId);

    Task<List<BranchClosure>> GetClosuresAsync(ActingUser actor, int branchId);
    Task<ServiceResult> AddClosureAsync(ActingUser actor, int branchId, DateTime startLocal, DateTime endLocal, string reason);
    Task<ServiceResult> RemoveClosureAsync(ActingUser actor, int closureId);

    Task<List<ApplicationUser>> GetEmployeesAsync(ActingUser actor, int branchId);
    Task<List<EmployeeWorkload>> GetWorkloadsAsync(ActingUser actor, int branchId, DateOnly date);
}

public class BranchServiceRow
{
    public int ServiceId { get; set; }
    public string ServiceName { get; set; } = string.Empty;
    public bool IsOffered { get; set; }
    public int DurationMinutes { get; set; }
    public int DailyCapacity { get; set; }
    public bool IsActive { get; set; }
}

public class EmployeeWorkload
{
    public string AgentId { get; set; } = string.Empty;
    public string AgentName { get; set; } = string.Empty;
    public string? CounterNumber { get; set; }
    public int Served { get; set; }
    public int NoShows { get; set; }
    public double AverageServiceMinutes { get; set; }
}

public interface IAdminService
{
    Task<List<Organisation>> GetOrganisationsAsync();
    Task<Organisation?> GetOrganisationAsync(int id);
    Task<ServiceResult> SaveOrganisationAsync(string actorId, Organisation org);
    Task<ServiceResult> ToggleOrganisationAsync(string actorId, int id);

    Task<List<Branch>> GetAllBranchesAsync();
    Task<ServiceResult> SaveBranchAsync(string actorId, Branch branch);
    Task<ServiceResult> ToggleBranchAsync(string actorId, int id);

    Task<List<Service>> GetServicesAsync();
    Task<Service?> GetServiceAsync(int id);
    Task<ServiceResult> SaveServiceAsync(string actorId, Service service);
    Task<ServiceResult> ToggleServiceAsync(string actorId, int id);

    Task<List<(ApplicationUser User, string Role)>> GetUsersAsync(string? roleFilter, string? search);
    Task<ServiceResult> CreateStaffAsync(string actorId, string email, string firstName, string lastName, string password, string role, int? branchId);
    Task<ServiceResult> UpdateUserAsync(string actorId, string userId, string role, int? branchId);
    Task<ServiceResult> ToggleUserAsync(string actorId, string userId);

    Task<List<SystemSetting>> GetSettingsAsync();
    Task<ServiceResult> SaveSettingAsync(string actorId, string key, string value);

    Task<List<ActivityLog>> GetLogsAsync(int take, string? search);
}

public interface IAnalyticsService
{
    Task<DashboardDto> GetDashboardAsync(ActingUser actor, AnalyticsFilter filter);
    Task<string> ExportCsvAsync(ActingUser actor, AnalyticsFilter filter);
}

public interface ICatalogueService
{
    Task<List<CatalogueBranchDto>> GetBranchesAsync();
    Task<CatalogueBranchDto?> GetBranchAsync(int branchId);
}

public interface IMaintenanceService
{
    Task RunAsync();
}
