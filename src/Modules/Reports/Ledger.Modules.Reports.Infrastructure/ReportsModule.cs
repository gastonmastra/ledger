using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Infrastructure;
using Ledger.BuildingBlocks.Infrastructure.Messaging;
using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Infrastructure.Excel;
using Ledger.Modules.Reports.Infrastructure.Persistence;
using Ledger.Modules.Transactions.Contracts;
using MassTransit;
using MediatR;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Ledger.Modules.Reports.Infrastructure;

internal sealed class ReportsEventBus(ReportsDbContext dbContext)
    : ModuleEventBus<ReportsDbContext>(dbContext), IReportsEventBus;

internal sealed class LedgerAuditDataReadyConsumer(ISender sender, ReportsDbContext dbContext)
    : ModuleConsumer<LedgerAuditDataReady, ReportsDbContext>(dbContext)
{
    protected override Task Handle(ConsumeContext<LedgerAuditDataReady> context)
        => sender.Send(
            new CompleteReportCommand(context.Message.ReportId, context.Message.ObjectKey, context.Message.SchemaVersion),
            context.CancellationToken);
}

internal sealed class LedgerAuditDataFailedConsumer(ISender sender, ReportsDbContext dbContext)
    : ModuleConsumer<LedgerAuditDataFailed, ReportsDbContext>(dbContext)
{
    protected override Task Handle(ConsumeContext<LedgerAuditDataFailed> context)
        => sender.Send(
            new FailReportCommand(context.Message.ReportId, context.Message.Reason),
            context.CancellationToken);
}

public static class ReportsModule
{
    public const string Name = "reports";

    public static IServiceCollection AddReportsPersistence(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddModuleDbContext<ReportsDbContext>(configuration, ReportsDbContext.Schema);
        services.AddScoped<IReportsDbContext>(sp => sp.GetRequiredService<ReportsDbContext>());

        return services;
    }

    /// <summary>Needs an <see cref="IObjectStorage"/>, registered by the host.</summary>
    public static IServiceCollection AddReportsModule(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddReportsPersistence(configuration);
        services.AddModuleApplication(typeof(IReportsDbContext).Assembly);
        services.AddScoped<IReportsEventBus, ReportsEventBus>();
        services.AddSingleton<IReportRenderer, ExcelReportRenderer>();
        services.AddHostedService<ReportCleanupRunner>();
        services.AddModuleMessaging<ReportsDbContext>(
            Name,
            typeof(LedgerAuditDataReadyConsumer),
            typeof(LedgerAuditDataFailedConsumer));

        return services;
    }
}
