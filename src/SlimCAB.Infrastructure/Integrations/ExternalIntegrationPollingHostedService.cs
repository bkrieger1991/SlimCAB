using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using SlimCAB.Application.Features.Integrations;

namespace SlimCAB.Infrastructure.Integrations;

/// <summary>
/// Periodic background worker that synchronizes active external integrations when their configured polling interval elapses.
/// </summary>
public sealed class ExternalIntegrationPollingHostedService : BackgroundService
{
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<ExternalIntegrationPollingHostedService> _logger;

    public ExternalIntegrationPollingHostedService(
        IServiceScopeFactory scopeFactory,
        ILogger<ExternalIntegrationPollingHostedService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
        while (!stoppingToken.IsCancellationRequested)
        {
            await RunCycleSafeAsync(stoppingToken);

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

    private async Task RunCycleSafeAsync(CancellationToken ct)
    {
        try
        {
            using var scope = _scopeFactory.CreateScope();
            var syncService = scope.ServiceProvider.GetRequiredService<ExternalIntegrationSyncService>();
            var results = await syncService.PollDueIntegrationsAsync(ct);

            foreach (var r in results.Where(x => x.ImportedCount > 0 || !x.Succeeded))
            {
                if (r.Succeeded)
                {
                    _logger.LogInformation(
                        "Integration poll '{Name}' ({Id}) imported {ImportedCount} change(s).",
                        r.IntegrationName,
                        r.IntegrationId,
                        r.ImportedCount);
                }
                else
                {
                    _logger.LogWarning(
                        "Integration poll '{Name}' ({Id}) failed (AutoPaused={AutoPaused}): {Message}",
                        r.IntegrationName,
                        r.IntegrationId,
                        r.AutoPaused,
                        r.Message);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected error during background external integration polling cycle.");
        }
    }
}
