namespace Ledger.Modules.Debts.Domain;

/// <summary>An old group that was already turned into debts between its members and a tag.</summary>
public sealed class ClosedGroup
{
    private ClosedGroup()
    {
    }

    public Guid GroupId { get; private set; }
    public DateTimeOffset ClosedAt { get; private set; }

    public static ClosedGroup Create(Guid groupId, DateTimeOffset closedAt) => new() { GroupId = groupId, ClosedAt = closedAt };
}
