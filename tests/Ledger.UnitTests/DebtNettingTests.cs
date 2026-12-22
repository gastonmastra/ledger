using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Domain;

namespace Ledger.UnitTests;

public class DebtNettingTests
{
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Carl = Guid.NewGuid();
    private static readonly DateTimeOffset Day = new(2026, 9, 1, 12, 0, 0, TimeSpan.Zero);

    private static OpenDebt Owed(Guid creditor, Guid debtor, decimal available, int day)
        => new(Guid.NewGuid(), creditor, debtor, available, Day.AddDays(day), Day.AddDays(day));

    private static Debt OpenDebtOf(Guid creditor, Guid debtor, decimal amount)
    {
        var debt = Debt.Create(Guid.NewGuid(), null, creditor, debtor, amount, Currency.EUR);
        debt.Activate();
        return debt;
    }

    [Fact]
    public void What_two_people_owe_each_other_cancels_out()
    {
        // Carl owes me 40 and I owe him 15: only 25 are left, his way.
        var his = Owed(Me, Carl, 40, 1);
        var mine = Owed(Carl, Me, 15, 2);

        var pair = Assert.Single(DebtNetting.Net(Me, Carl, [mine, his]));

        Assert.Equal(new OffsetPair(his.DebtId, mine.DebtId, 15), pair);
    }

    [Fact]
    public void The_oldest_debts_cancel_out_first()
    {
        var his10 = Owed(Me, Carl, 10, 1);
        var his50 = Owed(Me, Carl, 50, 5);
        var mine8 = Owed(Carl, Me, 8, 2);
        var mine12 = Owed(Carl, Me, 12, 3);

        var pairs = DebtNetting.Net(Me, Carl, [his50, mine12, his10, mine8]);

        Assert.Equal(
            [
                new OffsetPair(his10.DebtId, mine8.DebtId, 8),
                new OffsetPair(his10.DebtId, mine12.DebtId, 2),
                new OffsetPair(his50.DebtId, mine12.DebtId, 10)
            ],
            pairs);
    }

    [Fact]
    public void Debts_in_one_direction_or_with_somebody_else_do_not_cancel_out()
    {
        var other = Guid.NewGuid();

        Assert.Empty(DebtNetting.Net(Me, Carl, []));
        Assert.Empty(DebtNetting.Net(Me, Carl, [Owed(Me, Carl, 10, 1), Owed(Me, Carl, 5, 2)]));
        Assert.Empty(DebtNetting.Net(Me, Carl, [Owed(Me, Carl, 10, 1), Owed(other, Me, 5, 2)]));
        Assert.Empty(DebtNetting.Net(Me, Carl, [Owed(Me, Carl, 10, 1), Owed(Carl, Me, 0, 2)]));
    }

    [Fact]
    public void An_offset_debt_is_settled_without_being_paid_and_reopens_when_it_changes()
    {
        var debt = OpenDebtOf(Carl, Me, 15);

        debt.SetOffset(15);
        Assert.Equal(DebtStatus.Settled, debt.Status);
        Assert.Equal((0m, 0m), (debt.Paid, debt.Remaining));
        Assert.NotNull(debt.SettledAt);

        debt.SetOffset(5);
        Assert.Equal(DebtStatus.Open, debt.Status);
        Assert.Equal(10, debt.Remaining);
        Assert.Null(debt.SettledAt);
    }

    [Fact]
    public void Payments_and_offsets_settle_a_debt_together()
    {
        var debt = OpenDebtOf(Me, Carl, 40);
        debt.SetOffset(15);

        Assert.Equal("payment.too_much", Assert.Throws<DomainException>(() => debt.ApplyPayment(26)).Code);

        debt.ApplyPayment(25);
        Assert.Equal(DebtStatus.Settled, debt.Status);

        Assert.Equal("offset.too_much", Assert.Throws<DomainException>(() => debt.SetOffset(16)).Code);

        // The other debt was deleted: what it covered is owed again, the payment still counts.
        debt.SetOffset(0);
        Assert.Equal(DebtStatus.Open, debt.Status);
        Assert.Equal((25m, 15m), (debt.Paid, debt.Remaining));
    }

    [Fact]
    public void A_replaced_debt_keeps_no_offset()
    {
        var debt = OpenDebtOf(Me, Carl, 40);
        debt.SetOffset(15);

        debt.Supersede();
        debt.SetOffset(10);

        Assert.Equal(DebtStatus.Superseded, debt.Status);
        Assert.Equal(0, debt.Offset);
    }
}
