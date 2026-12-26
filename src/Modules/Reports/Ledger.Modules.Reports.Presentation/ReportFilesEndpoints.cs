using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Domain;
using MediatR;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Ledger.Modules.Reports.Presentation;

/// <param name="WalletIds">Only these wallets; omitted or empty means everything.</param>
/// <param name="TimeZone">IANA time zone of the dates in the file (e.g. "Europe/Madrid").</param>
/// <param name="Language">"en" or "es".</param>
public sealed record RequestReportRequest(
    ReportType Type,
    DateTimeOffset From,
    DateTimeOffset To,
    string TimeZone,
    string Language,
    IReadOnlyList<Guid>? WalletIds = null);

public static class ReportFilesEndpoints
{
    /// <summary><c>/api/reports</c> belongs to the dashboard figures of the Transactions module.</summary>
    public static IEndpointRouteBuilder MapReportFilesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints
            .MapGroup("/api/report-files")
            .WithTags("Report files")
            .RequireAuthorization();

        group.MapPost("/", async (RequestReportRequest request, ICurrentUser user, ISender sender, CancellationToken ct) =>
            {
                var report = await sender.Send(
                    new RequestReportCommand(
                        user.UserId, request.Type, request.From, request.To, request.WalletIds, request.TimeZone, request.Language),
                    ct);

                return Results.Accepted($"/api/report-files/{report.Id}", report);
            })
            .WithSummary("Request a report file (asynchronous: poll the report)");

        group.MapGet("/", async (int? page, int? pageSize, ICurrentUser user, ISender sender, CancellationToken ct) =>
                Results.Ok(await sender.Send(new GetReportFilesQuery(user.UserId, page ?? 1, pageSize ?? 20), ct)))
            .WithSummary("My report files, newest first");

        group.MapGet("/{id:guid}", async (Guid id, ICurrentUser user, ISender sender, CancellationToken ct) =>
                Results.Ok(await sender.Send(new GetReportFileQuery(user.UserId, id), ct)))
            .WithSummary("Get a report (Pending, Completed, Failed with a reason code, or Expired)");

        group.MapGet("/{id:guid}/content", async (Guid id, ICurrentUser user, ISender sender, HttpContext http, CancellationToken ct) =>
            {
                var content = await sender.Send(new GetReportContentQuery(user.UserId, id), ct);

                http.Response.Headers.CacheControl = "no-store";

                return Results.Stream(content.Content, content.ContentType, content.FileName);
            })
            .WithSummary("Download the file of a completed report");

        group.MapDelete("/{id:guid}", async (Guid id, ICurrentUser user, ISender sender, CancellationToken ct) =>
            {
                await sender.Send(new DeleteReportCommand(user.UserId, id), ct);
                return Results.NoContent();
            })
            .WithSummary("Delete a report and its file");

        return endpoints;
    }
}
