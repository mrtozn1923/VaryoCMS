using VaryoCms.Application.Interfaces;
using VaryoCms.Domain.Interfaces.Repositories;

namespace VaryoCms.Web.HostedServices;

// The seed scripts create a SystemAdmin with a password that is printed in this public repository. Outside
// Development, shout (once per start) while that account can still be used with it.
public sealed class StartupSecurityCheck : BackgroundService
{
    private const string SeedEmail = "root@system.local";
    private const string SeedPassword = "Admin123!";

    private readonly IServiceProvider _services;
    private readonly ILogger<StartupSecurityCheck> _logger;

    public StartupSecurityCheck(IServiceProvider services, ILogger<StartupSecurityCheck> logger)
    {
        _services = services;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            using var scope = _services.CreateScope();
            var admin = await scope.ServiceProvider.GetRequiredService<ISystemAdminRepository>()
                .GetByEmailAsync(SeedEmail, stoppingToken);
            if (admin is { IsActive: true }
                && scope.ServiceProvider.GetRequiredService<IPasswordHasher>().Verify(SeedPassword, admin.PasswordHash))
            {
                _logger.LogCritical(
                    "The seeded SystemAdmin account still has its PUBLIC default password. Sign in at /system/login and change it now.");
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogWarning(ex, "Startup security check could not run");
        }
    }
}
