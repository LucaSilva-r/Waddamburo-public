using System.Globalization;

namespace Waddamburo.Game.Gameplay;

/// <summary>
/// Each account's last play options and drum sound, as the cabinets keep them on the card: back on its next credit. Every
/// frontend has its own (one game's menu cannot show or undo another's). Kept in a text file of "baid&lt;tab&gt;frontend&lt;tab&gt;
/// options bits&lt;tab&gt;note position&lt;tab&gt;song skip&lt;tab&gt;voice off&lt;tab&gt;tone" lines (none: memory only).
/// </summary>
// ponytail: this machine only, like DifficultyChoices; TaikOnline has no place for it.
public sealed class PlayChoices
{
    private readonly string? _path;
    private readonly Dictionary<(long Baid, string Frontend), (TaikoPlayOptions Options, int Tone)> _choices = [];

    public PlayChoices(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path))
            return;
        foreach (var line in File.ReadAllLines(path))
            if (line.Split('\t') is [var baid, { Length: > 0 } frontend, .. { Length: 5 } rest] && long.TryParse(baid, NumberStyles.Integer, CultureInfo.InvariantCulture, out var account)
                && rest.Select(static field => int.TryParse(field, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : (int?)null).ToArray()
                    is [>= 0 and var bits, >= -5 and <= 5 and var position, 0 or 1, 0 or 1, >= 0 and var tone] fields)
                _choices[(account, frontend)] = (TaikoPlayOptions.FromBits(bits) with
                {
                    NotePosition = position, SongSkip = fields[2] == 1, VoiceOff = fields[3] == 1,
                }, tone);
    }

    public (TaikoPlayOptions Options, int Tone)? Of(long baid, string frontend) =>
        _choices.TryGetValue((baid, frontend), out var choice) ? choice : null;

    public void Keep(long baid, string frontend, TaikoPlayOptions options, int tone)
    {
        if ((Of(baid, frontend) ?? default) == (options, tone))
            return;
        _choices[(baid, frontend)] = (options, tone);
        if (_path is null)
            return;
        try
        {
            File.WriteAllLines(_path, _choices.Select(static entry => string.Create(CultureInfo.InvariantCulture,
                $"{entry.Key.Baid}\t{entry.Key.Frontend}\t{entry.Value.Options.Bits}\t{entry.Value.Options.NotePosition}\t{(entry.Value.Options.SongSkip ? 1 : 0)}\t{(entry.Value.Options.VoiceOff ? 1 : 0)}\t{entry.Value.Tone}")));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error PLAY_CHOICES_SAVE: {exception.Message}");
        }
    }
}
