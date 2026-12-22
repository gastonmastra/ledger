using FluentValidation;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Application.Exceptions;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Contracts;
using Ledger.Modules.Debts.Application.Links;
using Ledger.Modules.Debts.Domain;
using Ledger.Modules.Transactions.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Debts.Application.Operations;

public sealed record OperationDto(
    Guid Id,
    OperationKind Kind,
    OperationStatus Status,
    string? RejectionReason,
    DateTimeOffset CreatedAt,
    DateTimeOffset? CompletedAt);

public sealed record RecordLoanCommand(
    Guid UserId,
    Guid ContactId,
    Guid WalletId,
    decimal Amount,
    DateTimeOffset OccurredAt,
    string? Description) : ICommand<OperationDto>;

/// <param name="WalletId">Only for my own payer entry: the wallet I paid from.</param>
public sealed record SplitPayer(Guid PersonId, decimal Amount, Guid? WalletId = null);

/// <param name="Value">Percentage (Percent) or amount (Custom); ignored for Equal.</param>
public sealed record SplitParticipant(Guid PersonId, decimal? Value = null);

public sealed record RecordSplitCommand(
    Guid UserId,
    decimal Total,
    string Currency,
    SplitMethod Method,
    IReadOnlyList<SplitPayer> Payers,
    IReadOnlyList<SplitParticipant> Participants,
    Guid? CategoryId,
    DateTimeOffset OccurredAt,
    string? Description,
    IReadOnlyList<Guid>? TagIds = null) : ICommand<OperationDto>;

/// <summary>
/// Money paid between me and a contact, applied to our debts in that currency: mutual debts cancel
/// out, then it pays the payer's debts oldest first; anything beyond that becomes a debt of the payee to the payer.
/// WalletId: the wallet the money left or entered.
/// </summary>
public sealed record RecordPaymentCommand(
    Guid UserId,
    Guid ContactId,
    string Currency,
    PaymentDirection Direction,
    decimal Amount,
    Guid WalletId,
    DateTimeOffset OccurredAt,
    string? Description) : ICommand<OperationDto>;

/// <summary>
/// Records a debt that existed before using Ledger. It is neither income nor
/// expense: the balance comes from Opening balances.
/// </summary>
public sealed record RecordInitialDebtCommand(
    Guid UserId,
    Guid ContactId,
    InitialDebtDirection Direction,
    decimal Amount,
    string Currency,
    DateTimeOffset OccurredAt,
    string? Description) : ICommand<OperationDto>;

/// <summary>
/// What is left of a debt will not be paid. No wallet changes: it is an expense of whoever was owed and income of
/// whoever owed. Only the creditor may cancel it, or the debtor when the creditor has no account.
/// </summary>
/// <param name="CategoryId">Mine: an expense category if I was owed, an income category if I owed.</param>
public sealed record CancelDebtCommand(
    Guid UserId,
    Guid DebtId,
    Guid? CategoryId,
    DateTimeOffset OccurredAt,
    string? Description) : ICommand<OperationDto>;

/// <summary>Internal: the ledger answered a posting request.</summary>
public sealed record ApplyLedgerResultCommand(Guid OperationId, bool Succeeded, string? Reason) : ICommand;

internal sealed class RecordLoanValidator : AbstractValidator<RecordLoanCommand>
{
    public RecordLoanValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(19, Money.Decimals, true);
        RuleFor(x => x.Description).MaximumLength(DebtOperation.DescriptionMaxLength);
        RuleFor(x => x.OccurredAt).NotInFuture();
    }
}

internal sealed class RecordInitialDebtValidator : AbstractValidator<RecordInitialDebtCommand>
{
    public RecordInitialDebtValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(19, Money.Decimals, true);
        RuleFor(x => x.Currency).Must(Currencies.IsSupported).WithMessage("Unsupported currency.");
        RuleFor(x => x.Direction).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(DebtOperation.DescriptionMaxLength);
        RuleFor(x => x.OccurredAt).NotInFuture();
    }
}

internal sealed class RecordSplitValidator : AbstractValidator<RecordSplitCommand>
{
    public RecordSplitValidator()
    {
        RuleFor(x => x.Total).GreaterThan(0).PrecisionScale(19, Money.Decimals, true);
        RuleFor(x => x.Currency).Must(Currencies.IsSupported).WithMessage("Unsupported currency.");
        RuleFor(x => x.Payers).NotEmpty();
        RuleFor(x => x.Participants).NotEmpty();
        RuleFor(x => x.Description).MaximumLength(DebtOperation.DescriptionMaxLength);
        RuleFor(x => x.OccurredAt).NotInFuture();
    }
}

internal sealed class RecordPaymentValidator : AbstractValidator<RecordPaymentCommand>
{
    public RecordPaymentValidator()
    {
        RuleFor(x => x.Amount).GreaterThan(0).PrecisionScale(19, Money.Decimals, true);
        RuleFor(x => x.Currency).Must(Currencies.IsSupported).WithMessage("Unsupported currency.");
        RuleFor(x => x.Direction).IsInEnum();
        RuleFor(x => x.Description).MaximumLength(DebtOperation.DescriptionMaxLength);
        RuleFor(x => x.OccurredAt).NotInFuture();
    }
}

internal sealed class CancelDebtValidator : AbstractValidator<CancelDebtCommand>
{
    public CancelDebtValidator()
    {
        RuleFor(x => x.Description).MaximumLength(DebtOperation.DescriptionMaxLength);
        RuleFor(x => x.OccurredAt).NotInFuture();
    }
}

internal sealed class OperationHandlers(
    IDebtsDbContext dbContext,
    PeopleDirectory people,
    OperationFactory factory,
    OperationLifecycle lifecycle,
    BooksLockGuard locks,
    MergeGuard merges,
    PaymentBook payments)
    : ICommandHandler<RecordLoanCommand, OperationDto>,
      ICommandHandler<RecordSplitCommand, OperationDto>,
      ICommandHandler<RecordInitialDebtCommand, OperationDto>,
      ICommandHandler<RecordPaymentCommand, OperationDto>,
      ICommandHandler<CancelDebtCommand, OperationDto>,
      ICommandHandler<ApplyLedgerResultCommand>
{
    public async Task<OperationDto> Handle(RecordLoanCommand command, CancellationToken cancellationToken)
    {
        var borrower = await people.ContactAsync(command.UserId, command.ContactId, cancellationToken);

        var built = await factory.LoanAsync(
            command.UserId, borrower, command.WalletId, command.Amount, command.OccurredAt, command.Description,
            cancellationToken);

        return await RecordAsync(built, command.UserId, cancellationToken);
    }

    public async Task<OperationDto> Handle(RecordInitialDebtCommand command, CancellationToken cancellationToken)
    {
        var contact = await people.ContactAsync(command.UserId, command.ContactId, cancellationToken);

        var built = await factory.InitialDebtAsync(
            command.UserId, contact, command.Direction, command.Amount, Currencies.Parse(command.Currency),
            command.OccurredAt, command.Description, cancellationToken);

        return await RecordAsync(built, command.UserId, cancellationToken);
    }

    public async Task<OperationDto> Handle(RecordSplitCommand command, CancellationToken cancellationToken)
    {
        var built = await factory.SplitAsync(
            command.UserId, command.Total, Currencies.Parse(command.Currency), command.Method,
            command.Payers, command.Participants, command.CategoryId, command.OccurredAt, command.Description,
            requireMyWallet: true, cancellationToken);

        return await RecordAsync(built, command.UserId, cancellationToken, command.TagIds);
    }

    public async Task<OperationDto> Handle(RecordPaymentCommand command, CancellationToken cancellationToken)
    {
        var me = await people.MeAsync(command.UserId, cancellationToken);
        var contact = await people.ContactAsync(command.UserId, command.ContactId, cancellationToken);
        var currency = Currencies.Parse(command.Currency);

        await EnsureNothingInProgressAsync(me, contact, currency, cancellationToken);

        var built = await factory.PaymentAsync(
            command.UserId, contact, command.Direction == PaymentDirection.IPaidThem, command.Amount, currency,
            command.WalletId, command.OccurredAt, command.Description, null, cancellationToken);

        return await RecordAsync(built, command.UserId, cancellationToken);
    }

    public async Task<OperationDto> Handle(CancelDebtCommand command, CancellationToken cancellationToken)
    {
        var me = await people.MeAsync(command.UserId, cancellationToken);
        var debt = await dbContext.Debts.AsNoTracking().SingleOrDefaultAsync(d => d.Id == command.DebtId, cancellationToken);

        if (debt is null || debt.GroupId is not null || !debt.Involves(me.PersonId))
            throw new NotFoundException("Debt", command.DebtId);

        var iAmOwed = debt.CreditorPersonId == me.PersonId;
        var otherId = iAmOwed ? debt.DebtorPersonId : debt.CreditorPersonId;
        var circle = await people.CircleAsync(command.UserId, cancellationToken);

        // Somebody who recorded a debt with me becomes my contact a moment later: let the client retry.
        var other = circle.GetValueOrDefault(otherId)
                    ?? throw new NotYetAvailableException("The other person is not one of your contacts yet. Try again in a moment.");

        if (!iAmOwed && other.UserId is not null)
            throw new DomainException(
                "debt.cancel_creditor_only",
                $"Only {other.Name} can cancel this debt, because it is owed to them.");

        await EnsureNothingInProgressAsync(me, other, debt.Currency, cancellationToken);

        var payable = await payments.PayableAsync(me.PersonId, other.PersonId, debt.Currency, null, cancellationToken);
        var left = payable.Open.SingleOrDefault(d => d.DebtId == debt.Id)?.Available ?? 0;

        if (left <= 0)
            throw new DomainException("debt.nothing_to_cancel", "Nothing is left of this debt.");

        var built = await factory.DebtCancellationAsync(
            command.UserId, other, debt, left, command.CategoryId, command.OccurredAt, command.Description, cancellationToken);

        return await RecordAsync(built, command.UserId, cancellationToken);
    }

    public async Task Handle(ApplyLedgerResultCommand command, CancellationToken cancellationToken)
    {
        var operation = await dbContext.Operations
            .SingleOrDefaultAsync(o => o.Id == command.OperationId, cancellationToken)
            ?? throw new NotYetAvailableException($"Operation '{command.OperationId}' is not stored yet.");

        if (operation.Status != OperationStatus.Pending)
            return;

        if (command.Succeeded)
            await lifecycle.CompleteAsync(operation, cancellationToken);
        else
            await lifecycle.RejectAsync(operation, command.Reason ?? "Rejected by the ledger.", cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    /// <summary>What is left of the debts between two people is only known once nothing about them is waiting.</summary>
    private async Task EnsureNothingInProgressAsync(
        PersonInfo me,
        PersonInfo other,
        Currency currency,
        CancellationToken cancellationToken)
    {
        if (await payments.PaymentInProgressAsync(me.PersonId, other.PersonId, currency, null, cancellationToken))
            throw new DomainException(
                "payment.pending",
                $"Another payment with {other.Name} is being recorded or changed. Try again once it is done.");

        var debtOperations = dbContext.Debts
            .Where(d => d.GroupId == null
                        && d.Currency == currency
                        && d.Status == DebtStatus.Open
                        && ((d.CreditorPersonId == me.PersonId && d.DebtorPersonId == other.PersonId)
                            || (d.CreditorPersonId == other.PersonId && d.DebtorPersonId == me.PersonId)))
            .Select(d => d.OperationId);

        if (await dbContext.Operations.AnyAsync(o => debtOperations.Contains(o.Id) && o.PendingChangeId != null, cancellationToken))
            throw new DomainException(
                "operation.change_pending",
                "A change of one of these debts is waiting for confirmation. Try again once it is answered.");
    }

    private async Task<OperationDto> RecordAsync(
        BuiltOperation built,
        Guid userId,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? tagIds = null)
    {
        await locks.EnsureOpenAsync(built.RegisteredUserIds, [built.Operation.OccurredAt], userId, cancellationToken);
        await merges.EnsureNotMergingAsync(built.Operation.InvolvedPersonIds, cancellationToken);

        dbContext.Operations.Add(built.Operation);
        dbContext.Debts.AddRange(built.Debts);
        dbContext.Payments.AddRange(built.Payments);

        await lifecycle.RequestPostingAsync(built.Operation, built.Legs, cancellationToken, tagIds);

        return ToDto(built.Operation);
    }

    internal static OperationDto ToDto(DebtOperation operation)
        => new(operation.Id, operation.Kind, operation.Status, operation.RejectionReason, operation.CreatedAt, operation.CompletedAt);
}

/// <summary>How an operation moves from Pending to Completed or Rejected, and what that does to its debts.</summary>
internal sealed class OperationLifecycle(
    IDebtsDbContext dbContext,
    IDebtsEventBus eventBus,
    OperationFactory factory,
    PaymentBook payments,
    OffsetBook offsets)
{
    /// <summary>
    /// Saves the operation and asks the ledger to record it. When no registered user is affected
    /// (e.g. a debt between two non-registered people) it completes right away.
    /// </summary>
    public async Task RequestPostingAsync(
        DebtOperation operation,
        IReadOnlyList<LedgerLeg> legs,
        CancellationToken cancellationToken,
        IReadOnlyList<Guid>? initiatorTagIds = null)
    {
        if (legs.Count == 0)
        {
            await CompleteAsync(operation, cancellationToken);
        }
        else
        {
            await eventBus.PublishAsync(
                new LedgerPostingRequested(
                    operation.Id,
                    operation.Kind.ToString(),
                    operation.OccurredAt,
                    operation.Description,
                    operation.Currency.ToString(),
                    operation.InitiatorUserId,
                    legs,
                    initiatorTagIds),
                cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task CompleteAsync(DebtOperation operation, CancellationToken cancellationToken)
    {
        operation.Complete();

        foreach (var debt in await DebtsOfAsync(operation.Id, cancellationToken))
            debt.Activate();

        // What the payment paid; its rows simply stop counting if it is refused instead. Payments of the old groups
        // have none.
        if (operation.ClosesDebts)
            await payments.ApplyAsync(operation.Id, undo: false, cancellationToken);

        await RebalanceAsync([operation.Id], cancellationToken);
        await PublishCompletedAsync(operation, cancellationToken);
    }

    /// <summary>
    /// Cancels out again what the people of these operations owe each other, after their debts or payments changed.
    /// </summary>
    public async Task RebalanceAsync(IReadOnlyCollection<Guid> operationIds, CancellationToken cancellationToken)
    {
        var changed = new List<Debt>();

        foreach (var id in operationIds)
        {
            changed.AddRange(await DebtsOfAsync(id, cancellationToken));
            changed.AddRange(await payments.DebtsPaidByAsync(id, cancellationToken));
        }

        await offsets.RebalanceAsync(changed, cancellationToken);
    }

    public async Task RejectAsync(DebtOperation operation, string reason, CancellationToken cancellationToken)
    {
        operation.Reject(reason);

        foreach (var debt in await DebtsOfAsync(operation.Id, cancellationToken))
            debt.Reject();

        // What a refused payment had reserved is available again.
        await RebalanceAsync([operation.Id], cancellationToken);
    }

    public async Task PublishCompletedAsync(DebtOperation operation, CancellationToken cancellationToken)
        => await eventBus.PublishAsync(
            new DebtOperationCompleted(
                operation.Id,
                operation.Kind.ToString(),
                operation.InitiatorUserId,
                operation.GroupId,
                await PartiesAsync(operation, cancellationToken)),
            cancellationToken);

    /// <summary>The debts created by the operation (stored or just added).</summary>
    public async Task<IReadOnlyList<Debt>> DebtsOfAsync(Guid operationId, CancellationToken cancellationToken)
    {
        var stored = await dbContext.Debts.Where(d => d.OperationId == operationId).ToListAsync(cancellationToken);
        return stored.Union(dbContext.Debts.Local.Where(d => d.OperationId == operationId)).ToList();
    }

    private async Task<IReadOnlyList<DebtParty>> PartiesAsync(DebtOperation operation, CancellationToken cancellationToken)
    {
        var known = new Dictionary<Guid, PersonInfo>(await factory.PeopleOfAsync(operation, cancellationToken));

        // Members of an old group may owe each other without being contacts yet: this event makes them so.
        var strangers = operation.InvolvedPersonIds.Where(id => !known.ContainsKey(id)).ToList();

        foreach (var member in await dbContext.GroupMembers.AsNoTracking()
                     .Where(m => strangers.Contains(m.PersonId))
                     .ToListAsync(cancellationToken))
            known[member.PersonId] = new PersonInfo(member.PersonId, member.DisplayName, member.UserId);

        return operation.InvolvedPersonIds
            .Where(known.ContainsKey)
            .Select(id => known[id])
            .Select(p => new DebtParty(p.PersonId, p.Name, p.UserId))
            .ToList();
    }
}
