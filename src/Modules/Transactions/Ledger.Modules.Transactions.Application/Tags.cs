using FluentValidation;
using Ledger.BuildingBlocks.Application;
using Ledger.BuildingBlocks.Application.Exceptions;
using Ledger.BuildingBlocks.Domain;
using Ledger.Modules.Transactions.Domain;
using Microsoft.EntityFrameworkCore;

namespace Ledger.Modules.Transactions.Application;

public sealed record TagDto(Guid Id, string Name);

/// <param name="Expenses">What I spent: my part of the splits, not their total.</param>
public sealed record TagTotalDto(string Currency, decimal Income, decimal Expenses);

/// <param name="Count">Income, expenses and splits with the tag.</param>
public sealed record TagSummaryDto(Guid Id, string Name, int Count, IReadOnlyList<TagTotalDto> Totals);

public sealed record GetTagsQuery(Guid UserId) : IQuery<IReadOnlyList<TagSummaryDto>>;

public sealed record CreateTagCommand(Guid UserId, string Name) : ICommand<Guid>;

public sealed record RenameTagCommand(Guid UserId, Guid TagId, string Name) : ICommand;

/// <summary>Deletes the tag only: what had it stays as it was.</summary>
public sealed record DeleteTagCommand(Guid UserId, Guid TagId) : ICommand;

/// <summary>Replaces the tags of an income, expense or split.</summary>
public sealed record SetTransactionTagsCommand(Guid UserId, Guid TransactionId, IReadOnlyList<Guid> TagIds) : ICommand;

internal sealed class CreateTagValidator : AbstractValidator<CreateTagCommand>
{
    public CreateTagValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(Tag.NameMaxLength);
}

internal sealed class RenameTagValidator : AbstractValidator<RenameTagCommand>
{
    public RenameTagValidator() => RuleFor(x => x.Name).NotEmpty().MaximumLength(Tag.NameMaxLength);
}

internal sealed class SetTransactionTagsValidator : AbstractValidator<SetTransactionTagsCommand>
{
    public SetTransactionTagsValidator() => RuleFor(x => x.TagIds).NotNull();
}

/// <summary>Puts tags on ledger entries.</summary>
internal sealed class TagBook(ITransactionsDbContext dbContext)
{
    /// <summary>The tags must be the user's.</summary>
    public async Task EnsureOwnedAsync(Guid userId, IReadOnlyCollection<Guid> tagIds, CancellationToken cancellationToken)
    {
        var ids = tagIds.Distinct().ToList();
        var known = await dbContext.Tags.CountAsync(t => t.OwnerId == userId && ids.Contains(t.Id), cancellationToken);

        if (known != ids.Count)
            throw new DomainException("tag.unknown", "One of the tags does not exist anymore.");
    }

    /// <summary>The name, or the name with a number when the user already has a tag called like that.</summary>
    public async Task<string> FreeNameAsync(Guid userId, string name, CancellationToken cancellationToken)
    {
        var used = (await dbContext.Tags.Where(t => t.OwnerId == userId).Select(t => t.Name).ToListAsync(cancellationToken))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;

        for (var n = 2; used.Contains(free); n++)
        {
            var suffix = $" ({n})";
            free = name[..Math.Min(name.Length, Tag.NameMaxLength - suffix.Length)] + suffix;
        }

        return free;
    }

    public void Add(Transaction transaction, IEnumerable<Guid> tagIds)
        => dbContext.EntryTags.AddRange(tagIds.Distinct().Select(id => EntryTag.Create(transaction.EntryId, id)));

    /// <summary>Adds the tags that still exist: a tag deleted meanwhile must not stop money from being recorded.</summary>
    public async Task AddExistingAsync(Transaction transaction, IReadOnlyCollection<Guid> tagIds, CancellationToken cancellationToken)
        => Add(transaction, await dbContext.Tags
            .Where(t => t.OwnerId == transaction.OwnerId && tagIds.Contains(t.Id))
            .Select(t => t.Id)
            .ToListAsync(cancellationToken));
}

internal sealed class TagHandlers(ITransactionsDbContext dbContext, TagBook book)
    : IQueryHandler<GetTagsQuery, IReadOnlyList<TagSummaryDto>>,
      ICommandHandler<CreateTagCommand, Guid>,
      ICommandHandler<RenameTagCommand>,
      ICommandHandler<DeleteTagCommand>,
      ICommandHandler<SetTransactionTagsCommand>
{
    public async Task<IReadOnlyList<TagSummaryDto>> Handle(GetTagsQuery query, CancellationToken cancellationToken)
    {
        var tags = await dbContext.Tags.AsNoTracking()
            .Where(t => t.OwnerId == query.UserId)
            .OrderBy(t => t.Name)
            .ToListAsync(cancellationToken);
        var ids = tags.Select(t => t.Id).ToList();

        var tagged =
            from e in dbContext.EntryTags
            join t in dbContext.Transactions on e.EntryId equals t.EntryId
            where ids.Contains(e.TagId)
                  && t.OwnerId == query.UserId
                  && t.ReversedById == null
                  && EntryTag.TaggableKinds.Contains(t.Kind)
            select new { e.TagId, t.Id };

        var counts = await tagged
            .GroupBy(x => x.TagId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, cancellationToken);

        var amounts = await (
                from x in tagged
                join p in dbContext.Postings on x.Id equals p.TransactionId
                join a in dbContext.LedgerAccounts on p.AccountId equals a.Id
                where a.Type == LedgerAccountType.Income || a.Type == LedgerAccountType.Expense
                group p.Amount by new { x.TagId, p.Currency, a.Type } into g
                select new { g.Key.TagId, g.Key.Currency, g.Key.Type, Amount = g.Sum() })
            .ToListAsync(cancellationToken);

        return tags
            .Select(t => new TagSummaryDto(
                t.Id,
                t.Name,
                counts.GetValueOrDefault(t.Id),
                amounts
                    .Where(a => a.TagId == t.Id)
                    .GroupBy(a => a.Currency)
                    .OrderBy(g => g.Key)
                    .Select(g => new TagTotalDto(
                        g.Key.ToString(),
                        -g.Where(a => a.Type == LedgerAccountType.Income).Sum(a => a.Amount),
                        g.Where(a => a.Type == LedgerAccountType.Expense).Sum(a => a.Amount)))
                    .ToList()))
            .ToList();
    }

    public async Task<Guid> Handle(CreateTagCommand command, CancellationToken cancellationToken)
    {
        await EnsureFreeAsync(command.UserId, command.Name, null, cancellationToken);

        var tag = Tag.Create(command.UserId, command.Name);
        dbContext.Tags.Add(tag);
        await dbContext.SaveChangesAsync(cancellationToken);

        return tag.Id;
    }

    public async Task Handle(RenameTagCommand command, CancellationToken cancellationToken)
    {
        var tag = await GetOwnedAsync(command.UserId, command.TagId, cancellationToken);
        await EnsureFreeAsync(command.UserId, command.Name, tag.Id, cancellationToken);

        tag.Rename(command.Name);
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(DeleteTagCommand command, CancellationToken cancellationToken)
    {
        // Its rows in entry_tags go with it (cascade).
        dbContext.Tags.Remove(await GetOwnedAsync(command.UserId, command.TagId, cancellationToken));
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    public async Task Handle(SetTransactionTagsCommand command, CancellationToken cancellationToken)
    {
        var id = new TransactionId(command.TransactionId);
        var transaction = await dbContext.Transactions.AsNoTracking()
            .SingleOrDefaultAsync(t => t.Id == id && t.OwnerId == command.UserId, cancellationToken)
            ?? throw new NotFoundException("Transaction", command.TransactionId);

        if (!EntryTag.TaggableKinds.Contains(transaction.Kind))
            throw new DomainException("tag.kind", "Only income, expenses and splits can have tags.");

        await book.EnsureOwnedAsync(command.UserId, command.TagIds, cancellationToken);

        var wanted = command.TagIds.ToHashSet();
        var current = await dbContext.EntryTags.Where(e => e.EntryId == transaction.EntryId).ToListAsync(cancellationToken);

        dbContext.EntryTags.RemoveRange(current.Where(e => !wanted.Contains(e.TagId)));
        book.Add(transaction, wanted.Except(current.Select(e => e.TagId)));

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<Tag> GetOwnedAsync(Guid userId, Guid tagId, CancellationToken cancellationToken)
        => await dbContext.Tags.SingleOrDefaultAsync(t => t.Id == tagId && t.OwnerId == userId, cancellationToken)
           ?? throw new NotFoundException("Tag", tagId);

    private async Task EnsureFreeAsync(Guid userId, string name, Guid? exceptId, CancellationToken cancellationToken)
    {
        var lower = name.Trim().ToLowerInvariant();

        if (await dbContext.Tags.AnyAsync(
                t => t.OwnerId == userId && t.Id != exceptId && t.Name.ToLower() == lower, cancellationToken))
            throw new DomainException("tag.duplicate", "You already have a tag with that name.");
    }
}
