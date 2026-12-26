using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace Ledger.IntegrationTests;

[Collection(LedgerCollection.Name)]
public class AnalysisTests(LedgerApiFactory factory)
{
    [Fact]
    public async Task Only_the_current_version_of_an_expense_counts()
    {
        var alice = await UserAsync("alice");
        var wallet = await WalletAsync(alice, "EUR");
        var food = (await alice.PostJsonAsync("/api/categories", new { name = "Food", type = "Expense" })).GetProperty("id").GetGuid();
        var day = Utc(2026, 3, 10);

        await alice.PostJsonAsync("/api/transactions/income", new { walletId = wallet, amount = 500, occurredAt = Utc(2026, 2, 1) });
        var edited = await alice.PostJsonAsync("/api/transactions/expense", new { walletId = wallet, amount = 40, categoryId = food, occurredAt = day });
        var deleted = await alice.PostJsonAsync("/api/transactions/expense", new { walletId = wallet, amount = 70, categoryId = food, occurredAt = day });

        await SendAsync(alice, HttpMethod.Put, $"/api/transactions/{Id(edited)}",
            new { walletId = wallet, amount = 25, categoryId = food, occurredAt = day, reason = "Wrong amount" });
        await SendAsync(alice, HttpMethod.Delete, $"/api/transactions/{Id(deleted)}", new { reason = "Duplicated" });

        var march = await alice.GetJsonAsync("/api/analysis?month=2026-03&currency=EUR&timeZone=UTC");

        Assert.False(march.GetProperty("isPartial").GetBoolean());
        Assert.Equal(31, march.GetProperty("comparedDays").GetInt32());
        Assert.Equal(25, Amount(march, "current", "expenses"));
        Assert.Equal(500, Amount(march, "previous", "income"));
        Assert.Equal(1, march.GetProperty("averageMonths").GetInt32());
        Assert.Equal(500, march.GetProperty("averageMonthlySavings").GetDecimal());

        var category = Assert.Single(march.GetProperty("categories").EnumerateArray());
        Assert.Equal(food, category.GetProperty("accountId").GetGuid());
        Assert.Equal(25, category.GetProperty("current").GetDecimal());
        Assert.Equal("2026-03", march.GetProperty("months").EnumerateArray().Last().GetProperty("month").GetString());

        // The same figures as the dashboard for the same month.
        var report = await ReportAsync(alice, "reports", Utc(2026, 3, 1), Utc(2026, 4, 1), "EUR");
        Assert.Equal(Amount(march, "current", "expenses"), report.GetProperty("totalExpenses").GetDecimal());
        Assert.Equal(Amount(march, "current", "income"), report.GetProperty("totalIncome").GetDecimal());
    }

    [Fact]
    public async Task Days_and_months_are_cut_in_the_time_zone_of_the_user()
    {
        var alice = await UserAsync("alice");
        var wallet = await WalletAsync(alice, "EUR");
        var madrid = TimeSpan.FromHours(2);

        // 23:30 of 30 April and 00:30 of 1 May in Madrid: both are 30 April in UTC.
        await SpendAsync(alice, wallet, 5, new DateTimeOffset(2026, 4, 30, 23, 30, 0, madrid));
        await SpendAsync(alice, wallet, 8, new DateTimeOffset(2026, 5, 1, 0, 30, 0, madrid));

        var april = await alice.GetJsonAsync("/api/analysis?month=2026-04&currency=EUR&timeZone=Europe/Madrid");
        var may = await alice.GetJsonAsync("/api/analysis?month=2026-05&currency=EUR&timeZone=Europe/Madrid");
        var aprilUtc = await alice.GetJsonAsync("/api/analysis?month=2026-04&currency=EUR&timeZone=UTC");

        Assert.Equal(5, Amount(april, "current", "expenses"));
        Assert.Equal(0, april.GetProperty("pace")[28].GetProperty("current").GetDecimal());
        Assert.Equal(5, april.GetProperty("pace")[29].GetProperty("current").GetDecimal());
        Assert.Equal(8, Amount(may, "current", "expenses"));
        Assert.Equal(8, may.GetProperty("pace")[0].GetProperty("current").GetDecimal());
        Assert.Equal(13, Amount(aprilUtc, "current", "expenses"));
    }

    [Fact]
    public async Task Currencies_and_users_do_not_mix()
    {
        var alice = await UserAsync("alice");
        var bob = await UserAsync("bob");
        var euros = await WalletAsync(alice, "EUR");
        var dollars = await WalletAsync(alice, "USD");
        var bobs = await WalletAsync(bob, "EUR");

        await SpendAsync(alice, euros, 10, Utc(2026, 3, 5));
        await SpendAsync(alice, dollars, 20, Utc(2026, 3, 5));
        await SpendAsync(alice, dollars, 1, Utc(2026, 3, 6));
        await SpendAsync(bob, bobs, 999, Utc(2026, 3, 5));

        var busiest = await alice.GetJsonAsync("/api/analysis?month=2026-03&timeZone=UTC");
        Assert.Equal("USD", busiest.GetProperty("currency").GetString());
        Assert.Equal(21, Amount(busiest, "current", "expenses"));
        Assert.Equal(["EUR", "USD"], busiest.GetProperty("currencies").EnumerateArray().Select(c => c.GetString()));

        var inEuros = await alice.GetJsonAsync("/api/analysis?month=2026-03&currency=EUR&timeZone=UTC");
        Assert.Equal(10, Amount(inEuros, "current", "expenses"));
    }

    [Fact]
    public async Task A_new_user_gets_an_empty_analysis_and_bad_months_are_refused()
    {
        var alice = await UserAsync("alice");

        var now = await alice.GetJsonAsync("/api/analysis?timeZone=Europe/Madrid");
        Assert.Equal(0, now.GetProperty("averageMonths").GetInt32());
        Assert.Equal(JsonValueKind.Null, now.GetProperty("average").ValueKind);
        Assert.Empty(now.GetProperty("categories").EnumerateArray());
        Assert.Equal(12, now.GetProperty("months").GetArrayLength());

        var future = DateTimeOffset.UtcNow.AddMonths(2).ToString("yyyy-MM");
        foreach (var month in new[] { future, "2026-13", "december", "2026-1" })
            Assert.Equal(HttpStatusCode.BadRequest, (await alice.GetAsync($"/api/analysis?month={month}")).StatusCode);
    }

    [Fact]
    public async Task Opening_figures_match_the_end_of_the_previous_period()
    {
        var alice = await UserAsync("alice");
        var wallet = await WalletAsync(alice, "EUR", 1000);
        var asset = (await alice.PostJsonAsync("/api/investments/assets",
            new { name = "Fund", symbol = "FND", type = "Fund", currency = "EUR" })).GetProperty("id").GetGuid();

        await SpendAsync(alice, wallet, 100, Utc(2026, 3, 20));
        var trade = await alice.PostJsonAsync("/api/investments/trades/buy",
            new { assetId = asset, quantity = 2, unitPrice = 100, walletId = wallet, occurredAt = Utc(2026, 3, 25) }, HttpStatusCode.Accepted);
        await ApiHelpers.EventuallyAsync(async () =>
            (await alice.GetJsonAsync($"/api/investments/trades/{Id(trade)}")).GetProperty("status").GetString() == "Completed"
                ? (object)true
                : null, "the purchase");
        await SpendAsync(alice, wallet, 50, Utc(2026, 4, 2));

        var march = await ReportAsync(alice, "reports", Utc(2026, 3, 1), Utc(2026, 4, 1), "EUR");
        var april = await ReportAsync(alice, "reports", Utc(2026, 4, 1), Utc(2026, 5, 1), "EUR");
        Assert.Equal(1000, march.GetProperty("openingNetWorth").GetDecimal());
        Assert.Equal(700, april.GetProperty("openingNetWorth").GetDecimal());
        Assert.Equal(Last(march, "netWorth"), april.GetProperty("openingNetWorth").GetDecimal());

        var marchFunds = await ReportAsync(alice, "investments/report", Utc(2026, 3, 1), Utc(2026, 4, 1), "EUR");
        var aprilFunds = await ReportAsync(alice, "investments/report", Utc(2026, 4, 1), Utc(2026, 5, 1), "EUR");
        Assert.Equal(0, marchFunds.GetProperty("openingValue").GetDecimal());
        Assert.Equal(200, aprilFunds.GetProperty("openingValue").GetDecimal());
        Assert.Equal(Last(marchFunds, "value"), aprilFunds.GetProperty("openingValue").GetDecimal());
        Assert.Equal(Last(marchFunds, "cost"), aprilFunds.GetProperty("openingCost").GetDecimal());
    }

    private async Task<HttpClient> UserAsync(string name)
    {
        var client = factory.ClientFor($"{name}-{Guid.NewGuid():N}");
        await client.GetJsonAsync("/api/me");
        return client;
    }

    private static async Task<Guid> WalletAsync(HttpClient client, string currency, decimal opening = 2000)
    {
        var id = Id(await client.PostJsonAsync("/api/wallets",
            new { name = $"Bank {currency}", currency, openingBalance = opening, openingBalanceAt = Utc(2026, 1, 1) }));

        await ApiHelpers.EventuallyAsync(async () =>
        {
            var wallet = await client.GetJsonAsync($"/api/wallets/{id}");
            return wallet.GetProperty("isReady").GetBoolean() && wallet.GetProperty("balance").GetDecimal() == opening ? (object)true : null;
        }, "the wallet to be ready");

        return id;
    }

    private static Task<JsonElement> SpendAsync(HttpClient client, Guid walletId, decimal amount, DateTimeOffset occurredAt)
        => client.PostJsonAsync("/api/transactions/expense", new { walletId, amount, occurredAt });

    private static async Task SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        for (var attempt = 1; ; attempt++)
        {
            var response = await client.SendAsync(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) });
            if (response.IsSuccessStatusCode) return;

            Assert.True(response.StatusCode == HttpStatusCode.ServiceUnavailable && attempt < 30,
                $"{method} {path}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync()}");
            await Task.Delay(300);
        }
    }

    private static Task<JsonElement> ReportAsync(HttpClient client, string path, DateTimeOffset from, DateTimeOffset next, string currency)
        => client.GetJsonAsync($"/api/{path}?from={Uri.EscapeDataString(from.ToString("O"))}" +
                               $"&to={Uri.EscapeDataString(next.AddMilliseconds(-1).ToString("O"))}&currency={currency}&timeZone=UTC");

    private static decimal Last(JsonElement report, string part)
        => report.GetProperty("buckets").EnumerateArray().Last().GetProperty(part).GetDecimal();

    private static decimal Amount(JsonElement analysis, string period, string part)
        => analysis.GetProperty(period).GetProperty(part).GetDecimal();

    private static Guid Id(JsonElement element) => element.GetProperty("id").GetGuid();

    private static DateTimeOffset Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, TimeSpan.Zero);
}
