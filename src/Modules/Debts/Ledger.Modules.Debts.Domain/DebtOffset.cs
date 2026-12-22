using Ledger.BuildingBlocks.Domain;

namespace Ledger.Modules.Debts.Domain;

/// <summary>
/// Two debts between the same people, one in each direction, that cancel out for an amount. No money moves and the
/// ledger is not touched (its balances are per person). Offsets are derived: they are computed again whenever a debt
/// or a payment between the two people changes, so they never block an edit.
/// </summary>
public sealed class DebtOffset
{
    private DebtOffset()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>One of the debts.</summary>
    public Guid DebtId { get; private set; }

    /// <summary>The debt in the other direction.</summary>
    public Guid OppositeDebtId { get; private set; }

    public decimal Amount { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static DebtOffset Create(Guid debtId, Guid oppositeDebtId, decimal amount)
    {
        Money.EnsurePositive(amount);

        if (debtId == oppositeDebtId)
            throw new DomainException("debt.self", "A debt cannot cancel out with itself.");

        return new DebtOffset
        {
            Id = Guid.NewGuid(),
            DebtId = debtId,
            OppositeDebtId = oppositeDebtId,
            Amount = amount,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }
}

public sealed record OffsetPair(Guid DebtId, Guid OppositeDebtId, decimal Amount);

/// <summary>
/// Cancels out what two people owe each other in one currency, oldest debt with oldest debt, until only one of them
/// owes something.
/// </summary>
public static class DebtNetting
{
    /// <param name="debts">Debts between the two people. <c>Available</c>: what payments have not paid or reserved.</param>
    public static IReadOnlyList<OffsetPair> Net(Guid personA, Guid personB, IEnumerable<OpenDebt> debts)
    {
        var ordered = debts
            .Where(d => d.Available > 0)
            .OrderBy(d => d.OccurredAt)
            .ThenBy(d => d.CreatedAt)
            .ThenBy(d => d.DebtId)
            .ToList();

        var owedToA = ordered.Where(d => d.CreditorPersonId == personA && d.DebtorPersonId == personB).ToList();
        var owedToB = ordered.Where(d => d.CreditorPersonId == personB && d.DebtorPersonId == personA).ToList();

        var pairs = new List<OffsetPair>();
        int i = 0, j = 0;
        var leftA = owedToA.Count > 0 ? owedToA[0].Available : 0;
        var leftB = owedToB.Count > 0 ? owedToB[0].Available : 0;

        while (i < owedToA.Count && j < owedToB.Count)
        {
            var amount = Math.Min(leftA, leftB);
            pairs.Add(new OffsetPair(owedToA[i].DebtId, owedToB[j].DebtId, amount));
            leftA -= amount;
            leftB -= amount;

            if (leftA == 0 && ++i < owedToA.Count)
                leftA = owedToA[i].Available;

            if (leftB == 0 && ++j < owedToB.Count)
                leftB = owedToB[j].Available;
        }

        return pairs;
    }
}
