using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Application.Exceptions;
using Ledger.Modules.Reports.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Reports.Application;

/// <param name="WalletIds">Empty: everything.</param>
/// <param name="FailureReason">A stable code (e.g. "report.timed_out") when it failed.</param>
/// <param name="ExpiresAt">When the file is deleted; null until it is completed.</param>
public sealed record ReportFileDto(
    Guid Id,
    ReportType Type,
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    string Language,
    IReadOnlyList<Guid> WalletIds,
    ReportStatus Status,
    string? FailureReason,
    string FileName,
    long? SizeBytes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt,
    DateTimeOffset? ExpiresAt);

/// <param name="Content">The caller disposes it.</param>
public sealed record ReportContent(Stream Content, string ContentType, string FileName);

public sealed record GetReportFilesQuery(Guid UserId, int Page = 1, int PageSize = 20) : IQuery<PagedResult<ReportFileDto>>;

public sealed record GetReportFileQuery(Guid UserId, Guid ReportId) : IQuery<ReportFileDto>;

public sealed record GetReportContentQuery(Guid UserId, Guid ReportId) : IQuery<ReportContent>;

internal sealed class ReportQueryHandlers(IReportsDbContext dbContext, IObjectStorage storage, IReportRenderer renderer)
    : IQueryHandler<GetReportFilesQuery, PagedResult<ReportFileDto>>,
      IQueryHandler<GetReportFileQuery, ReportFileDto>,
      IQueryHandler<GetReportContentQuery, ReportContent>
{
    private const int MaxPageSize = 100;

    public async Task<PagedResult<ReportFileDto>> Handle(GetReportFilesQuery query, CancellationToken cancellationToken)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, MaxPageSize);
        var reports = dbContext.Reports.AsNoTracking().Where(x => x.OwnerId == query.UserId);

        var total = await reports.CountAsync(cancellationToken);
        var items = await reports
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;

        return new PagedResult<ReportFileDto>(items.Select(x => x.ToDto(now)).ToList(), page, pageSize, total);
    }

    public async Task<ReportFileDto> Handle(GetReportFileQuery query, CancellationToken cancellationToken)
        => (await dbContext.Reports.AsNoTracking().GetOwnedAsync(query.UserId, query.ReportId, cancellationToken))
            .ToDto(DateTimeOffset.UtcNow);

    public async Task<ReportContent> Handle(GetReportContentQuery query, CancellationToken cancellationToken)
    {
        var report = await dbContext.Reports.AsNoTracking().GetOwnedAsync(query.UserId, query.ReportId, cancellationToken);

        // The file can be gone a moment before the report is marked as expired.
        var content = await storage.OpenReadAsync(report.DownloadableKey(DateTimeOffset.UtcNow), cancellationToken)
            ?? throw ReportFile.Expired();

        return new ReportContent(content, renderer.ContentType, report.FileName);
    }
}

internal static class ReportFileExtensions
{
    /// <summary>Somebody else's report answers like one that does not exist.</summary>
    public static async Task<ReportFile> GetOwnedAsync(
        this IQueryable<ReportFile> reports,
        Guid userId,
        Guid reportId,
        CancellationToken cancellationToken)
        => await reports.SingleOrDefaultAsync(x => x.Id == reportId && x.OwnerId == userId, cancellationToken)
            ?? throw new NotFoundException("Report", reportId);

    public static ReportFileDto ToDto(this ReportFile report, DateTimeOffset now)
        => new(
            report.Id,
            report.Type,
            report.From,
            report.To,
            report.TimeZone,
            report.Language,
            report.WalletIds,
            report.StatusAt(now),
            report.FailureReason,
            report.FileName,
            report.SizeBytes,
            report.CreatedAt,
            report.CompletedAt,
            report.ExpiresAt);
}
