using Ledger.Modules.Reports.Application;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ledger.Modules.Reports.Infrastructure;

/// <summary>Every few minutes: expires old reports, gives up the ones nobody answered and deletes their files.</summary>
public sealed class ReportCleanupRunner(IServiceScopeFactory scopeFactory, ILogger<ReportCleanupRunner> logger)
    : BackgroundService
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Interval);

        try
        {
            do
            {
                try
                {
                    await RunOnceAsync(DateTimeOffset.UtcNow, stoppingToken);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    logger.LogError(ex, "The clean-up of reports failed");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The application is stopping.
        }
    }

    public async Task RunOnceAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> reports;

        await using (var scope = scopeFactory.CreateAsyncScope())
        {
            reports = await scope.ServiceProvider.GetRequiredService<ISender>()
                .Send(new GetReportsToCleanUpQuery(now), cancellationToken);
        }

        foreach (var reportId in reports)
        {
            // Each one on its own: a failure (or a user deleting it right now) does not stop the rest.
            await using var scope = scopeFactory.CreateAsyncScope();

            try
            {
                await scope.ServiceProvider.GetRequiredService<ISender>()
                    .Send(new CleanUpReportCommand(reportId, now), cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Could not clean up report {ReportId}; it will be tried again", reportId);
            }
        }
    }
}
