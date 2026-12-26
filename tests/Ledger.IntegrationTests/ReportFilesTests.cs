using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Reports.Application;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Reports.Infrastructure.Persistence;
using Ledger.Modules.Transactions.Contracts;
using MediatR;
using Microsoft.Extensions.DependencyInjection;

namespace Ledger.IntegrationTests;

/// <summary>Report files: requests, limits, ownership and late answers.</summary>
[Collection(LedgerCollection.Name)]
public partial class ReportFilesTests(LedgerApiFactory factory)
{
    private static string NewUser(string name) => $"{name}-{Guid.NewGuid():N}"[..20];

    private static object AuditRequest(DateTimeOffset? from = null, DateTimeOffset? to = null, string language = "en", params Guid[] walletIds)
        => new
        {
            type = "LedgerAudit",
            from = from ?? DateTimeOffset.UtcNow.AddDays(-30),
            to = to ?? DateTimeOffset.UtcNow.AddMinutes(1),
            timeZone = "Europe/Madrid",
            language,
            walletIds
        };

    [Fact]
    public async Task Requesting_a_report_answers_accepted_and_lists_it_first()
    {
        var (alice, _) = await UserAsync("alice");

        var first = await alice.PostJsonAsync("/api/report-files", AuditRequest(), HttpStatusCode.Accepted);
        var second = await alice.PostJsonAsync("/api/report-files", AuditRequest(language: "es"), HttpStatusCode.Accepted);

        Assert.Equal("Pending", first.GetProperty("status").GetString());
        Assert.StartsWith("ledger-audit-", first.GetProperty("fileName").GetString());

        var list = await alice.GetJsonAsync("/api/report-files?page=1&pageSize=10");
        Assert.Equal(2, list.GetProperty("totalCount").GetInt32());
        Assert.Equal(
            [second.GetProperty("id").GetGuid(), first.GetProperty("id").GetGuid()],
            list.GetProperty("items").EnumerateArray().Select(x => x.GetProperty("id").GetGuid()));
    }

    [Fact]
    public async Task Invalid_requests_are_refused()
    {
        var (alice, _) = await UserAsync("alice");
        var now = DateTimeOffset.UtcNow;

        Assert.Equal("report.period_too_long", await ErrorCodeAsync(await PostAsync(alice, AuditRequest(now.AddDays(-3 * 366 - 1), now))));
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(alice, AuditRequest(now, now.AddDays(-1)))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(alice, AuditRequest(language: "fr"))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(alice, new
        {
            type = "LedgerAudit", from = now.AddDays(-1), to = now, timeZone = "Mars/Olympus", language = "en"
        })).StatusCode);
        Assert.Equal(0, (await alice.GetJsonAsync("/api/report-files")).GetProperty("totalCount").GetInt32());
    }

    [Fact]
    public async Task Only_three_reports_can_be_in_progress()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var (bob, _) = await UserAsync("bob");
        var pending = await SeedAsync(aliceId);
        await SeedAsync(aliceId);
        await SeedAsync(aliceId);

        Assert.Equal("report.too_many_pending", await ErrorCodeAsync(await PostAsync(alice, AuditRequest())));

        // Somebody else's reports do not count, and finishing one makes room.
        await bob.PostJsonAsync("/api/report-files", AuditRequest(), HttpStatusCode.Accepted);
        await SendAsync(new FailReportCommand(pending, "report.test"));
        await alice.PostJsonAsync("/api/report-files", AuditRequest(), HttpStatusCode.Accepted);
    }

    [Fact]
    public async Task Requests_at_the_same_time_cannot_exceed_the_limit_together()
    {
        var (alice, aliceId) = await UserAsync("alice");
        await SeedAsync(aliceId);
        await SeedAsync(aliceId);

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ReportsDbContext>();
        await using var transaction = await dbContext.Database.BeginTransactionAsync();

        // Another request of the same user has counted its reports and is about to add the third one…
        await dbContext.LockOwnerAsync(aliceId, CancellationToken.None);
        var request = PostAsync(alice, AuditRequest());
        await Task.Delay(500);
        Assert.False(request.IsCompleted);

        // …so this one waits and finds the limit reached.
        dbContext.Reports.Add(NewReport(aliceId, DateTimeOffset.UtcNow));
        await dbContext.SaveChangesAsync();
        await transaction.CommitAsync();

        Assert.Equal("report.too_many_pending", await ErrorCodeAsync(await request));
    }

    [Fact]
    public async Task A_report_of_somebody_else_looks_like_one_that_does_not_exist()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var (bob, _) = await UserAsync("bob");
        var id = await SeedAsync(aliceId, completed: true);

        foreach (var path in new[] { $"/api/report-files/{id}", $"/api/report-files/{id}/content" })
            Assert.Equal(HttpStatusCode.NotFound, (await bob.GetAsync(path)).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await bob.DeleteAsync($"/api/report-files/{id}")).StatusCode);
        Assert.Equal(0, (await bob.GetJsonAsync("/api/report-files")).GetProperty("totalCount").GetInt32());

        var content = await alice.GetAsync($"/api/report-files/{id}/content");
        Assert.Equal(HttpStatusCode.OK, content.StatusCode);
        Assert.True(content.Headers.CacheControl!.NoStore);
        Assert.Equal("seeded", await content.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task A_pending_report_has_no_content()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var id = await SeedAsync(aliceId);

        Assert.Equal("report.not_ready", await ErrorCodeAsync(await alice.GetAsync($"/api/report-files/{id}/content")));
    }

    [Fact]
    public async Task Deleting_a_report_deletes_its_files()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var id = await SeedAsync(aliceId, completed: true);
        await StoreAsync(LedgerAuditData.KeyOf(id), "{}");

        Assert.Equal(HttpStatusCode.NoContent, (await alice.DeleteAsync($"/api/report-files/{id}")).StatusCode);

        Assert.Equal(HttpStatusCode.NotFound, (await alice.GetAsync($"/api/report-files/{id}")).StatusCode);
        Assert.False(await StoredAsync(ReportFile.FileKeyOf(id)));
        Assert.False(await StoredAsync(LedgerAuditData.KeyOf(id)));
    }

    [Fact]
    public async Task Late_answers_are_ignored_and_leave_no_files_behind()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var givenUp = await SeedAsync(aliceId);
        await SendAsync(new FailReportCommand(givenUp, ReportFailures.TimedOut));
        var deleted = Guid.NewGuid();

        foreach (var id in new[] { givenUp, deleted })
        {
            await StoreAsync(LedgerAuditData.KeyOf(id), "{}");
            await StoreAsync(ReportFile.FileKeyOf(id), "from an attempt that was not committed");

            await SendAsync(new CompleteReportCommand(id, LedgerAuditData.KeyOf(id), LedgerAuditData.CurrentSchemaVersion));
            await SendAsync(new FailReportCommand(id, "report.other"));

            Assert.False(await StoredAsync(LedgerAuditData.KeyOf(id)));
            Assert.False(await StoredAsync(ReportFile.FileKeyOf(id)));
        }

        var report = await alice.GetJsonAsync($"/api/report-files/{givenUp}");
        Assert.Equal("Failed", report.GetProperty("status").GetString());
        Assert.Equal(ReportFailures.TimedOut, report.GetProperty("failureReason").GetString());

        // A repeated answer to a completed report keeps its file.
        var completed = await SeedAsync(aliceId, completed: true);
        await SendAsync(new CompleteReportCommand(completed, LedgerAuditData.KeyOf(completed), LedgerAuditData.CurrentSchemaVersion));
        Assert.True(await StoredAsync(ReportFile.FileKeyOf(completed)));
    }

    private async Task<(HttpClient Client, Guid Id)> UserAsync(string name)
    {
        var client = factory.ClientFor(NewUser(name));
        return (client, (await client.GetJsonAsync("/api/me")).GetProperty("id").GetGuid());
    }

    private static Task<HttpResponseMessage> PostAsync(HttpClient client, object body)
        => client.PostAsJsonAsync("/api/report-files", body, ApiHelpers.Json);

    private static async Task<string?> ErrorCodeAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString();
    }

    /// <summary>A report written straight to the database: the ledger is never asked, so it stays as it is.</summary>
    private async Task<Guid> SeedAsync(Guid ownerId, bool completed = false, DateTimeOffset? createdAt = null)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ReportsDbContext>();
        var at = createdAt ?? DateTimeOffset.UtcNow;
        var report = NewReport(ownerId, at);

        if (completed)
        {
            await StoreAsync(ReportFile.FileKeyOf(report.Id), "seeded");
            report.Complete(ReportFile.FileKeyOf(report.Id), 6, at);
        }

        dbContext.Reports.Add(report);
        await dbContext.SaveChangesAsync();

        return report.Id;
    }

    private static ReportFile NewReport(Guid ownerId, DateTimeOffset at)
        => ReportFile.Request(ownerId, ReportType.LedgerAudit, at.AddDays(-30), at, TimeZoneInfo.Utc, "en", [], 0, at);

    private async Task SendAsync(IRequest command)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ISender>().Send(command);
    }

    private IObjectStorage Storage => factory.Services.GetRequiredService<IObjectStorage>();

    private Task StoreAsync(string key, string text)
        => Storage.PutAsync(key, new MemoryStream(Encoding.UTF8.GetBytes(text)), "text/plain", CancellationToken.None);

    private async Task<bool> StoredAsync(string key)
    {
        await using var stream = await Storage.OpenReadAsync(key, CancellationToken.None);
        return stream is not null;
    }
}
