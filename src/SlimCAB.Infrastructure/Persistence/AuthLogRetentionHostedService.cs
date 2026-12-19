using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SlimCAB.Application.Common;
using SlimCAB.Application.Features.Governance;

namespace SlimCAB.Infrastructure.Persistence;

/// <summary>
/// Periodically executes configured authentication/session audit log retention cleanup.
/// </summary>
public sealed class AuthLogRetentionHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IOptions<SecurityOptions> _securityOptions;
    private readonly ILogger<AuthLogRetentionHostedService> _logger;

    public AuthLogRetentionHostedService(
        IServiceScopeFactory scopeFactory,
        IOptions<SecurityOptions> securityOptions,
        ILogger<AuthLogRetentionHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _securityOptions = securityOptions;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(60), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromHours(24));
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunCleanupSafeAsync(stoppingToken);

            try
            {
                if (!await timer.WaitForNextTickAsync(stoppingToken))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    private async Task RunCleanupSafeAsync(CancellationToken ct)
    {
        var retentionDays = _securityOptions.Value.AuthAuditRetentionDays;
        if (retentionDays <= 0)
        {
            return;
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var retentionService = scope.ServiceProvider.GetRequiredService<AuthLogRetentionService>();
            var deleted = await retentionService.PurgeExpiredAuthLogsAsync(retentionDays, isBackgroundJob: true, ct: ct);
            if (deleted > 0)
            {
                _logger.LogInformation(
                    "Auth log retention cleanup purged {DeletedCount} event(s) older than {RetentionDays} day(s).",
                    deleted,
                    retentionDays);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during authentication log retention cleanup.");
        }
    }
}
