using System.Text.Json;
using FluentValidation;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Application.Exceptions;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Transactions.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Reports.Application;

/// <param name="WalletIds">Only these wallets; null or empty means everything.</param>
/// <param name="TimeZone">IANA time zone of the dates in the file (e.g. "Europe/Madrid").</param>
/// <param name="Language">"en" or "es".</param>
public sealed record RequestReportCommand(
    Guid UserId,
    ReportType Type,
    DateTimeOffset From,
    DateTimeOffset To,
    IReadOnlyList<Guid>? WalletIds,
    string TimeZone,
    string Language) : ICommand<ReportFileDto>;

/// <summary>The ledger stored the data of a report: generates its file.</summary>
public sealed record CompleteReportCommand(Guid ReportId, string DataKey, int SchemaVersion) : ICommand;

public sealed record FailReportCommand(Guid ReportId, string Reason) : ICommand;

/// <summary>Deletes a report and its file, whatever its status.</summary>
public sealed record DeleteReportCommand(Guid UserId, Guid ReportId) : ICommand;

internal sealed class RequestReportValidator : AbstractValidator<RequestReportCommand>
{
    public const int MaxWallets = 200;

    public RequestReportValidator()
    {
        RuleFor(x => x.Type).IsInEnum();
        RuleFor(x => x.To).GreaterThan(x => x.From);
        RuleFor(x => x.WalletIds).Must(x => x is null || x.Count <= MaxWallets)
            .WithMessage($"At most {MaxWallets} wallets.");
        // An audit in a time zone other than the one asked for would show wrong dates: no silent fallback.
        RuleFor(x => x.TimeZone).NotEmpty().MaximumLength(ReportFile.TimeZoneMaxLength)
            .Must(x => TimeZoneInfo.TryFindSystemTimeZoneById(x ?? "", out _))
            .WithMessage("Unknown time zone.");
        RuleFor(x => x.Language).Must(ReportLanguages.IsSupported)
            .WithMessage("The language must be 'en' or 'es'.");
    }
}

internal sealed class RequestReportHandler(IReportsDbContext dbContext, IReportsEventBus eventBus)
    : ICommandHandler<RequestReportCommand, ReportFileDto>
{
    public Task<ReportFileDto> Handle(RequestReportCommand command, CancellationToken cancellationToken)
        => dbContext.InTransactionAsync(async () =>
        {
            await dbContext.LockOwnerAsync(command.UserId, cancellationToken);

            var pending = await dbContext.Reports.CountAsync(
                x => x.OwnerId == command.UserId && x.Status == ReportStatus.Pending, cancellationToken);
            var now = DateTimeOffset.UtcNow;

            var report = ReportFile.Request(
                command.UserId, command.Type, command.From, command.To,
                TimeZoneInfo.FindSystemTimeZoneById(command.TimeZone), command.Language,
                command.WalletIds ?? [], pending, now);

            dbContext.Reports.Add(report);

            await eventBus.PublishAsync(
                new LedgerAuditDataRequested(report.Id, report.OwnerId, report.From, report.To, report.WalletIds),
                cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            return report.ToDto(now);
        }, cancellationToken);
}

internal sealed class ReportAnswerHandlers(
    IReportsDbContext dbContext,
    IObjectStorage storage,
    IReportRenderer renderer)
    : ICommandHandler<CompleteReportCommand>,
      ICommandHandler<FailReportCommand>
{
    /// <summary>One file at a time per process: generating them needs a lot of memory for a moment.</summary>
    private static readonly SemaphoreSlim Rendering = new(1, 1);

    public async Task Handle(CompleteReportCommand command, CancellationToken cancellationToken)
    {
        var report = await dbContext.Reports.SingleOrDefaultAsync(x => x.Id == command.ReportId, cancellationToken);

        if (report?.Status == ReportStatus.Completed)
            return;

        if (report is not { Status: ReportStatus.Pending })
        {
            // A late answer: the report was deleted or given up meanwhile. An earlier attempt may even have
            // stored its file, and nobody else would delete it.
            await storage.DeleteAsync(command.DataKey, cancellationToken);
            await storage.DeleteAsync(ReportFile.FileKeyOf(command.ReportId), cancellationToken);
            return;
        }

        if (command.SchemaVersion != LedgerAuditData.CurrentSchemaVersion)
        {
            report.Fail(ReportFailures.UnsupportedData, DateTimeOffset.UtcNow);
            await dbContext.SaveChangesAsync(cancellationToken);
            return;
        }

        var key = ReportFile.FileKeyOf(report.Id);
        long size;

        await Rendering.WaitAsync(cancellationToken);

        try
        {
            // A temporary file instead of memory: the workbook itself already takes plenty.
            await using var file = new FileStream(
                Path.Combine(Path.GetTempPath(), $"ledger-report-{Guid.NewGuid():N}.xlsx"),
                FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);

            renderer.Render(report, await ReadDataAsync(command.DataKey, cancellationToken), DateTimeOffset.UtcNow, file);

            size = file.Length;
            file.Position = 0;
            await storage.PutAsync(key, file, renderer.ContentType, cancellationToken);
        }
        finally
        {
            Rendering.Release();
        }

        report.Complete(key, size, DateTimeOffset.UtcNow);

        // The data is not deleted here: if this change is not committed, the retry needs it. The clean-up does it.
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(FailReportCommand command, CancellationToken cancellationToken)
    {
        var report = await dbContext.Reports.SingleOrDefaultAsync(x => x.Id == command.ReportId, cancellationToken);

        if (report?.Fail(command.Reason, DateTimeOffset.UtcNow) == true)
            await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<LedgerAuditData> ReadDataAsync(string key, CancellationToken cancellationToken)
    {
        await using var stream = await storage.OpenReadAsync(key, cancellationToken)
            ?? throw new InvalidOperationException($"The data of the report ('{key}') is not in the storage.");

        return await JsonSerializer.DeserializeAsync<LedgerAuditData>(stream, JsonSerializerOptions.Web, cancellationToken)
            ?? throw new InvalidOperationException($"The data of the report ('{key}') is empty.");
    }
}

internal sealed class DeleteReportHandler(IReportsDbContext dbContext, IObjectStorage storage)
    : ICommandHandler<DeleteReportCommand>
{
    public async Task Handle(DeleteReportCommand command, CancellationToken cancellationToken)
    {
        var report = await dbContext.Reports.GetOwnedAsync(command.UserId, command.ReportId, cancellationToken);

        // Files first: if the storage fails, the report is still there to try again.
        await storage.DeleteAsync(ReportFile.FileKeyOf(report.Id), cancellationToken);
        await storage.DeleteAsync(LedgerAuditData.KeyOf(report.Id), cancellationToken);

        dbContext.Reports.Remove(report);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            throw new ConflictException("The report has just changed. Try again.");
        }
    }
}
