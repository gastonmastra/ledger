using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Debts.Application.Operations;

/// <summary>
/// Keeps what two people owe each other in a single direction: every time a debt or a payment between them changes,
/// their offsets are computed again from what payments left of each debt (<see cref="DebtNetting"/>).
/// </summary>
internal sealed class OffsetBook(IDebtsDbContext dbContext)
{
    /// <summary>Nets every pair of people that the given debts belong to.</summary>
    public async Task RebalanceAsync(IEnumerable<Debt> changed, CancellationToken cancellationToken)
    {
        var pairs = changed
            .Where(d => d.GroupId is null)
            .Select(d => d.CreditorPersonId.CompareTo(d.DebtorPersonId) < 0
                ? (A: d.CreditorPersonId, B: d.DebtorPersonId, d.Currency)
                : (A: d.DebtorPersonId, B: d.CreditorPersonId, d.Currency))
            .Distinct()
            // Always in the same order, so two operations never wait for each other.
            .OrderBy(p => p.A).ThenBy(p => p.B).ThenBy(p => p.Currency)
            .ToList();

        foreach (var (a, b, currency) in pairs)
            await RebalancePairAsync(a, b, currency, cancellationToken);
    }

    private async Task RebalancePairAsync(Guid a, Guid b, Currency currency, CancellationToken cancellationToken)
    {
        await dbContext.LockPairAsync(a, b, cancellationToken);

        bool OfPair(Debt d) => d.GroupId is null
                               && d.Currency == currency
                               && ((d.CreditorPersonId == a && d.DebtorPersonId == b)
                                   || (d.CreditorPersonId == b && d.DebtorPersonId == a));

        // Statuses are checked in memory: the operation being completed has not been saved yet.
        var stored = await dbContext.Debts
            .Where(d => d.GroupId == null
                        && d.Currency == currency
                        && ((d.CreditorPersonId == a && d.DebtorPersonId == b)
                            || (d.CreditorPersonId == b && d.DebtorPersonId == a)))
            .ToListAsync(cancellationToken);
        var debts = stored.Union(dbContext.Debts.Local.Where(OfPair)).ToList();
        var ids = debts.Select(d => d.Id).ToHashSet();

        var previous = await dbContext.Offsets
            .Where(o => ids.Contains(o.DebtId) || ids.Contains(o.OppositeDebtId))
            .ToListAsync(cancellationToken);
        dbContext.Offsets.RemoveRange(previous);

        var active = debts.Where(d => d.Status is DebtStatus.Open or DebtStatus.Settled).ToList();
        var reserved = await ReservedAsync(ids, cancellationToken);
        var operationIds = active.Select(d => d.OperationId).Distinct().ToList();
        var dates = await dbContext.Operations.AsNoTracking()
            .Where(o => operationIds.Contains(o.Id))
            .Select(o => new { o.Id, o.OccurredAt })
            .ToDictionaryAsync(o => o.Id, o => o.OccurredAt, cancellationToken);

        foreach (var added in dbContext.Operations.Local.Where(o => operationIds.Contains(o.Id)))
            dates[added.Id] = added.OccurredAt;

        var pairs = DebtNetting.Net(a, b, active.Select(d => new OpenDebt(
            d.Id,
            d.CreditorPersonId,
            d.DebtorPersonId,
            d.Amount - d.Paid - reserved.GetValueOrDefault(d.Id),
            dates.GetValueOrDefault(d.OperationId, d.CreatedAt),
            d.CreatedAt)));

        var offsets = pairs
            .SelectMany(p => new[] { (Id: p.DebtId, p.Amount), (Id: p.OppositeDebtId, p.Amount) })
            .GroupBy(x => x.Id)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.Amount));

        foreach (var debt in debts)
            debt.SetOffset(offsets.GetValueOrDefault(debt.Id));

        dbContext.Offsets.AddRange(pairs.Select(p => DebtOffset.Create(p.DebtId, p.OppositeDebtId, p.Amount)));
    }

    /// <summary>What payments still being recorded will pay.</summary>
    private async Task<Dictionary<Guid, decimal>> ReservedAsync(IReadOnlySet<Guid> debtIds, CancellationToken cancellationToken)
    {
        var rows = (await dbContext.Payments.Where(p => debtIds.Contains(p.DebtId)).ToListAsync(cancellationToken))
            .Union(dbContext.Payments.Local.Where(p => debtIds.Contains(p.DebtId)))
            .ToList();

        var settlementIds = rows.Select(r => r.SettlementOperationId).Distinct().ToList();

        // Tracked on purpose: a payment completed or refused right now is no longer Pending here.
        var settlements = (await dbContext.Operations.Where(o => settlementIds.Contains(o.Id)).ToListAsync(cancellationToken))
            .Union(dbContext.Operations.Local.Where(o => settlementIds.Contains(o.Id)));
        var pending = settlements.Where(o => o.Status == OperationStatus.Pending).Select(o => o.Id).ToHashSet();

        return rows
            .Where(r => pending.Contains(r.SettlementOperationId))
            .GroupBy(r => r.DebtId)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Amount));
    }
}
