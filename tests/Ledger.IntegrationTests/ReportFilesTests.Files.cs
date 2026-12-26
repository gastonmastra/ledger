using System.Net;
using System.Text.Json;
using ClosedXML.Excel;
using Ledger.Modules.Reports.Domain;
using Ledger.Modules.Reports.Infrastructure;
using Ledger.Modules.Transactions.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using static Ledger.IntegrationTests.ApiHelpers;

namespace Ledger.IntegrationTests;

/// <summary>From the request to the downloaded workbook, and the clean-up.</summary>
public partial class ReportFilesTests
{
    [Fact]
    public async Task An_audit_is_generated_downloaded_and_matches_the_wallets()
    {
        var (alice, _) = await UserAsync("alice");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        await alice.PostJsonAsync("/api/transactions/expense", new { walletId = bank, amount = 12.34m, description = "=1+1" });
        await EventuallyAsync(async () => await alice.WalletBalanceAsync(bank) == 87.66m ? (object)true : null, "the expense");

        var report = await FinishedAsync(alice, await alice.PostJsonAsync("/api/report-files", AuditRequest(), HttpStatusCode.Accepted));
        Assert.Equal("Completed", report.GetProperty("status").GetString());
        Assert.InRange(
            report.GetProperty("expiresAt").GetDateTimeOffset(), DateTimeOffset.UtcNow.AddDays(6.9), DateTimeOffset.UtcNow.AddDays(7));

        var response = await alice.GetAsync($"/api/report-files/{report.GetProperty("id").GetGuid()}/content");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(report.GetProperty("fileName").GetString(), response.Content.Headers.ContentDisposition!.FileName);

        var bytes = await response.Content.ReadAsByteArrayAsync();
        Assert.Equal(report.GetProperty("sizeBytes").GetInt64(), bytes.Length);

        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal((double)await alice.WalletBalanceAsync(bank), workbook.Worksheet("Summary").Cell("F8").GetDouble());
        Assert.Equal("=1+1", workbook.Worksheet("Movements").LastRowUsed()!.Cell(4).GetText());
        Assert.False(workbook.Worksheet("Movements").LastRowUsed()!.Cell(4).HasFormula);
    }

    [Fact]
    public async Task An_audit_of_a_wallet_of_somebody_else_fails()
    {
        var (alice, _) = await UserAsync("alice");
        var (bob, _) = await UserAsync("bob");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);

        var report = await FinishedAsync(
            bob, await bob.PostJsonAsync("/api/report-files", AuditRequest(walletIds: bank), HttpStatusCode.Accepted));

        Assert.Equal("Failed", report.GetProperty("status").GetString());
        Assert.Equal(LedgerAuditFailures.WalletNotFound, report.GetProperty("failureReason").GetString());
    }

    [Fact]
    public async Task The_clean_up_expires_reports_and_deletes_their_files()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var old = await SeedAsync(aliceId, completed: true, createdAt: DateTimeOffset.UtcNow.AddDays(-7).AddMinutes(-1));
        var recent = await SeedAsync(aliceId, completed: true);
        await StoreAsync(LedgerAuditData.KeyOf(recent), "{}");

        await CleanUpAsync();

        Assert.False(await StoredAsync(ReportFile.FileKeyOf(old)));
        Assert.Equal("Expired", (await alice.GetJsonAsync($"/api/report-files/{old}")).GetProperty("status").GetString());
        Assert.Equal("report.expired", await ErrorCodeAsync(await alice.GetAsync($"/api/report-files/{old}/content")));

        // The other one only loses the data it was made from.
        Assert.False(await StoredAsync(LedgerAuditData.KeyOf(recent)));
        Assert.Equal(HttpStatusCode.OK, (await alice.GetAsync($"/api/report-files/{recent}/content")).StatusCode);
    }

    [Fact]
    public async Task The_clean_up_gives_up_reports_that_nobody_answered()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var stuck = await SeedAsync(aliceId, createdAt: DateTimeOffset.UtcNow.AddMinutes(-11));
        var waiting = await SeedAsync(aliceId, createdAt: DateTimeOffset.UtcNow.AddMinutes(-9));
        await StoreAsync(LedgerAuditData.KeyOf(stuck), "{}");
        await StoreAsync(LedgerAuditData.KeyOf(waiting), "{}");

        await CleanUpAsync();

        var report = await alice.GetJsonAsync($"/api/report-files/{stuck}");
        Assert.Equal("Failed", report.GetProperty("status").GetString());
        Assert.Equal(ReportFailures.TimedOut, report.GetProperty("failureReason").GetString());
        Assert.False(await StoredAsync(LedgerAuditData.KeyOf(stuck)));

        Assert.Equal("Pending", (await alice.GetJsonAsync($"/api/report-files/{waiting}")).GetProperty("status").GetString());
        Assert.True(await StoredAsync(LedgerAuditData.KeyOf(waiting)));
    }

    private Task CleanUpAsync()
        => factory.Services.GetServices<IHostedService>().OfType<ReportCleanupRunner>().Single()
            .RunOnceAsync(DateTimeOffset.UtcNow, CancellationToken.None);

    private static async Task<JsonElement> FinishedAsync(HttpClient client, JsonElement report)
        => await EventuallyAsync<JsonElement?>(async () =>
        {
            var current = await client.GetJsonAsync($"/api/report-files/{report.GetProperty("id").GetGuid()}");
            return current.GetProperty("status").GetString() == "Pending" ? null : current;
        }, "the report") ?? default;
}
