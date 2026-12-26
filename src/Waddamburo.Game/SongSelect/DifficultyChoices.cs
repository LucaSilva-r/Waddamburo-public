namespace Waddamburo.Game.SongSelect;

/// <summary>
/// What each account chose last in the by-difficulty folder: the course and ★ (course * 10 + ★ - 1) and Nijiiro's order
/// (0 default, 1 not cleared, 2 no full combo, 3 not all 良). Kept in a text file of "baid&lt;tab&gt;stars&lt;tab&gt;order" lines (none:
/// memory only).
/// </summary>
// ponytail: this machine only; TaikOnline has no place for it, so another device starts on its own last choice.
public sealed class DifficultyChoices
{
    private readonly string? _path;
    private readonly Dictionary<long, (int Stars, int Order)> _choices = [];

    public DifficultyChoices(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path))
            return;
        foreach (var line in File.ReadAllLines(path))
            if (line.Split('\t') is [var baid, var stars, var order] && long.TryParse(baid, out var account)
                && int.TryParse(stars, out var index) && index is >= 0 and < 50 && int.TryParse(order, out var by) && by is >= 0 and <= 3)
                _choices[account] = (index, by);
    }

    public (int Stars, int Order)? Of(long baid) => _choices.TryGetValue(baid, out var choice) ? choice : null;

    /// <summary>Keeps a choice; without an <paramref name="order"/> (Green has none) the account's order stays.</summary>
    public void Keep(long baid, int stars, int? order = null)
    {
        var choice = (stars, order ?? Of(baid)?.Order ?? 0);
        if (Of(baid) == choice)
            return;
        _choices[baid] = choice;
        if (_path is null)
            return;
        try
        {
            File.WriteAllLines(_path, _choices.Select(static entry => $"{entry.Key}\t{entry.Value.Stars}\t{entry.Value.Order}"));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error DIFFICULTY_CHOICE_SAVE: {exception.Message}");
        }
    }
}
