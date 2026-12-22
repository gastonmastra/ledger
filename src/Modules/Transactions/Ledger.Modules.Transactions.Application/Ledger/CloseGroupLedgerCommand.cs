using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Transactions.Contracts;
using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application.Ledger;

/// <summary>
/// One-off: takes what every member was owed by (or owed to) an old group out of their books, against Opening balances,
/// and gives each of them a tag with their part of the group's expenses.
/// </summary>
public sealed record CloseGroupLedgerCommand(LedgerGroupClosingRequested Request) : ICommand;

internal sealed class CloseGroupLedgerHandler(
    ITransactionsDbContext dbContext,
    AccountResolver accounts,
    LedgerWriter writer,
    TagBook tags) : ICommandHandler<CloseGroupLedgerCommand>
{
    public async Task Handle(CloseGroupLedgerCommand command, CancellationToken cancellationToken)
        => await dbContext.InTransactionAsync(async () =>
        {
            await ClosePositionsAsync(command.Request, cancellationToken);
            await TagExpensesAsync(command.Request, cancellationToken);
            await dbContext.SaveChangesAsync(cancellationToken);

            return true;
        }, cancellationToken);

    private async Task ClosePositionsAsync(LedgerGroupClosingRequested request, CancellationToken cancellationToken)
    {
        if (await dbContext.Transactions.AnyAsync(
                t => t.CorrelationId == request.GroupId && t.Kind == TransactionKind.GroupClosing, cancellationToken))
            return;

        var positions = await (
                from p in dbContext.Postings
                join a in dbContext.LedgerAccounts on p.AccountId equals a.Id
                where p.CounterpartyId == request.GroupId
                      && (a.Purpose == LedgerAccountPurpose.Receivables || a.Purpose == LedgerAccountPurpose.Payables)
                group p.Amount by new { a.OwnerId, p.AccountId, p.Currency } into g
                select new { g.Key.OwnerId, g.Key.AccountId, g.Key.Currency, Amount = g.Sum() })
            .ToListAsync(cancellationToken);

        var transactions = new List<Transaction>();

        foreach (var books in positions.Where(p => p.Amount != 0).GroupBy(p => (p.OwnerId, p.Currency)))
        {
            var (ownerId, currency) = books.Key;
            var openingBalances = await accounts.SystemAsync(ownerId, LedgerAccountPurpose.OpeningBalances, cancellationToken);
            var builder = TransactionBuilder.Create(
                ownerId, request.OccurredAt, TransactionKind.GroupClosing, request.Name, request.GroupId);

            foreach (var position in books)
                builder.Add(position.AccountId, -position.Amount, currency, request.GroupId);

            transactions.Add(builder.Add(openingBalances.Id, books.Sum(p => p.Amount), currency).Build());
        }

        if (transactions.Count != 0)
            await writer.WriteAsync(transactions, cancellationToken);
    }

    private async Task TagExpensesAsync(LedgerGroupClosingRequested request, CancellationToken cancellationToken)
    {
        var expenses = await dbContext.Transactions
            .Where(t => t.CorrelationId != null
                        && request.SplitOperationIds.Contains(t.CorrelationId.Value)
                        && t.Kind == TransactionKind.Split
                        && t.ReversedById == null)
            .ToListAsync(cancellationToken);

        foreach (var userId in request.UserIds.Union(expenses.Select(t => t.OwnerId)))
        {
            var tag = Tag.Create(userId, await tags.FreeNameAsync(userId, request.Name, cancellationToken));
            dbContext.Tags.Add(tag);

            foreach (var expense in expenses.Where(t => t.OwnerId == userId))
                tags.Add(expense, [tag.Id]);
        }
    }
}
