using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Application.Operations;
using Ledger.Modules.Debts.Domain;
using Ledger.Modules.Transactions.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Debts.Application.Groups;

/// <summary>Groups that existed before debts were only between people and are not converted yet.</summary>
public sealed record GetOpenGroupsQuery : IQuery<IReadOnlyList<Guid>>;

/// <summary>
/// One-off: turns an old group into debts between its members (the payments its balances suggested) and a tag with its
/// expenses for each member. Needs an ambient database transaction. Idempotent.
/// </summary>
/// <returns>False when something of the group is still being recorded: try again in a moment.</returns>
public sealed record CloseGroupCommand(Guid GroupId) : ICommand<bool>;

/// <summary>
/// One-off: cancels out the debts both ways that were recorded before that happened on its own. Needs an ambient
/// database transaction. Idempotent.
/// </summary>
/// <returns>How many pairs of people had something to cancel out.</returns>
public sealed record NetExistingDebtsCommand : ICommand<int>;

internal sealed class CloseGroupHandlers(
    IDebtsDbContext dbContext,
    IDebtsEventBus eventBus,
    GroupBalances groupBalances,
    OperationLifecycle lifecycle,
    OffsetBook offsets)
    : IQueryHandler<GetOpenGroupsQuery, IReadOnlyList<Guid>>,
      ICommandHandler<CloseGroupCommand, bool>,
      ICommandHandler<NetExistingDebtsCommand, int>
{
    public async Task<IReadOnlyList<Guid>> Handle(GetOpenGroupsQuery query, CancellationToken cancellationToken)
        => await dbContext.GroupMembers
            .Select(m => m.GroupId)
            .Distinct()
            .Where(id => !dbContext.ClosedGroups.Any(c => c.GroupId == id))
            .OrderBy(id => id)
            .ToListAsync(cancellationToken);

    public async Task<bool> Handle(CloseGroupCommand command, CancellationToken cancellationToken)
    {
        var groupId = command.GroupId;

        // Two instances starting at the same time must not convert it twice.
        await dbContext.LockPairAsync(groupId, groupId, cancellationToken);

        if (await dbContext.ClosedGroups.AnyAsync(c => c.GroupId == groupId, cancellationToken))
            return true;

        var members = await dbContext.GroupMembers.AsNoTracking()
            .Where(m => m.GroupId == groupId)
            .ToListAsync(cancellationToken);
        var operations = await dbContext.Operations
            .Where(o => o.GroupId == groupId)
            .ToListAsync(cancellationToken);

        if (members.Count == 0 || await IsBusyAsync(members, operations, cancellationToken))
            return false;

        await CancelRequestedChangesAsync(operations, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var name = members[0].GroupName;
        var people = members.ToDictionary(m => m.PersonId, m => new PersonInfo(m.PersonId, m.DisplayName, m.UserId));

        foreach (var debt in await dbContext.Debts
                     .Where(d => d.GroupId == groupId && d.Status == DebtStatus.Open)
                     .ToListAsync(cancellationToken))
            debt.CloseWithGroup();

        dbContext.ClosedGroups.Add(ClosedGroup.Create(groupId, now));

        // Each member's books leave the group: what is left of it goes to Opening balances, where the debts below come from.
        await eventBus.PublishAsync(
            new LedgerGroupClosingRequested(
                groupId,
                name,
                now,
                members.Where(m => m.UserId is not null).Select(m => m.UserId!.Value).Distinct().ToList(),
                operations.Where(o => o.Kind == OperationKind.Split).Select(o => o.Id).ToList()),
            cancellationToken);

        var balances = await groupBalances.ComputeAsync(groupId, people.Keys, cancellationToken);

        // Nobody in the debt may have an account: whoever used the group last keeps it.
        var lastAuthor = operations.OrderByDescending(o => o.CreatedAt).FirstOrDefault()?.InitiatorUserId;

        foreach (var (currency, perMember) in balances.OrderBy(b => b.Key))
        {
            foreach (var payment in SplitMath.Simplify(perMember))
            {
                var debtor = Person(people, payment.FromPersonId);
                var creditor = Person(people, payment.ToPersonId);
                var operation = DebtOperation.InitialDebt(
                    creditor.UserId ?? debtor.UserId ?? lastAuthor!.Value,
                    creditor.PersonId,
                    debtor.PersonId,
                    payment.Amount,
                    currency,
                    now,
                    name);

                dbContext.Operations.Add(operation);
                dbContext.Debts.Add(Debt.Create(
                    operation.Id, creditor.PersonId, debtor.PersonId, operation.Total, operation.Currency));

                await lifecycle.RequestPostingAsync(
                    operation, LedgerLegs.ForInitialDebt(operation, creditor, debtor), cancellationToken);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        return true;
    }

    public async Task<int> Handle(NetExistingDebtsCommand command, CancellationToken cancellationToken)
    {
        var open = await dbContext.Debts.AsNoTracking()
            .Where(d => d.GroupId == null && d.Status == DebtStatus.Open)
            .ToListAsync(cancellationToken);

        var mutual = open
            .Where(d => d.Remaining > 0)
            .GroupBy(d => (
                A: d.CreditorPersonId.CompareTo(d.DebtorPersonId) < 0 ? d.CreditorPersonId : d.DebtorPersonId,
                B: d.CreditorPersonId.CompareTo(d.DebtorPersonId) < 0 ? d.DebtorPersonId : d.CreditorPersonId,
                d.Currency))
            .Where(g => g.Select(d => d.CreditorPersonId).Distinct().Count() == 2)
            .Select(g => g.First())
            .ToList();

        await offsets.RebalanceAsync(mutual, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        return mutual.Count;
    }

    /// <summary>The ledger has not answered yet about something of the group, or a member is being linked.</summary>
    private async Task<bool> IsBusyAsync(
        IReadOnlyList<DebtGroupMember> members,
        IReadOnlyList<DebtOperation> operations,
        CancellationToken cancellationToken)
    {
        if (operations.Any(o => o.Status == OperationStatus.Pending))
            return true;

        var changeIds = operations.Select(o => o.PendingChangeId).OfType<Guid>().ToList();

        if (await dbContext.Changes.AnyAsync(
                c => changeIds.Contains(c.Id) && c.Status == ChangeStatus.Applying, cancellationToken))
            return true;

        var personIds = members.Select(m => m.PersonId).ToList();

        return await dbContext.PersonMerges.AnyAsync(
            m => m.Status == PersonMergeStatus.Pending && personIds.Contains(m.PreviousPersonId), cancellationToken);
    }

    /// <summary>Group expenses cannot change anymore: whoever asked for a change sees that it did not happen.</summary>
    private async Task CancelRequestedChangesAsync(IReadOnlyList<DebtOperation> operations, CancellationToken cancellationToken)
    {
        foreach (var operation in operations.Where(o => o.PendingChangeId is not null))
        {
            var change = await dbContext.Changes.SingleOrDefaultAsync(c => c.Id == operation.PendingChangeId, cancellationToken);

            change?.MarkFailed("Groups became debts between people, so their expenses can no longer be changed.");
            operation.EndChange();
        }
    }

    /// <summary>Somebody who left the group had no expenses, so everybody with a balance is still a member.</summary>
    private static PersonInfo Person(IReadOnlyDictionary<Guid, PersonInfo> people, Guid personId)
        => people.GetValueOrDefault(personId)
           ?? throw new InvalidOperationException($"Person '{personId}' has a balance but is not a member of the group.");
}
