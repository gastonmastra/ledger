using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Application;
using Ledger.Modules.Debts.Application.Links;
using Ledger.Modules.Debts.Application.Operations;
using Ledger.Modules.Debts.Domain;
using Ledger.Modules.Transactions.Contracts;

namespace Ledger.UnitTests;

public class DebtCancellationTests
{
    private static readonly Guid Me = Guid.NewGuid();
    private static readonly Guid Sofi = Guid.NewGuid();
    private static readonly Guid Category = Guid.NewGuid();

    private static DebtOperation Cancellation(Guid initiator, Guid creditor, Guid debtor, decimal amount = 30)
        => DebtOperation.DebtCancellation(
            initiator, creditor, debtor, amount, Currency.EUR, Category, DateTimeOffset.UtcNow, "Never mind");

    [Fact]
    public void It_is_an_expense_of_the_creditor_and_income_of_the_debtor_without_any_money()
    {
        var legs = LedgerLegs.ForDebtCancellation(
            Cancellation(Me, Me, Sofi), new PersonInfo(Me, "Me", Me), new PersonInfo(Sofi, "Sofi", Sofi));

        Assert.Equal(2, legs.Count);
        Assert.All(legs, leg =>
        {
            Assert.Null(leg.WalletId);
            Assert.Equal(0, leg.CashAmount);
            Assert.Equal(0, leg.OpeningBalanceAmount);
            Assert.Equal(0, leg.ExpenseAmount - leg.IncomeAmount + leg.Positions.Sum(p => p.Amount));
        });

        var mine = legs.Single(l => l.UserId == Me);
        Assert.Equal((30m, 0m, (Guid?)Category), (mine.ExpenseAmount, mine.IncomeAmount, mine.CategoryId));
        Assert.Equal(new LedgerPosition(Sofi, PositionSides.Receivable, -30), Assert.Single(mine.Positions));

        // My category is not Sofi's.
        var hers = legs.Single(l => l.UserId == Sofi);
        Assert.Equal((0m, 30m, (Guid?)null), (hers.ExpenseAmount, hers.IncomeAmount, hers.CategoryId));
        Assert.Equal(new LedgerPosition(Me, PositionSides.Payable, 30), Assert.Single(hers.Positions));
    }

    [Fact]
    public void A_debt_somebody_without_an_account_forgave_me_is_my_income()
    {
        var leg = Assert.Single(LedgerLegs.ForDebtCancellation(
            Cancellation(Me, Sofi, Me), new PersonInfo(Sofi, "Sofi", null), new PersonInfo(Me, "Me", Me)));

        Assert.Equal((Me, 30m, (Guid?)Category), (leg.UserId, leg.IncomeAmount, leg.CategoryId));
    }

    [Fact]
    public void It_needs_an_amount_and_two_people()
    {
        Assert.Throws<DomainException>(() => Cancellation(Me, Me, Sofi, 0));
        Assert.Equal("debt.self", Assert.Throws<DomainException>(() => Cancellation(Me, Me, Me)).Code);
    }

    [Fact]
    public void Linking_a_contact_copies_the_cancellation_too()
    {
        var loan = DebtOperation.Loan(Me, Sofi, Guid.NewGuid(), 50, Currency.EUR, DateTimeOffset.UtcNow.AddDays(-2), null);
        loan.Complete();
        var debt = Debt.Create(loan.Id, Me, Sofi, 50, Currency.EUR);
        debt.Activate();
        var cancellation = Cancellation(Me, Me, Sofi, 50);
        cancellation.Complete();
        debt.ApplyPayment(50);

        var copies = MergeCopies.Build(
            [loan, cancellation], [debt], [DebtPayment.Create(cancellation.Id, debt.Id, 50)], Sofi, Guid.NewGuid());

        Assert.Equal([-50m, 50m], copies.Select(c => c.Leg.Positions.Single().Amount));
    }
}
