using System.Net;
using System.Text.Json;
using static Ledger.IntegrationTests.ApiHelpers;

namespace Ledger.IntegrationTests;

/// <summary>Debts that will not be paid: an expense of the creditor and income of the debtor, without touching a wallet.</summary>
public partial class LedgerEditsTests
{
    private static async Task WaitTotalsAsync(HttpClient client, decimal owedToMe, decimal iOwe)
        => await EventuallyAsync(async () =>
        {
            var totals = await client.TotalsAsync("EUR");
            return (totals.GetProperty("owedToMe").GetDecimal(), totals.GetProperty("iOwe").GetDecimal()) == (owedToMe, iOwe)
                ? (object)true
                : null;
        }, $"the ledger to show {owedToMe} / {iOwe}");

    private static async Task<List<JsonElement>> DebtsAsync(HttpClient client, bool includeSettled = false)
        => (await client.GetJsonAsync($"/api/debts?includeSettled={includeSettled}")).GetProperty("debts").EnumerateArray().ToList();

    [Fact]
    public async Task Cancelling_what_is_left_of_a_debt_is_an_expense_and_does_not_touch_the_wallet()
    {
        var alice = factory.ClientFor(NewUser("alice"));
        await alice.GetJsonAsync("/api/me");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        var sofi = (await alice.PostJsonAsync("/api/contacts", new { name = "Sofi" })).GetProperty("id").GetGuid();

        var loan = await alice.PostJsonAsync("/api/debts/loans",
            new { contactId = sofi, walletId = bank, amount = 50, occurredAt = DateTimeOffset.UtcNow.AddDays(-5) }, HttpStatusCode.Accepted);
        await alice.CompletedOperationAsync(loan);
        var payment = await alice.PostJsonAsync("/api/debts/payments",
            new { contactId = sofi, currency = "EUR", direction = "TheyPaidMe", amount = 20, walletId = bank, occurredAt = DateTimeOffset.UtcNow.AddDays(-3) },
            HttpStatusCode.Accepted);
        await alice.CompletedOperationAsync(payment);
        await BalanceAsync(alice, bank, 70);

        var debt = Assert.Single(await DebtsAsync(alice));
        Assert.True(debt.GetProperty("canCancel").GetBoolean());
        var debtId = debt.GetProperty("id").GetGuid();

        var cancelled = await alice.PostJsonAsync($"/api/debts/{debtId}/cancel", new { description = "Never mind" }, HttpStatusCode.Accepted);
        var details = await alice.CompletedOperationAsync(cancelled);
        var cancellationId = cancelled.GetProperty("id").GetGuid();
        Assert.Equal(("Completed", "DebtCancellation", 30m), (
            details.GetProperty("status").GetString(), details.GetProperty("kind").GetString(), details.GetProperty("total").GetDecimal()));

        await WaitTotalsAsync(alice, 0, 0);
        await BalanceAsync(alice, bank, 70);
        Assert.Equal(30, (await ReportAsync(alice)).GetProperty("totalExpenses").GetDecimal());
        Assert.Empty(await DebtsAsync(alice));

        var settled = Assert.Single(await DebtsAsync(alice, includeSettled: true));
        Assert.Equal(("Settled", 20m, 30m, 0m, false), (
            settled.GetProperty("status").GetString(),
            settled.GetProperty("paid").GetDecimal(),
            settled.GetProperty("cancelled").GetDecimal(),
            settled.GetProperty("remaining").GetDecimal(),
            settled.GetProperty("canCancel").GetBoolean()));
        Assert.Equal(["Settlement", "DebtCancellation"], (await alice.GetJsonAsync($"/api/debts/{debtId}/payments"))
            .EnumerateArray().Select(p => p.GetProperty("kind").GetString()));

        // Nothing is left to cancel, and the loan is blocked like a paid one.
        await AssertRefusedAsync(Raw(alice, HttpMethod.Post, $"/api/debts/{debtId}/cancel", new { }), "debt.nothing_to_cancel");
        await AssertRefusedAsync(Raw(alice, HttpMethod.Delete, $"/api/debts/operations/{loan.GetProperty("id").GetGuid()}", new { reason = "x" }),
            "debt.settled");

        // Its date and text can change, not its amount.
        await AssertRefusedAsync(Raw(alice, HttpMethod.Put, $"/api/debts/operations/{cancellationId}",
            new { amount = 10, occurredAt = DateTimeOffset.UtcNow, reason = "x" }), "debt.cancel_amount");
        await Send(alice, HttpMethod.Put, $"/api/debts/operations/{cancellationId}",
            new { occurredAt = DateTimeOffset.UtcNow.AddDays(-1), description = "A present", reason = "Better text" });
        var v2 = await WaitAppliedAsync(alice, cancellationId);
        await WaitTotalsAsync(alice, 0, 0);
        Assert.Equal(30, (await ReportAsync(alice)).GetProperty("totalExpenses").GetDecimal());
        Assert.Empty(await DebtsAsync(alice));

        // Deleting it: the 30 are owed again and it is not an expense anymore.
        await Send(alice, HttpMethod.Delete, $"/api/debts/operations/{v2}", new { reason = "She will pay" });
        await WaitAppliedAsync(alice, v2);
        await WaitTotalsAsync(alice, 30, 0);
        await BalanceAsync(alice, bank, 70);
        Assert.Equal(0, (await ReportAsync(alice)).GetProperty("totalExpenses").GetDecimal());
        Assert.Equal(30, Assert.Single(await DebtsAsync(alice)).GetProperty("remaining").GetDecimal());
        await AssertRefusedAsync(Raw(alice, HttpMethod.Post, $"/api/debts/operations/{v2}/restore", new { reason = "x" }), "operation.not_restorable");
    }

    [Fact]
    public async Task Only_what_did_not_cancel_out_is_cancelled_and_a_contact_without_an_account_can_forgive_me()
    {
        var alice = factory.ClientFor(NewUser("alice"));
        await alice.GetJsonAsync("/api/me");
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        var carl = (await alice.PostJsonAsync("/api/contacts", new { name = "Carl" })).GetProperty("id").GetGuid();

        // Carl owes me 15 and I owe him 40: 25 are left, and he forgives them.
        await alice.CompletedOperationAsync(await alice.PostJsonAsync("/api/debts/loans",
            new { contactId = carl, walletId = bank, amount = 15, occurredAt = DateTimeOffset.UtcNow.AddDays(-5) }, HttpStatusCode.Accepted));
        await alice.CompletedOperationAsync(await alice.PostJsonAsync("/api/debts/initial",
            new { contactId = carl, direction = "IOwe", amount = 40, currency = "EUR", occurredAt = DateTimeOffset.UtcNow.AddDays(-4) },
            HttpStatusCode.Accepted));
        await WaitTotalsAsync(alice, 0, 25);

        var debt = Assert.Single(await DebtsAsync(alice));
        var cancelled = await alice.CompletedOperationAsync(await alice.PostJsonAsync(
            $"/api/debts/{debt.GetProperty("id").GetGuid()}/cancel", new { }, HttpStatusCode.Accepted));

        Assert.Equal(25, cancelled.GetProperty("total").GetDecimal());
        await WaitTotalsAsync(alice, 0, 0);
        await BalanceAsync(alice, bank, 85);
        Assert.Equal(25, (await ReportAsync(alice)).GetProperty("totalIncome").GetDecimal());
        Assert.Empty(await DebtsAsync(alice));
    }

    [Fact]
    public async Task A_cancelled_debt_closes_for_a_linked_user_at_once_and_only_the_creditor_can_cancel_it()
    {
        var (alice, bob, _, _, bobForAlice) = await LinkedPairAsync();
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 100);
        var bobBank = await bob.CreateReadyWalletAsync("Bank", "EUR", 10);

        var loan = await EventuallyAsync<JsonElement?>(async () =>
        {
            var response = await Raw(alice, HttpMethod.Post, "/api/debts/loans",
                new { contactId = bobForAlice, walletId = bank, amount = 40, occurredAt = DateTimeOffset.UtcNow.AddDays(-5) });
            return response.StatusCode == HttpStatusCode.Accepted ? await ReadAsync(response) : null;
        }, "the loan to be accepted");
        await alice.CompletedOperationAsync(loan!.Value);
        await WaitTotalsAsync(bob, 0, 40);

        var debtId = Assert.Single(await DebtsAsync(bob)).GetProperty("id").GetGuid();
        await EventuallyAsync(async () =>
            await CodeAsync(await Raw(bob, HttpMethod.Post, $"/api/debts/{debtId}/cancel", new { })) == "debt.cancel_creditor_only"
                ? (object)true
                : null, "Bob to be refused");
        Assert.False(Assert.Single(await DebtsAsync(bob)).GetProperty("canCancel").GetBoolean());

        var cancelled = await alice.PostJsonAsync($"/api/debts/{debtId}/cancel", new { }, HttpStatusCode.Accepted);
        Assert.Equal("Completed", (await alice.CompletedOperationAsync(cancelled)).GetProperty("status").GetString());
        var cancellationId = cancelled.GetProperty("id").GetGuid();

        await WaitTotalsAsync(alice, 0, 0);
        await WaitTotalsAsync(bob, 0, 0);
        Assert.Equal(40, (await ReportAsync(alice)).GetProperty("totalExpenses").GetDecimal());
        Assert.Equal(40, (await ReportAsync(bob)).GetProperty("totalIncome").GetDecimal());
        await BalanceAsync(alice, bank, 60);
        await BalanceAsync(bob, bobBank, 10);

        // Taking it back is a change of something shared: Bob has to accept it.
        var change = await Send(alice, HttpMethod.Delete, $"/api/debts/operations/{cancellationId}", new { reason = "I changed my mind" });
        Assert.Equal("Pending", change.GetProperty("status").GetString());
        await WaitTotalsAsync(bob, 0, 0);
        await Send(bob, HttpMethod.Post, $"/api/debts/changes/{change.GetProperty("changeId").GetGuid()}/accept", new { });
        await WaitAppliedAsync(alice, cancellationId);
        await WaitTotalsAsync(alice, 40, 0);
        await WaitTotalsAsync(bob, 0, 40);
    }

    private static async Task<string?> CodeAsync(HttpResponseMessage response)
        => (await ReadAsync(response)).TryGetProperty("code", out var code) ? code.GetString() : null;
}
