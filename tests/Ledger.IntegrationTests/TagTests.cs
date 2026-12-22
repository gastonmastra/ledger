using System.Net;
using System.Text.Json;
using static Ledger.IntegrationTests.ApiHelpers;

namespace Ledger.IntegrationTests;

/// <summary>Private tags on income, expenses and splits.</summary>
public partial class LedgerEditsTests
{
    [Fact]
    public async Task Tags_show_what_a_trip_cost_me_survive_edits_and_are_private()
    {
        var (alice, bob, aliceId, bobId, bobForAlice) = await LinkedPairAsync();
        var bank = await alice.CreateReadyWalletAsync("Bank", "EUR", 500);

        var rome = (await alice.PostJsonAsync("/api/tags", new { name = " Rome " })).GetProperty("id").GetGuid();
        await AssertRefusedAsync(Raw(alice, HttpMethod.Post, "/api/tags", new { name = "rome" }), "tag.duplicate");

        // A museum only for me and a dinner split with Bob: the trip cost me 20 + 30.
        var museum = (await alice.PostJsonAsync("/api/transactions/expense",
            new { walletId = bank, amount = 20, description = "Museum", tagIds = new[] { rome } })).GetProperty("id").GetGuid();
        var split = await EventuallyAsync<JsonElement?>(async () =>
        {
            var response = await Raw(alice, HttpMethod.Post, "/api/debts/splits", new
            {
                total = 60,
                currency = "EUR",
                method = "Equal",
                description = "Dinner",
                payers = new[] { new { personId = aliceId, amount = 60, walletId = bank } },
                participants = new[] { new { personId = aliceId }, new { personId = bobId } },
                tagIds = new[] { rome }
            });
            return response.StatusCode == HttpStatusCode.Accepted ? await ReadAsync(response) : null;
        }, "the split to be accepted");
        Assert.Equal("Completed", (await alice.CompletedOperationAsync(split!.Value)).GetProperty("status").GetString());

        async Task<(int Count, decimal Expenses)> TripAsync()
        {
            var tag = (await alice.GetJsonAsync("/api/tags")).EnumerateArray().Single();
            return (tag.GetProperty("count").GetInt32(),
                tag.GetProperty("totals").EnumerateArray().Sum(t => t.GetProperty("expenses").GetDecimal()));
        }

        Assert.Equal((2, 50m), await TripAsync());
        Assert.Equal(["Dinner", "Museum"], (await alice.GetJsonAsync($"/api/transactions?tagId={rome}")).GetProperty("items")
            .EnumerateArray().Select(t => t.GetProperty("description").GetString()).Order());

        // Nobody else sees or uses it.
        Assert.Empty((await bob.GetJsonAsync("/api/tags")).EnumerateArray());
        Assert.Empty((await bob.GetJsonAsync($"/api/transactions?tagId={rome}")).GetProperty("items").EnumerateArray());
        var bobs = (await bob.GetJsonAsync("/api/transactions")).GetProperty("items").EnumerateArray()
            .Single(t => t.GetProperty("description").GetString() == "Dinner");
        Assert.Empty(bobs.GetProperty("tags").EnumerateArray());
        await AssertRefusedAsync(Raw(bob, HttpMethod.Put, $"/api/transactions/{bobs.GetProperty("id").GetGuid()}/tags",
            new { tagIds = new[] { rome } }), "tag.unknown");

        // An edit keeps it; it is counted once.
        var edited = await Send(alice, HttpMethod.Put, $"/api/transactions/{museum}",
            new { walletId = bank, amount = 25, occurredAt = DateTimeOffset.UtcNow, description = "Museum", reason = "It was 25" });
        Assert.Equal((2, 55m), await TripAsync());

        var museumId = edited.GetProperty("id").GetGuid();
        (await Raw(alice, HttpMethod.Put, $"/api/transactions/{museumId}/tags", new { tagIds = Array.Empty<Guid>() })).EnsureSuccessStatusCode();
        Assert.Equal((1, 30m), await TripAsync());

        // Deleting the tag leaves the transactions alone.
        (await Raw(alice, HttpMethod.Delete, $"/api/tags/{rome}", new { })).EnsureSuccessStatusCode();
        Assert.Empty((await alice.GetJsonAsync("/api/tags")).EnumerateArray());
        await BalanceAsync(alice, bank, 415);
    }
}
