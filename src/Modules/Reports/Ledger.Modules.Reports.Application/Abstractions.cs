using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Transactions.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Reports.Application;

public interface IReportsDbContext
{
    DbSet<ReportFile> Reports { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken);

    /// <summary>Runs the work in a database transaction (reusing the ambient one if any).</summary>
    Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken);

    /// <summary>
    /// Makes concurrent requests of the same user wait for each other until the current database
    /// transaction ends, so they cannot exceed the limit of reports in progress together.
    /// </summary>
    Task LockOwnerAsync(Guid ownerId, CancellationToken cancellationToken);
}

public interface IReportsEventBus : IEventBus;

/// <summary>Writes the file of a report.</summary>
public interface IReportRenderer
{
    string ContentType { get; }

    /// <param name="output">A readable, writable and seekable stream.</param>
    void Render(ReportFile report, LedgerAuditData data, DateTimeOffset generatedAt, Stream output);
}
