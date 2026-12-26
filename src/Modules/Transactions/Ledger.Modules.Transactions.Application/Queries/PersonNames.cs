using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application.Queries;

/// <summary>Names of the people (registered users are known by their person id) in a user's books.</summary>
internal sealed class PersonNames(ITransactionsDbContext dbContext)
{
    public async Task<IReadOnlyDictionary<Guid, string>> OfAsync(Guid userId, CancellationToken cancellationToken)
        => await dbContext.Counterparties.AsNoTracking()
            .Where(c => c.OwnerId == userId && c.Kind == CounterpartyKind.Contact)
            .ToDictionaryAsync(c => c.PersonId, c => c.Name, cancellationToken);
}
