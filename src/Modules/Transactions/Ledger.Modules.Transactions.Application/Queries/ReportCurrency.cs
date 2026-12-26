using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application.Queries;

/// <summary>The currency of a report when the user does not choose one: the most active of the period.</summary>
internal static class ReportCurrency
{
    /// <summary>The currencies in which the user has any posting.</summary>
    public static async Task<List<Currency>> UsedAsync(IQueryable<Posting> postings, CancellationToken cancellationToken)
        => (await postings.Select(p => p.Currency).Distinct().ToListAsync(cancellationToken)).Order().ToList();

    public static async Task<Currency> ChooseAsync(
        ITransactionsDbContext dbContext,
        IQueryable<Posting> postings,
        string? requested,
        IReadOnlyList<Currency> used,
        DateTimeOffset from,
        DateTimeOffset to,
        CancellationToken cancellationToken)
    {
        if (requested is not null)
            return Currencies.Parse(requested);

        var busiest = await (
                from p in postings
                join t in dbContext.Transactions on p.TransactionId equals t.Id
                where t.OccurredAt >= @from && t.OccurredAt <= to
                group p by p.Currency into g
                orderby g.Count() descending
                select (Currency?)g.Key)
            .FirstOrDefaultAsync(cancellationToken);

        return busiest ?? (used.Count > 0 ? used[0] : Currency.EUR);
    }
}
