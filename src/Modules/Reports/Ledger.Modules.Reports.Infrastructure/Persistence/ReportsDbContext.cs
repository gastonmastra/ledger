using Ledger.BuildingBlocks.Infrastructure;
using Ledger.BuildingBlocks.Infrastructure.Messaging;
using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Reports.Infrastructure.Persistence;

public sealed class ReportsDbContext(DbContextOptions<ReportsDbContext> options)
    : DbContext(options), IReportsDbContext
{
    public const string Schema = "reports";

    public DbSet<ReportFile> Reports => Set<ReportFile>();

    public Task<T> InTransactionAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
        => PersistenceExtensions.InTransactionAsync(this, work, cancellationToken);

    public Task LockOwnerAsync(Guid ownerId, CancellationToken cancellationToken)
        => Database.ExecuteSqlAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"reports:" + ownerId}, 0))", cancellationToken);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
        => configurationBuilder.UseUtcDateTimeOffsets();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ReportsDbContext).Assembly);
        modelBuilder.AddMessagingTables();
    }
}
