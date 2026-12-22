using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Debts.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Debts.Application.Projections;

public sealed record ProjectContactCommand(Guid ContactId, Guid OwnerId, Guid PersonId, string Name, Guid? LinkedUserId) : ICommand;

/// <param name="MergedIntoContactId">The contact was merged into another contact of the same owner.</param>
public sealed record ProjectContactLinkCommand(Guid ContactId, Guid PersonId, Guid LinkedUserId, Guid? MergedIntoContactId = null) : ICommand;

public sealed record ProjectUserCommand(Guid UserId, string DisplayName) : ICommand;

public sealed record ProjectWalletCommand(Guid WalletId, Guid UserId, string Currency) : ICommand;

public sealed record RemoveWalletProjectionCommand(Guid WalletId) : ICommand;

public sealed record ProjectBooksLockCommand(Guid UserId, DateTimeOffset? LockedUntil) : ICommand;

internal sealed class ProjectionHandlers(IDebtsDbContext dbContext)
    : ICommandHandler<ProjectContactCommand>,
      ICommandHandler<ProjectContactLinkCommand>,
      ICommandHandler<ProjectUserCommand>,
      ICommandHandler<ProjectWalletCommand>,
      ICommandHandler<RemoveWalletProjectionCommand>,
      ICommandHandler<ProjectBooksLockCommand>
{
    public async Task Handle(ProjectBooksLockCommand command, CancellationToken cancellationToken)
    {
        var existing = await dbContext.BooksLocks.SingleOrDefaultAsync(x => x.UserId == command.UserId, cancellationToken);

        if (existing is null)
            dbContext.BooksLocks.Add(DebtBooksLock.Create(command.UserId, command.LockedUntil));
        else
            existing.Set(command.LockedUntil);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(ProjectContactCommand command, CancellationToken cancellationToken)
    {
        if (await dbContext.Contacts.AnyAsync(x => x.ContactId == command.ContactId, cancellationToken))
            return;

        dbContext.Contacts.Add(DebtContact.Create(
            command.ContactId, command.OwnerId, command.PersonId, command.Name, command.LinkedUserId));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(ProjectContactLinkCommand command, CancellationToken cancellationToken)
    {
        var contact = await dbContext.Contacts.SingleOrDefaultAsync(x => x.ContactId == command.ContactId, cancellationToken)
            ?? throw new BuildingBlocks.Application.Exceptions.NotYetAvailableException(
                $"Contact '{command.ContactId}' is not projected yet.");

        if (command.MergedIntoContactId is not null)
            contact.MarkMerged(command.LinkedUserId);
        else
            contact.Link(command.PersonId, command.LinkedUserId);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(ProjectUserCommand command, CancellationToken cancellationToken)
    {
        if (await dbContext.Users.AnyAsync(x => x.UserId == command.UserId, cancellationToken))
            return;

        dbContext.Users.Add(DebtUser.Create(command.UserId, command.DisplayName));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(ProjectWalletCommand command, CancellationToken cancellationToken)
    {
        if (await dbContext.Wallets.AnyAsync(x => x.WalletId == command.WalletId, cancellationToken))
            return;

        dbContext.Wallets.Add(DebtWallet.Create(command.WalletId, command.UserId, Currencies.Parse(command.Currency)));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(RemoveWalletProjectionCommand command, CancellationToken cancellationToken)
    {
        var wallet = await dbContext.Wallets.SingleOrDefaultAsync(x => x.WalletId == command.WalletId, cancellationToken);

        if (wallet is null)
            return;

        dbContext.Wallets.Remove(wallet);
        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
