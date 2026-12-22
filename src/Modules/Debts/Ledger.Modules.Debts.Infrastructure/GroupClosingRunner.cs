using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Debts.Application.Groups;
using MediatR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Ledger.Modules.Debts.Infrastructure;

/// <summary>
/// Runs the one-off conversion of groups into debts between people at startup (idempotent), then cancels out the
/// debts both ways recorded before that happened on its own. A group with something still being recorded waits.
/// </summary>
internal sealed class GroupClosingRunner(
    IServiceScopeFactory scopeFactory,
    ILogger<GroupClosingRunner> logger) : BackgroundService
{
    private static readonly TimeSpan FirstRetry = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan LongestRetry = TimeSpan.FromMinutes(5);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await TryAsync("cancel out existing debts", async () =>
            {
                var pairs = await SendAsync(new NetExistingDebtsCommand(), stoppingToken);

                if (pairs > 0)
                    logger.LogInformation("Cancelled out the debts both ways of {Count} pairs of people", pairs);

                return true;
            }, stoppingToken);

            var retry = FirstRetry;

            while (await CloseGroupsAsync(stoppingToken) > 0)
            {
                await Task.Delay(retry, stoppingToken);
                retry = retry * 2 < LongestRetry ? retry * 2 : LongestRetry;
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <returns>How many groups are left.</returns>
    private async Task<int> CloseGroupsAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> groups = [];

        if (!await TryAsync("read the groups to convert", async () =>
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                groups = await scope.ServiceProvider.GetRequiredService<ISender>().Send(new GetOpenGroupsQuery(), cancellationToken);
                return true;
            }, cancellationToken))
            return 1;

        var left = 0;

        foreach (var groupId in groups)
        {
            var closed = await TryAsync(
                $"convert group {groupId}", () => SendAsync(new CloseGroupCommand(groupId), cancellationToken), cancellationToken);

            if (closed)
                logger.LogInformation("Converted group {GroupId} into debts between its members", groupId);
            else
                left++;
        }

        if (left > 0)
            logger.LogWarning("{Count} groups could not be converted yet; trying again soon", left);

        return left;
    }

    private async Task<bool> TryAsync(string what, Func<Task<bool>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not {What}", what);
            return false;
        }
    }

    private async Task<T> SendAsync<T>(ICommand<T> command, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<DebtsDbContext>();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var result = await scope.ServiceProvider.GetRequiredService<ISender>().Send(command, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return result;
    }
}
