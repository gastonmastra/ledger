using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using static Ledger.IntegrationTests.ApiHelpers;

namespace Ledger.IntegrationTests;

/// <summary>Groups that existed before they were removed become debts between people and a tag, once, at startup.</summary>
public partial class LedgerEditsTests
{
    [Fact]
    public async Task An_old_group_becomes_debts_between_its_members_and_a_tag_for_each()
    {
        var (alice, bob, aliceId, bobId, bobForAlice) = await LinkedPairAsync();
        var aliceBank = await alice.CreateReadyWalletAsync("Bank", "EUR", 500);
        var bobBank = await bob.CreateReadyWalletAsync("Bank", "EUR", 500);
        var carl = await alice.PostJsonAsync("/api/contacts", new { name = "Carl" });
        var carlId = carl.GetProperty("personId").GetGuid();
        var carlForAlice = carl.GetProperty("id").GetGuid();

        async Task<Guid> SplitAsync(HttpClient who, string description, decimal total, Guid payer, Guid wallet, params Guid[] people)
        {
            var accepted = await EventuallyAsync<JsonElement?>(async () =>
            {
                var response = await Raw(who, HttpMethod.Post, "/api/debts/splits", new
                {
                    total, currency = "EUR", method = "Equal", description, occurredAt = DateTimeOffset.UtcNow.AddDays(-10),
                    payers = new[] { new { personId = payer, amount = total, walletId = wallet } },
                    participants = people.Select(p => new { personId = p })
                });
                return response.StatusCode == HttpStatusCode.Accepted ? await ReadAsync(response) : null;
            }, $"{description} to be accepted");
            await who.CompletedOperationAsync(accepted!.Value);
            return accepted.Value.GetProperty("id").GetGuid();
        }

        // Alice is owed 80 for the hotel and owes 15 for the museum: Carl owes her 40 and Bob 25.
        var hotel = await SplitAsync(alice, "Hotel", 120, aliceId, aliceBank, aliceId, bobId, carlId);
        var museum = await SplitAsync(bob, "Museum", 30, bobId, bobBank, aliceId, bobId);

        // Outside the group they owe each other 10 and 4.
        foreach (var (direction, amount) in new[] { ("TheyOweMe", 10), ("IOwe", 4) })
            await alice.CompletedOperationAsync(await alice.PostJsonAsync("/api/debts/initial",
                new { contactId = bobForAlice, direction, amount, currency = "EUR" }, HttpStatusCode.Accepted));

        // Bob was asked to accept a change of the hotel.
        await Send(alice, HttpMethod.Put, $"/api/debts/operations/{hotel}", new
        {
            amount = 90, currency = "EUR", method = "Equal", description = "Hotel", occurredAt = DateTimeOffset.UtcNow.AddDays(-10),
            payers = new[] { new { personId = aliceId, amount = 90, walletId = aliceBank } },
            participants = new[] { new { personId = aliceId }, new { personId = bobId }, new { personId = carlId } },
            reason = "Discount"
        });

        var before = await alice.TotalsAsync("EUR");
        Assert.Equal(71, before.GetProperty("owedToMe").GetDecimal());
        await TurnIntoGroupAsync(Guid.NewGuid(), "Rome", [hotel, museum],
            [(aliceId, "Alice", aliceId), (bobId, "Bob", bobId), (carlId, "Carl", null)]);

        // Starting the API converts it.
        await using (var upgraded = factory.WithWebHostBuilder(_ => { }))
        {
            _ = upgraded.Server;

            await EventuallyAsync(async () =>
            {
                var people = (await alice.GetJsonAsync("/api/debts")).GetProperty("byContact").EnumerateArray()
                    .ToDictionary(c => c.GetProperty("personId").GetGuid(), c => c.GetProperty("net").GetDecimal());
                return people.GetValueOrDefault(bobId) == 31 && people.GetValueOrDefault(carlId) == 40 ? (object)true : null;
            }, "the debts between people");
        }

        // The books agree, nothing was gained or lost, and nobody owes a group anymore.
        foreach (var (who, owedToMe, iOwe) in new[] { (alice, 71m, 0m), (bob, 0m, 31m) })
        {
            await EventuallyAsync(async () =>
            {
                var summary = await who.GetJsonAsync("/api/summary");
                var totals = summary.GetProperty("totals").EnumerateArray().Single(t => t.GetProperty("currency").GetString() == "EUR");
                return totals.GetProperty("owedToMe").GetDecimal() == owedToMe
                       && totals.GetProperty("iOwe").GetDecimal() == iOwe
                       && summary.GetProperty("counterparties").EnumerateArray().All(c => c.GetProperty("kind").GetString() == "Contact"
                                                                                        || c.GetProperty("net").GetDecimal() == 0)
                    ? (object)true : null;
            }, "the books to leave the group");

            // Each of them sees what the trip cost them: 40 of the hotel and 15 of the museum.
            var tag = Assert.Single((await who.GetJsonAsync("/api/tags")).EnumerateArray());
            Assert.Equal("Rome", tag.GetProperty("name").GetString());
            Assert.Equal(2, tag.GetProperty("count").GetInt32());
            Assert.Equal(55, tag.GetProperty("totals").EnumerateArray().Single().GetProperty("expenses").GetDecimal());
        }

        Assert.Equal(before.GetProperty("net").GetDecimal(), (await alice.TotalsAsync("EUR")).GetProperty("net").GetDecimal());

        // Its expenses are still there but cannot change; the change that was waiting did not happen.
        var old = await alice.GetJsonAsync($"/api/debts/operations/{hotel}");
        Assert.Equal((120m, "Rome", "operation.group_closed"), (old.GetProperty("total").GetDecimal(),
            old.GetProperty("groupName").GetString(), old.GetProperty("blockedReason").GetString()));
        Assert.Empty((await bob.GetJsonAsync("/api/debts/changes")).EnumerateArray());
        await AssertRefusedAsync(Raw(alice, HttpMethod.Delete, $"/api/debts/operations/{hotel}", new { reason = "x" }), "operation.group_closed");

        // Starting again changes nothing.
        await using (var restarted = factory.WithWebHostBuilder(_ => { }))
        {
            _ = restarted.Server;
            await Task.Delay(2000);
        }

        Assert.Single((await alice.GetJsonAsync("/api/tags")).EnumerateArray());
        Assert.Equal(71, (await alice.TotalsAsync("EUR")).GetProperty("owedToMe").GetDecimal());

        // What started all this: recording the payment leaves nothing owed.
        foreach (var (contactId, amount) in new[] { (bobForAlice, 31), (carlForAlice, 40) })
            Assert.Equal("Completed", (await alice.CompletedOperationAsync(await alice.PostJsonAsync("/api/debts/payments",
                new { contactId, currency = "EUR", direction = "TheyPaidMe", amount, walletId = aliceBank },
                HttpStatusCode.Accepted))).GetProperty("status").GetString());

        Assert.Empty((await alice.GetJsonAsync("/api/debts")).GetProperty("byContact").EnumerateArray());
        await EventuallyAsync(async () =>
        {
            var totals = await alice.TotalsAsync("EUR");
            return totals.GetProperty("owedToMe").GetDecimal() == 0 && totals.GetProperty("iOwe").GetDecimal() == 0 ? (object)true : null;
        }, "nothing owed in the books");
    }

    /// <summary>
    /// Leaves the database as the old version did: the expenses belong to the group, the books owe the group instead of
    /// the people, and debts both ways are not cancelled out.
    /// </summary>
    private async Task TurnIntoGroupAsync(
        Guid groupId, string name, Guid[] operations, (Guid PersonId, string Name, Guid? UserId)[] members)
    {
        await using var connection = new NpgsqlConnection(
            factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Database"));
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();

        async Task RunAsync(string sql, params NpgsqlParameter[] parameters)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            command.Parameters.AddWithValue("group", groupId);
            command.Parameters.AddWithValue("name", name);
            command.Parameters.AddWithValue("operations", operations);
            command.Parameters.AddWithValue("people", members.Select(m => m.PersonId).ToArray());
            command.Parameters.AddRange(parameters);
            await command.ExecuteNonQueryAsync();
        }

        foreach (var member in members)
        {
            await RunAsync("""
                INSERT INTO debts.known_group_members ("GroupId", "GroupName", "PersonId", "DisplayName", "UserId")
                VALUES (@group, @name, @person, @display, @user)
                """,
                new("person", member.PersonId), new("display", member.Name),
                new("user", NpgsqlTypes.NpgsqlDbType.Uuid) { Value = (object?)member.UserId ?? DBNull.Value });

            if (member.UserId is { } userId)
                await RunAsync("""
                    INSERT INTO transactions.counterparties ("OwnerId", "PersonId", "Kind", "SourceId", "Name")
                    VALUES (@owner, @group, 'Group', @group, @name)
                    """, new NpgsqlParameter("owner", userId));
        }

        await RunAsync("""
            DELETE FROM debts.debt_offsets WHERE "DebtId" IN (
                SELECT "Id" FROM debts.debts WHERE "CreditorPersonId" = ANY(@people) AND "DebtorPersonId" = ANY(@people));
            UPDATE debts.debts SET "Offset" = 0, "Status" = 'Open', "SettledAt" = NULL
            WHERE "CreditorPersonId" = ANY(@people) AND "DebtorPersonId" = ANY(@people) AND "Status" IN ('Open', 'Settled');
            UPDATE debts.operations SET "GroupId" = @group WHERE "Id" = ANY(@operations);
            UPDATE debts.debts SET "GroupId" = @group WHERE "OperationId" = ANY(@operations);
            UPDATE transactions.postings SET "CounterpartyId" = @group
            WHERE "CounterpartyId" IS NOT NULL
              AND "TransactionId" IN (SELECT "Id" FROM transactions.transactions WHERE "CorrelationId" = ANY(@operations));
            """);

        await transaction.CommitAsync();
    }
}
