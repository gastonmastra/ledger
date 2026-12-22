using Ledger.BuildingBlocks.Domain;

namespace Ledger.Modules.Debts.Domain;

/// <summary>
/// Money one person owes another, produced by a loan, an existing debt, a split or a payment that paid more than
/// what was owed. It is paid by <see cref="DebtPayment"/>s (maybe partially, oldest first) and cancels out with debts
/// in the other direction (<see cref="DebtOffset"/>).
/// </summary>
public sealed class Debt
{
    private Debt()
    {
    }

    public Guid Id { get; private set; }

    /// <summary>The loan or split that created the debt.</summary>
    public Guid OperationId { get; private set; }

    /// <summary>Only debts of the old groups: closed with their group and kept as history.</summary>
    public Guid? GroupId { get; private set; }

    public Guid CreditorPersonId { get; private set; }
    public Guid DebtorPersonId { get; private set; }
    public decimal Amount { get; private set; }

    /// <summary>Paid so far by completed payments, plus what was cancelled (<see cref="OperationKind.DebtCancellation"/>).</summary>
    public decimal Paid { get; private set; }

    /// <summary>Cancelled out with debts in the other direction (<see cref="DebtOffset"/>): no money moved.</summary>
    public decimal Offset { get; private set; }

    public decimal Remaining => Amount - Paid - Offset;
    public bool IsPartiallyPaid => Status == DebtStatus.Open && Paid > 0;

    public Currency Currency { get; private set; }
    public DebtStatus Status { get; private set; }

    /// <summary>Only debts of the old groups: the group payment that settled it.</summary>
    public Guid? SettlementOperationId { get; private set; }

    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SettledAt { get; private set; }

    public static Debt Create(
        Guid operationId,
        Guid creditorPersonId,
        Guid debtorPersonId,
        decimal amount,
        Currency currency)
    {
        Money.EnsurePositive(amount);

        if (creditorPersonId == debtorPersonId)
            throw new DomainException("debt.self", "A person cannot owe money to themselves.");

        return new Debt
        {
            Id = Guid.NewGuid(),
            OperationId = operationId,
            CreditorPersonId = creditorPersonId,
            DebtorPersonId = debtorPersonId,
            Amount = amount,
            Currency = currency,
            Status = DebtStatus.Pending,
            CreatedAt = DateTimeOffset.UtcNow
        };
    }

    public bool Involves(Guid personId) => CreditorPersonId == personId || DebtorPersonId == personId;

    public void Activate()
    {
        if (Status == DebtStatus.Pending)
            Status = DebtStatus.Open;
    }

    public void Reject()
    {
        if (Status == DebtStatus.Pending)
            Status = DebtStatus.Rejected;
    }

    /// <summary>Its group became debts between people: this one no longer counts.</summary>
    public void CloseWithGroup()
    {
        if (GroupId is null || Status != DebtStatus.Open)
            return;

        Paid = Amount;
        Status = DebtStatus.Settled;
        SettledAt = DateTimeOffset.UtcNow;
    }

    /// <summary>A payment was recorded: fully paid debts become Settled.</summary>
    public void ApplyPayment(decimal amount)
    {
        Money.EnsurePositive(amount);

        if (Status != DebtStatus.Open)
            throw new DomainException("debt.not_open", "Only open debts can be paid.");

        if (amount > Remaining)
            throw new DomainException("payment.too_much", "A payment cannot pay more than what is left of a debt.");

        Paid += amount;
        RefreshStatus();
    }

    /// <summary>
    /// How much of it cancels out with what the creditor owes the debtor. It replaces the previous offset; debts that
    /// no longer count (replaced, deleted or refused) have none.
    /// </summary>
    public void SetOffset(decimal amount)
    {
        if (Status is not (DebtStatus.Open or DebtStatus.Settled))
        {
            Offset = 0;
            return;
        }

        if (amount < 0 || amount > Amount - Paid)
            throw new DomainException("offset.too_much", "A debt cannot cancel out more than what is left of it.");

        Offset = amount;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        if (Remaining > 0)
        {
            Status = DebtStatus.Open;
            SettledAt = null;
        }
        else if (Status != DebtStatus.Settled)
        {
            Status = DebtStatus.Settled;
            SettledAt = DateTimeOffset.UtcNow;
        }
    }

    /// <summary>A payment was changed or deleted: what it paid is owed again.</summary>
    public void RemovePayment(decimal amount)
    {
        Money.EnsurePositive(amount);

        if (Status is not (DebtStatus.Open or DebtStatus.Settled))
            return;

        Paid = Math.Max(0, Paid - amount);
        RefreshStatus();
    }

    public void Supersede()
    {
        Status = DebtStatus.Superseded;
        Offset = 0;
    }

    /// <summary>Creates the debt a payment leaves when it pays more than what was owed.</summary>
    public static Debt ForExtraPayment(Guid settlementOperationId, Guid payerPersonId, Guid payeePersonId, decimal extra, Currency currency)
        => Create(settlementOperationId, payerPersonId, payeePersonId, extra, currency);
}
