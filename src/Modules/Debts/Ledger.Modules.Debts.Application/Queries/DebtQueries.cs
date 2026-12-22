using Ledger.BuildingBlocks.Application;
using Ledger.Modules.Debts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Debts.Application.Queries;

public enum DebtDirection
{
    OwedToMe,
    IOwe
}

/// <param name="Paid">Paid with money.</param>
/// <param name="Cancelled">Closed without money: the creditor will not charge it.</param>
/// <param name="CanCancel">I may cancel what is left (I am owed, or the creditor has no account).</param>
public sealed record DebtDto(
    Guid Id,
    Guid OperationId,
    Guid CounterpartyPersonId,
    string CounterpartyName,
    DebtDirection Direction,
    decimal Amount,
    string Currency,
    DebtStatus Status,
    bool IsSettling,
    string? Description,
    DateTimeOffset CreatedAt,
    bool PendingChange = false,
    bool Disputed = false,
    decimal Paid = 0,
    decimal Remaining = 0,
    bool IsPartiallyPaid = false,
    DateTimeOffset? OccurredAt = null,
    decimal Offset = 0,
    decimal Cancelled = 0,
    bool CanCancel = false);

public sealed record CounterpartyDebtsDto(
    Guid PersonId,
    string Name,
    string Currency,
    decimal OwedToMe,
    decimal IOwe,
    decimal Net);

/// <param name="ByContact">What is left of the open debts, netted per person and currency.</param>
public sealed record MyDebtsDto(IReadOnlyList<DebtDto> Debts, IReadOnlyList<CounterpartyDebtsDto> ByContact);

public sealed record GetMyDebtsQuery(Guid UserId, bool IncludeSettled) : IQuery<MyDebtsDto>;

internal sealed class DebtQueryHandlers(IDebtsDbContext dbContext, PeopleDirectory people)
    : IQueryHandler<GetMyDebtsQuery, MyDebtsDto>
{
    public async Task<MyDebtsDto> Handle(GetMyDebtsQuery query, CancellationToken cancellationToken)
    {
        var me = query.UserId;
        var statuses = query.IncludeSettled
            ? new[] { DebtStatus.Pending, DebtStatus.Open, DebtStatus.Settled }
            : new[] { DebtStatus.Pending, DebtStatus.Open };

        var debts = await dbContext.Debts.AsNoTracking()
            // Debts of the old groups were replaced by what each member owes another.
            .Where(d => d.GroupId == null && (d.CreditorPersonId == me || d.DebtorPersonId == me) && statuses.Contains(d.Status))
            .ToListAsync(cancellationToken);

        var names = await people.NamesAsync(me, cancellationToken);
        var descriptions = await DescriptionsAsync(debts, cancellationToken);
        var settling = await BeingPaidAsync(debts, cancellationToken);
        var cancelled = await CancelledAsync(debts, cancellationToken);
        var circle = await people.CircleAsync(me, cancellationToken);
        var dtos = debts
            .Select(d => ToDto(d, me, names, descriptions, settling, cancelled, circle))
            .OrderByDescending(d => d.OccurredAt).ThenByDescending(d => d.CreatedAt)
            .ToList();

        var byContact = dtos
            .Where(d => d.Status == DebtStatus.Open)
            .GroupBy(d => (d.CounterpartyPersonId, d.CounterpartyName, d.Currency))
            .Select(g =>
            {
                var owedToMe = g.Where(d => d.Direction == DebtDirection.OwedToMe).Sum(d => d.Remaining);
                var iOwe = g.Where(d => d.Direction == DebtDirection.IOwe).Sum(d => d.Remaining);

                return new CounterpartyDebtsDto(g.Key.CounterpartyPersonId, g.Key.CounterpartyName, g.Key.Currency,
                    owedToMe, iOwe, owedToMe - iOwe);
            })
            .OrderBy(c => c.Name).ThenBy(c => c.Currency)
            .ToList();

        return new MyDebtsDto(dtos, byContact);
    }

    private async Task<Dictionary<Guid, OperationInfo>> DescriptionsAsync(IReadOnlyList<Debt> debts, CancellationToken cancellationToken)
    {
        var operationIds = debts.Select(d => d.OperationId).Distinct().ToList();

        return await dbContext.Operations.AsNoTracking()
            .Where(o => operationIds.Contains(o.Id))
            .ToDictionaryAsync(
                o => o.Id,
                o => new OperationInfo(o.Description, o.PendingChangeId != null, o.IsDisputed, o.OccurredAt),
                cancellationToken);
    }

    /// <summary>Debts that a payment still being recorded is paying.</summary>
    private async Task<HashSet<Guid>> BeingPaidAsync(IReadOnlyList<Debt> debts, CancellationToken cancellationToken)
    {
        var ids = debts.Where(d => d.Status == DebtStatus.Open).Select(d => d.Id).ToList();
        var pending = dbContext.Operations.Where(o => o.Status == OperationStatus.Pending).Select(o => o.Id);

        return (await dbContext.Payments.AsNoTracking()
                .Where(p => ids.Contains(p.DebtId) && pending.Contains(p.SettlementOperationId))
                .Select(p => p.DebtId)
                .ToListAsync(cancellationToken))
            .ToHashSet();
    }

    /// <summary>How much of each debt was cancelled instead of paid.</summary>
    private async Task<Dictionary<Guid, decimal>> CancelledAsync(IReadOnlyList<Debt> debts, CancellationToken cancellationToken)
    {
        var ids = debts.Where(d => d.Paid > 0).Select(d => d.Id).ToList();
        var cancellations = dbContext.Operations
            .Where(o => o.Kind == OperationKind.DebtCancellation && o.Status == OperationStatus.Completed)
            .Select(o => o.Id);

        return await dbContext.Payments.AsNoTracking()
            .Where(p => ids.Contains(p.DebtId) && cancellations.Contains(p.SettlementOperationId))
            .GroupBy(p => p.DebtId)
            .Select(g => new { g.Key, Amount = g.Sum(p => p.Amount) })
            .ToDictionaryAsync(x => x.Key, x => x.Amount, cancellationToken);
    }

    private sealed record OperationInfo(string? Description, bool PendingChange, bool Disputed, DateTimeOffset OccurredAt);

    private static DebtDto ToDto(
        Debt debt,
        Guid me,
        IReadOnlyDictionary<Guid, string> names,
        IReadOnlyDictionary<Guid, OperationInfo> operations,
        IReadOnlySet<Guid> beingPaid,
        IReadOnlyDictionary<Guid, decimal> cancelledAmounts,
        IReadOnlyDictionary<Guid, PersonInfo> circle)
    {
        var owedToMe = debt.CreditorPersonId == me;
        var counterparty = owedToMe ? debt.DebtorPersonId : debt.CreditorPersonId;

        var operation = operations.GetValueOrDefault(debt.OperationId);
        var cancelled = cancelledAmounts.GetValueOrDefault(debt.Id);
        var paid = debt.Paid - cancelled;
        var canCancel = debt.Status == DebtStatus.Open
                        && !beingPaid.Contains(debt.Id)
                        && operation is not { PendingChange: true }
                        && circle.TryGetValue(counterparty, out var other)
                        && (owedToMe || other.UserId is null);

        return new DebtDto(
            debt.Id,
            debt.OperationId,
            counterparty,
            names.GetValueOrDefault(counterparty) ?? "(unknown)",
            owedToMe ? DebtDirection.OwedToMe : DebtDirection.IOwe,
            debt.Amount,
            debt.Currency.ToString(),
            debt.Status,
            beingPaid.Contains(debt.Id),
            operation?.Description,
            debt.CreatedAt,
            operation?.PendingChange ?? false,
            operation?.Disputed ?? false,
            paid,
            debt.Status == DebtStatus.Settled ? 0 : debt.Remaining,
            debt.IsPartiallyPaid && paid > 0,
            operation?.OccurredAt ?? debt.CreatedAt,
            debt.Offset,
            cancelled,
            canCancel);
    }
}
