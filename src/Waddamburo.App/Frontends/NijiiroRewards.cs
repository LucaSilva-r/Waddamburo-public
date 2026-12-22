using System.Text.Json;
using System.Text.Json.Serialization;
using Waddamburo.Game.Scores;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Each player's Nijiiro AI battle rewards on this machine: up to which win count they were handed out, and the title
/// and costume put on from them, over the profile's own. Kept in a JSON file by baid (none: memory only).
/// </summary>
/// <remarks>
/// TaikOnline's profiles hold Green's items, which these are not. What a player wears stays until their profile's own
/// title or costume changes: then that one is newer.<br/>
/// ponytail: one machine's; on another one the rewards are handed out again. The server's when it knows Nijiiro's items.
/// </remarks>
internal sealed class NijiiroRewards
{
    internal const string FileName = "nijiiro-rewards.json";

    /// <summary>A title or costume put on, and the profile's own it covers.</summary>
    internal sealed record WornTitle(string Text, int Plate, string? OwnText, int OwnPlate);

    internal sealed record WornCostume(int[] Costume, int[] Own);

    internal sealed record Player(int Seen = 0, WornTitle? Title = null, WornCostume? Costume = null);

    private readonly string? _path;
    private readonly Dictionary<long, Player> _players = [];

    public NijiiroRewards(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path))
            return;
        try
        {
            using var stream = File.OpenRead(path);
            _players = JsonSerializer.Deserialize(stream, NijiiroRewardsJson.Default.DictionaryInt64Player) ?? [];
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            Console.Error.WriteLine($"Error NIJIIRO_REWARDS_LOAD: {exception.Message}");
        }
    }

    /// <summary>The win count up to which the player got their rewards.</summary>
    public int Seen(long baid) => of(baid).Seen;

    public void SetSeen(long baid, int wins) => save(baid, of(baid) with { Seen = Math.Max(of(baid).Seen, wins) });

    /// <summary>The profile as its player goes about in Nijiiro. Applying it again changes nothing.</summary>
    public ScoreProfile Apply(ScoreProfile profile)
    {
        var player = of(profile.Baid);
        if (player.Title is { } title && (profile.Title ?? "", profile.TitlePlate) != (title.Text, title.Plate))
        {
            if ((profile.Title, profile.TitlePlate) == (title.OwnText, title.OwnPlate))
                profile = profile with { Title = title.Text, TitlePlate = title.Plate };
            else
                player = player with { Title = null };
        }
        if (player.Costume is { } costume && !costumeOf(profile).AsSpan().SequenceEqual(costume.Costume))
        {
            if (costumeOf(profile).AsSpan().SequenceEqual(costume.Own))
                profile = profile with { Look = (profile.Look ?? DefaultLook) with { Costume = costume.Costume } };
            else
                player = player with { Costume = null };
        }
        if (player != of(profile.Baid))
            save(profile.Baid, player);
        return profile;
    }

    /// <summary>Puts a title on a profile <see cref="Apply"/> gave; the profile's own one takes the other off.</summary>
    public ScoreProfile Wear(ScoreProfile profile, string title, int plate)
    {
        var (own, ownPlate) = of(profile.Baid).Title is { } worn ? (worn.OwnText, worn.OwnPlate) : (profile.Title, profile.TitlePlate);
        save(profile.Baid, of(profile.Baid) with { Title = (title, plate) == (own ?? "", ownPlate) ? null : new(title, plate, own, ownPlate) });
        return profile with { Title = title, TitlePlate = plate };
    }

    /// <summary>Puts a costume ([kigurumi, head, body, face, puchi]) on, as <see cref="Wear(ScoreProfile, string, int)"/> does a title.</summary>
    public ScoreProfile Wear(ScoreProfile profile, int[] costume)
    {
        var own = of(profile.Baid).Costume?.Own ?? costumeOf(profile);
        save(profile.Baid, of(profile.Baid) with { Costume = costume.AsSpan().SequenceEqual(own) ? null : new(costume, own) });
        return profile with { Look = (profile.Look ?? DefaultLook) with { Costume = costume } };
    }

    // For a player without a look (this PC's guest).
    private static DonLook DefaultLook => Waddamburo.Skins.Nijiiro.Lua.NijiiroLuaScreen.DefaultLook;

    private static int[] costumeOf(ScoreProfile profile) => profile.Look?.Costume ?? DefaultLook.Costume;

    private Player of(long baid) => _players.GetValueOrDefault(baid) ?? new();

    private void save(long baid, Player player)
    {
        _players[baid] = player;
        if (_path is null)
            return;
        try
        {
            File.WriteAllText(_path + ".tmp", JsonSerializer.Serialize(_players, NijiiroRewardsJson.Default.DictionaryInt64Player));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"Error NIJIIRO_REWARDS_SAVE: {exception.Message}");
        }
    }
}

[JsonSerializable(typeof(Dictionary<long, NijiiroRewards.Player>))]
internal sealed partial class NijiiroRewardsJson : JsonSerializerContext;
