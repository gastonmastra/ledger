using Ledger.BuildingBlocks.Domain;

namespace Ledger.Modules.Transactions.Domain;

/// <summary>A user's own label to see some income, expenses and splits together (e.g. a trip). Nobody else sees it.</summary>
public sealed class Tag
{
    public const int NameMaxLength = 100;

    private Tag()
    {
        Name = null!;
    }

    public Guid Id { get; private set; }
    public Guid OwnerId { get; private set; }
    public string Name { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }

    public static Tag Create(Guid ownerId, string name)
        => new()
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Name = Clean(name),
            CreatedAt = DateTimeOffset.UtcNow
        };

    public void Rename(string name) => Name = Clean(name);

    private static string Clean(string name)
    {
        var clean = name?.Trim() ?? "";

        if (clean.Length is 0 or > NameMaxLength)
            throw new DomainException("tag.name", $"A tag needs a name of at most {NameMaxLength} characters.");

        return clean;
    }
}

/// <summary>A tag on a ledger entry. It belongs to the entry, not to a version: edits and restores keep it.</summary>
public sealed class EntryTag
{
    /// <summary>What can be tagged: what the user earns and spends, their part of a split included.</summary>
    public static readonly TransactionKind[] TaggableKinds =
        [TransactionKind.Income, TransactionKind.Expense, TransactionKind.Split];

    private EntryTag()
    {
    }

    public TransactionId EntryId { get; private set; }
    public Guid TagId { get; private set; }

    public static EntryTag Create(TransactionId entryId, Guid tagId) => new() { EntryId = entryId, TagId = tagId };
}
