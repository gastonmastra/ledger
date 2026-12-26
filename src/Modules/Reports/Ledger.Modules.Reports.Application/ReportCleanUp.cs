using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Reports.Application;

/// <summary>Reports that are overdue, stuck, or whose data is still in the storage.</summary>
public sealed record GetReportsToCleanUpQuery(DateTimeOffset Now) : IQuery<IReadOnlyList<Guid>>;

/// <summary>Expires, gives up or tidies one report, whatever it needs. It can be repeated.</summary>
public sealed record CleanUpReportCommand(Guid ReportId, DateTimeOffset Now) : ICommand;

internal sealed class ReportCleanUpHandlers(IReportsDbContext dbContext, IObjectStorage storage)
    : IQueryHandler<GetReportsToCleanUpQuery, IReadOnlyList<Guid>>,
      ICommandHandler<CleanUpReportCommand>
{
    public async Task<IReadOnlyList<Guid>> Handle(GetReportsToCleanUpQuery query, CancellationToken cancellationToken)
    {
        var stuckSince = query.Now - ReportFile.PendingTimeout;

        return await dbContext.Reports.AsNoTracking()
            .Where(x => (x.Status == ReportStatus.Completed && x.ExpiresAt <= query.Now)
                        || (x.Status == ReportStatus.Pending && x.CreatedAt <= stuckSince)
                        || (x.Status != ReportStatus.Pending && x.DataPurgedAt == null))
            .OrderBy(x => x.CreatedAt)
            .Select(x => x.Id)
            .ToListAsync(cancellationToken);
    }

    public async Task Handle(CleanUpReportCommand command, CancellationToken cancellationToken)
    {
        var report = await dbContext.Reports.SingleOrDefaultAsync(x => x.Id == command.ReportId, cancellationToken);

        if (report is null)
            return;

        if (report.Status == ReportStatus.Pending)
        {
            if (report.CreatedAt > command.Now - ReportFile.PendingTimeout)
                return;

            // Saved before deleting anything: if its file has just been completed, this fails and nothing is lost.
            report.Fail(ReportFailures.TimedOut, command.Now);
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        // Files before the change of status: if the storage fails, the report is still found the next time.
        if (report.StatusAt(command.Now) != ReportStatus.Completed)
            await storage.DeleteAsync(ReportFile.FileKeyOf(report.Id), cancellationToken);

        report.Expire(command.Now);

        if (report.DataPurgedAt is null)
        {
            await storage.DeleteAsync(Transactions.Contracts.LedgerAuditData.KeyOf(report.Id), cancellationToken);
            report.MarkDataPurged(command.Now);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
