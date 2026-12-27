using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Web.HostedServices;

// Daily cleanup of the application log table and expired login codes, so neither grows without bound
// (SQL Server Express stops accepting writes at 10 GB). Maintenance:LogRetentionDays, 0 = keep forever.
public sealed class MaintenanceWorker : BackgroundService
{
    private const int DefaultLogRetentionDays = 90;
    private const int LoginCodeRetentionDays = 30;
    private static readonly TimeSpan StartupDelay = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Interval = TimeSpan.FromHours(24);

    private readonly IServiceProvider _services;
    private readonly IConfiguration _configuration;
    private readonly ILogger<MaintenanceWorker> _logger;

    public MaintenanceWorker(IServiceProvider services, IConfiguration configuration, ILogger<MaintenanceWorker> logger)
    {
        _services = services;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Delay(StartupDelay, stoppingToken);
        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await RunOnceAsync(stoppingToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogError(ex, "Maintenance run failed; it will be retried on the next cycle");
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    private async Task RunOnceAsync(CancellationToken ct)
    {
        using var scope = _services.CreateScope();
        var repo = scope.ServiceProvider.GetRequiredService<IMaintenanceRepository>();

        int codes = await repo.DeleteLoginCodesBeforeAsync(DateTime.UtcNow.AddDays(-LoginCodeRetentionDays), ct);
        int days = _configuration.GetValue("Maintenance:LogRetentionDays", DefaultLogRetentionDays);
        int logs = days > 0 ? await repo.DeleteLogsBeforeAsync(DateTime.UtcNow.AddDays(-days), ct) : 0;

        if (codes + logs > 0)
            _logger.LogInformation("Maintenance removed {Logs} log rows and {Codes} login codes", logs, codes);
    }
}
