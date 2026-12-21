using Microsoft.Extensions.DependencyInjection;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Services;

namespace QFlow.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>Registers all QFlow business services. IRealtimePublisher is registered by the web project (SignalR).</summary>
    public static IServiceCollection AddQFlowServices(this IServiceCollection services)
    {
        services.AddSingleton<IClock, SystemClock>();

        services.AddScoped<IActivityLogService, ActivityLogService>();
        services.AddScoped<ITicketNumberService, TicketNumberService>();
        services.AddScoped<IQueueQueryService, QueueQueryService>();
        services.AddScoped<IWaitingTimeService, WaitingTimeService>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<IQueueEvents, QueueEvents>();
        services.AddScoped<IAppointmentService, AppointmentService>();
        services.AddScoped<ICheckInService, CheckInService>();
        services.AddScoped<IQueueService, QueueService>();
        services.AddScoped<IBranchService, BranchManagementService>();
        services.AddScoped<IAdminService, AdminService>();
        services.AddScoped<IAnalyticsService, AnalyticsService>();
        services.AddScoped<IMaintenanceService, MaintenanceService>();
        services.AddScoped<ICatalogueService, CatalogueService>();

        return services;
    }
}
