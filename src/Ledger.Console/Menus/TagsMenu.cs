using Ledger.Console.Api;

namespace Ledger.Console.Menus;

/// <summary>My private tags (e.g. a trip) with what I spent and earned in each.</summary>
public sealed class TagsMenu(LedgerApiClient api) : Menu
{
    protected override string Title => "TAGS";

    protected override IReadOnlyList<(string, Func<CancellationToken, Task>)> Actions =>
    [
        ("List tags with what they add up to", ListAsync),
        ("Create tag", CreateAsync),
        ("Rename tag", RenameAsync),
        ("Delete tag", DeleteAsync)
    ];

    private async Task ListAsync(CancellationToken ct)
    {
        ConsoleUi.Table(await api.TagsAsync(ct),
            ("Name", t => t.Name),
            ("Movements", t => t.Count.ToString()),
            ("Spent", t => string.Join(" + ", t.Totals.Where(x => x.Expenses != 0).Select(x => ConsoleUi.Money(x.Expenses, x.Currency)))),
            ("Earned", t => string.Join(" + ", t.Totals.Where(x => x.Income != 0).Select(x => ConsoleUi.Money(x.Income, x.Currency)))));
        ConsoleUi.Pause();
    }

    private async Task CreateAsync(CancellationToken ct)
    {
        var name = ConsoleUi.ReadText("Name: ");
        await api.CreateTagAsync(name, ct);
        ConsoleUi.Success($"Tag '{name}' created.");
    }

    private async Task RenameAsync(CancellationToken ct)
    {
        if (ConsoleUi.Choose("Tag", await api.TagsAsync(ct), t => t.Name) is not { } tag)
        {
            ConsoleUi.Pause();
            return;
        }

        await api.RenameTagAsync(tag.Id, ConsoleUi.ReadText("New name: "), ct);
        ConsoleUi.Success("Tag renamed.");
    }

    private async Task DeleteAsync(CancellationToken ct)
    {
        if (ConsoleUi.Choose("Tag", await api.TagsAsync(ct), t => t.Name) is not { } tag
            || !ConsoleUi.Confirm($"Delete '{tag.Name}'? The {tag.Count} movements that have it stay as they are."))
        {
            ConsoleUi.Pause();
            return;
        }

        await api.DeleteTagAsync(tag.Id, ct);
        ConsoleUi.Success($"Tag '{tag.Name}' deleted.");
    }

    /// <summary>Lets the user add and remove tags until they are done. Asks nothing if they have no tags.</summary>
    internal static async Task<IReadOnlyList<Guid>> ChooseAsync(
        LedgerApiClient api, IEnumerable<Guid> current, CancellationToken ct)
    {
        var chosen = current.ToHashSet();
        var tags = await api.TagsAsync(ct);

        while (tags.Count > 0
               && ConsoleUi.Choose(
                   "Tags: choose one to add or remove it (0 = done)", tags,
                   t => chosen.Contains(t.Id) ? $"{t.Name} [x]" : t.Name, allowNone: true) is { } tag)
        {
            if (!chosen.Remove(tag.Id))
                chosen.Add(tag.Id);
        }

        return chosen.ToList();
    }
}
