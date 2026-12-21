using QFlow.Core.Interfaces;

namespace QFlow.Web.Services;

/// <summary>Once a minute: sends "appointment approaching" notices and refreshes delay estimates.</summary>
public class QueueMaintenanceWorker : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<QueueMaintenanceWorker> _logger;

    public QueueMaintenanceWorker(IServiceScopeFactory scopeFactory, ILogger<QueueMaintenanceWorker> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(TimeSpan.FromSeconds(20), stoppingToken);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        do
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IMaintenanceService>().RunAsync();
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Queue maintenance run failed.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
