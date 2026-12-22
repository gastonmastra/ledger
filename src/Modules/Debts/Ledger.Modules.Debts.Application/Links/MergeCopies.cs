using Ledger.Modules.Debts.Domain;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.Modules.Debts.Application.Links;

/// <summary>One operation of the shared history, as it is copied into the books of the linked user.</summary>
public sealed record MergeCopy(DebtOperation Operation, LedgerLeg Leg);

/// <summary>
/// What linking a person to a registered user copies into the user's books: for every current operation involving
/// the person, their positions (what they are owed and owe, per person) against Opening balances.
/// No money moved in their books when it happened, so a copy is neither income nor expense; settled pairs cancel out.
/// Each copy is correlated to its operation, so later edits, deletes and restores update the user's books normally.
/// Expenses of the old groups are left out: what they left is already a debt with a person.
/// </summary>
internal static class MergeCopies
{
    /// <param name="operations">Current (completed) operations involving the person.</param>
    /// <param name="debts">Every debt involving the person.</param>
    /// <param name="payments">What the payments among <paramref name="operations"/> paid.</param>
    public static IReadOnlyList<MergeCopy> Build(
        IEnumerable<DebtOperation> operations,
        IReadOnlyList<Debt> debts,
        IReadOnlyList<DebtPayment> payments,
        Guid personId,
        Guid userId)
    {
        var copies = new List<MergeCopy>();

        foreach (var operation in operations.Where(o => o.GroupId is null).OrderBy(o => o.OccurredAt).ThenBy(o => o.CreatedAt))
        {
            var positions = PositionsOf(operation, debts, payments, personId).Where(p => p.Amount != 0).ToList();

            if (positions.Count == 0)
                continue;

            copies.Add(new MergeCopy(
                operation,
                new LedgerLeg(userId, null, null, 0, 0, positions, OpeningBalanceAmount: -positions.Sum(p => p.Amount))));
        }

        return copies;
    }

    /// <summary>The person's positions in one operation, debit-signed like <see cref="LedgerLegs"/>.</summary>
    public static IReadOnlyList<LedgerPosition> PositionsOf(
        DebtOperation operation,
        IReadOnlyList<Debt> debts,
        IReadOnlyList<DebtPayment> payments,
        Guid personId)
    {
        var created = CreatedPositions(operation, debts, personId);

        if (!operation.ClosesDebts)
            return created;

        // A payment (or a cancellation) shrinks the debts it paid (fully or partly) and may create one (paid beyond what was owed).
        var byId = debts.ToDictionary(d => d.Id);

        return payments
            .Where(p => p.SettlementOperationId == operation.Id && byId.ContainsKey(p.DebtId) && byId[p.DebtId].Involves(personId))
            .Select(p => byId[p.DebtId].CreditorPersonId == personId
                ? new LedgerPosition(byId[p.DebtId].DebtorPersonId, PositionSides.Receivable, -p.Amount)
                : new LedgerPosition(byId[p.DebtId].CreditorPersonId, PositionSides.Payable, p.Amount))
            .Concat(created)
            .ToList();
    }

    private static IReadOnlyList<LedgerPosition> CreatedPositions(DebtOperation operation, IReadOnlyList<Debt> debts, Guid personId)
    {
        return debts
            .Where(d => d.OperationId == operation.Id
                        && d.Status is DebtStatus.Open or DebtStatus.Settled
                        && d.Involves(personId))
            .Select(d => d.CreditorPersonId == personId
                ? new LedgerPosition(d.DebtorPersonId, PositionSides.Receivable, d.Amount)
                : new LedgerPosition(d.CreditorPersonId, PositionSides.Payable, -d.Amount))
            .ToList();
    }
}
