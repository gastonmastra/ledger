using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Infrastructure.Messaging;
using Ledger.Modules.Transactions.Application.Queries;
using Ledger.Modules.Transactions.Contracts;
using Ledger.Modules.Transactions.Infrastructure.Persistence;
using MassTransit;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using static Ledger.IntegrationTests.ApiHelpers;

namespace Ledger.IntegrationTests;

/// <summary>The data the ledger prepares for an audit report: wallets, movements and changes.</summary>
[Collection(LedgerCollection.Name)]
public class LedgerAuditTests(LedgerApiFactory factory)
{
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    [Fact]
    public async Task Current_versions_with_running_balances_and_the_history_of_every_change()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        var food = (await alice.PostJsonAsync("/api/categories", new { name = "Food", type = "Expense" })).GetProperty("id").GetGuid();

        await ExpenseAsync(alice, bank, 7, Now.AddDays(-1), "Kept", food);
        var edited = await ExpenseAsync(alice, bank, 30, Now.AddHours(-3), "Typo");
        await ReviseAsync(alice, edited, bank, 50, Now.AddHours(-3), "Groceries", "Wrong amount");
        var deleted = await ExpenseAsync(alice, bank, 20, Now.AddHours(-2), "Duplicated");
        await DeleteAsync(alice, deleted, "Twice");

        // The opening balance is dated when the wallet was created: move it before the expenses.
        await SendAsync(alice, HttpMethod.Put, "/api/transactions/opening-balance",
            new { walletId = bank, amount = 100, reason = "Earlier", occurredAt = Now.AddDays(-10) });
        await BalanceAsync(alice, bank, 43);

        var data = await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow);

        var wallet = Assert.Single(data.Wallets);
        Assert.Equal((100m, 0m, 57m, 43m), (wallet.OpeningBalance, wallet.Inflow, wallet.Outflow, wallet.ClosingBalance));
        Assert.Equal(await alice.WalletBalanceAsync(bank), wallet.ClosingBalance);

        Assert.Equal(
            [("Kept", -7m, 93m), ("Groceries", -50m, 43m)],
            data.Movements.Select(m => (m.Description!, m.Amount, m.Balance!.Value)));
        Assert.Equal(new LedgerAuditAccount("Food", "Category"), Assert.Single(data.Movements[0].Categories));
        Assert.Equal("Uncategorized", Assert.Single(data.Movements[1].Categories).Purpose);

        // The new opening balance is before the period, but the one it replaced was in it.
        var opening = Assert.Single(data.Changes, c => c is { Kind: "OpeningBalance", Status: "Current" });
        Assert.Equal(
            ["Changed", "Reversal", "Current"],
            data.Changes.Where(c => c.EntryId == opening.EntryId).Select(c => c.Status));
        Assert.Equal(
            ["Changed", "Reversal", "Current"],
            data.Changes.Where(c => c.EntryId == edited).Select(c => c.Status));
        var removed = data.Changes.Where(c => c.EntryId == deleted).ToList();
        Assert.Equal(["Deleted", "Reversal"], removed.Select(c => c.Status));
        Assert.Equal(("Delete", "Twice", true), (removed[1].Action, removed[1].Reason, removed[1].ChangedByMe));
        Assert.All(data.Changes, c => Assert.Equal(0, c.Amounts.Sum(a => a.Amount)));
        Assert.DoesNotContain(data.Changes, c => c.Description == "Kept");
    }

    [Fact]
    public async Task An_edit_that_moves_an_expense_out_of_the_period_leaves_it_only_in_the_history()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        await SendAsync(alice, HttpMethod.Put, "/api/transactions/opening-balance",
            new { walletId = bank, amount = 100, reason = "Earlier", occurredAt = Now.AddDays(-60) });

        var expense = await ExpenseAsync(alice, bank, 30, Now.AddDays(-5), "Dinner");
        await ReviseAsync(alice, expense, bank, 30, Now.AddDays(-40), "Dinner", "It was last month");
        await BalanceAsync(alice, bank, 70);

        // The period it left: not a movement anymore, but its money is already missing at the start.
        var left = await PrepareAsync(aliceId, Now.AddDays(-10), DateTimeOffset.UtcNow);
        Assert.Empty(left.Movements);
        Assert.Equal((70m, 70m), (left.Wallets[0].OpeningBalance, left.Wallets[0].ClosingBalance));
        Assert.Equal(["Changed", "Reversal", "Current"], left.Changes.Where(c => c.EntryId == expense).Select(c => c.Status));

        // The period it moved to.
        var entered = await PrepareAsync(aliceId, Now.AddDays(-50), Now.AddDays(-30));
        Assert.Equal((-30m, 70m), (Assert.Single(entered.Movements).Amount, entered.Movements[0].Balance));
        Assert.Equal((100m, 70m), (entered.Wallets[0].OpeningBalance, entered.Wallets[0].ClosingBalance));
        Assert.Equal(3, entered.Changes.Count(c => c.EntryId == expense));

        // Neither: no trace of it.
        Assert.Empty((await PrepareAsync(aliceId, Now.AddDays(-30), Now.AddDays(-20))).Changes);
    }

    [Fact]
    public async Task A_transfer_between_currencies_has_two_rows_and_a_wallet_filter_keeps_one()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var euros = await alice.CreateReadyWalletAsync("Euros", "EUR", 100);
        var dollars = await alice.CreateReadyWalletAsync("Dollars", "USD", 10);
        var other = await alice.CreateReadyWalletAsync("Other", "EUR", 50);

        await alice.PostJsonAsync("/api/transactions/transfer",
            new { fromWalletId = euros, toWalletId = dollars, amount = 40, receivedAmount = 44, description = "Trip" });
        var moved = await ExpenseAsync(alice, euros, 5, DateTimeOffset.UtcNow, "Moved");
        await ReviseAsync(alice, moved, other, 5, DateTimeOffset.UtcNow, "Moved", "Paid with the other");
        await BalanceAsync(alice, euros, 60);
        await BalanceAsync(alice, other, 45);

        var all = await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow);
        Assert.Equal(
            [("Euros", -40m, "EUR", 60m), ("Dollars", 44m, "USD", 54m)],
            all.Movements.Where(m => m.Description == "Trip").Select(m => (m.WalletName!, m.Amount, m.Currency, m.Balance!.Value)));
        Assert.Equal(3, all.Wallets.Count);

        var filtered = await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow, dollars);
        Assert.Equal("Dollars", Assert.Single(filtered.Wallets).Name);
        Assert.All(filtered.Movements, m => Assert.Equal(dollars, m.WalletId));
        Assert.Equal(54, filtered.Wallets[0].ClosingBalance);
        Assert.Empty(filtered.Changes);

        // An expense moved to another wallet is in the history of both.
        foreach (var wallet in new[] { euros, other })
            Assert.Equal(3, (await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow, wallet)).Changes.Count);
    }

    [Fact]
    public async Task Movements_without_wallet_are_listed_unless_wallets_are_chosen()
    {
        var (alice, aliceId) = await UserAsync("alice");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        var sofi = (await alice.PostJsonAsync("/api/contacts", new { name = "Sofi" })).GetProperty("id").GetGuid();
        await alice.CompletedOperationAsync(await alice.PostJsonAsync("/api/debts/initial",
            new { contactId = sofi, direction = "IOwe", amount = 25, currency = "EUR", description = "Old debt" }, HttpStatusCode.Accepted));

        var all = await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow);
        var debt = Assert.Single(all.Movements, m => m.WalletId is null);
        Assert.Equal((-25m, "EUR", null), (debt.Amount, debt.Currency, debt.Balance));
        Assert.Equal("Sofi", Assert.Single(debt.People));
        Assert.Equal(100, all.Wallets[0].ClosingBalance);

        Assert.DoesNotContain(
            (await PrepareAsync(aliceId, Now.AddDays(-5), DateTimeOffset.UtcNow, bank)).Movements, m => m.WalletId is null);
    }

    [Fact]
    public async Task Wallets_of_somebody_else_are_refused()
    {
        var (alice, _) = await UserAsync("alice");
        var (_, bobId) = await UserAsync("bob");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);

        var result = await SendAsync(bobId, Guid.NewGuid(), Now.AddDays(-5), DateTimeOffset.UtcNow, bank);

        Assert.Null(result.ObjectKey);
        Assert.Equal(LedgerAuditFailures.WalletNotFound, result.FailureReason);
    }

    [Fact]
    public async Task The_same_message_twice_is_answered_once()
    {
        var (_, aliceId) = await UserAsync("alice");
        var reportId = Guid.NewGuid();
        var messageId = Guid.NewGuid();
        var bus = factory.Services.GetRequiredService<IBus>();

        for (var i = 0; i < 2; i++)
        {
            await bus.Publish(
                new LedgerAuditDataRequested(reportId, aliceId, Now.AddDays(-5), Now, []),
                context => context.MessageId = messageId);
        }

        await EventuallyAsync(async () => await AnswersAsync(reportId) > 0 ? (object)true : null, "the answer");
        await Task.Delay(1000);

        Assert.Equal(1, await AnswersAsync(reportId));
    }

    private async Task<int> AnswersAsync(Guid reportId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<TransactionsDbContext>();
        var types = await dbContext.Set<OutboxMessage>().AsNoTracking()
            .Where(x => x.Type.Contains(nameof(LedgerAuditDataReady)))
            .Select(x => x.Content)
            .ToListAsync();

        return types.Count(content => content.Contains(reportId.ToString()));
    }

    private async Task<LedgerAuditData> PrepareAsync(Guid userId, DateTimeOffset from, DateTimeOffset to, params Guid[] wallets)
    {
        var result = await SendAsync(userId, Guid.NewGuid(), from, to, wallets);
        await using var json = await factory.Services.GetRequiredService<IObjectStorage>()
            .OpenReadAsync(result.ObjectKey!, CancellationToken.None);

        return (await JsonSerializer.DeserializeAsync<LedgerAuditData>(json!, JsonSerializerOptions.Web))!;
    }

    private async Task<LedgerAuditResult> SendAsync(Guid userId, Guid reportId, DateTimeOffset from, DateTimeOffset to, params Guid[] wallets)
    {
        await using var scope = factory.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<ISender>().Send(
            new PrepareLedgerAuditCommand(new LedgerAuditDataRequested(reportId, userId, from, to, wallets)));
    }

    private async Task<(HttpClient Client, Guid Id)> UserAsync(string name)
    {
        var client = factory.ClientFor($"{name}-{Guid.NewGuid():N}"[..20]);
        return (client, (await client.GetJsonAsync("/api/me")).GetProperty("id").GetGuid());
    }

    private static async Task<Guid> ExpenseAsync(
        HttpClient client, Guid walletId, decimal amount, DateTimeOffset at, string description, Guid? categoryId = null)
        => (await client.PostJsonAsync("/api/transactions/expense", new { walletId, amount, occurredAt = at, description, categoryId }))
            .GetProperty("id").GetGuid();

    private static Task ReviseAsync(
        HttpClient client, Guid id, Guid walletId, decimal amount, DateTimeOffset at, string description, string reason)
        => SendAsync(client, HttpMethod.Put, $"/api/transactions/{id}", new { walletId, amount, occurredAt = at, description, reason });

    private static Task DeleteAsync(HttpClient client, Guid id, string reason)
        => SendAsync(client, HttpMethod.Delete, $"/api/transactions/{id}", new { reason });

    private static async Task SendAsync(HttpClient client, HttpMethod method, string path, object body)
    {
        var response = await client.SendAsync(new HttpRequestMessage(method, path) { Content = JsonContent.Create(body, options: Json) });
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
    }

    private static Task BalanceAsync(HttpClient client, Guid wallet, decimal expected)
        => EventuallyAsync(async () => await client.WalletBalanceAsync(wallet) == expected ? (object)true : null, $"a balance of {expected}");
}
