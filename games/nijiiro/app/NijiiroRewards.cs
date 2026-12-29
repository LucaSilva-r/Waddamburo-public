using System.Text.Json;
using System.Text.Json.Serialization;
using Waddamburo.Game.Scores;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Each player's Nijiiro AI battle rewards until their TaikOnline profile has them: up to which win count they were
/// handed out, and the title and costume put on, shown over the profile's own. Kept in a JSON file by baid (none:
/// memory only).
/// </summary>
/// <remarks>
/// The server refuses a reward until it has verified the win, and may be out of reach: what is worn waits here and is
/// sent again (<see cref="Unsent"/>). It gives way when the profile's own title or costume changes: that one is newer.
/// </remarks>
internal sealed class NijiiroRewards
{
    internal const string FileName = "nijiiro-rewards.json";

    /// <summary>A title or costume put on, and the profile's own it covers.</summary>
    internal sealed record WornTitle(int Id, string Text, int Plate, string? OwnText, int OwnPlate);

    /// <summary>Preset: the costume set it goes into (from 0); null: the one worn.</summary>
    internal sealed record WornCostume(int[] Costume, int[] Own, int? Preset = null);

    /// <summary>Refused: when the server first refused what is worn.</summary>
    internal sealed record Player(int Seen = 0, WornTitle? Title = null, WornCostume? Costume = null, DateTimeOffset? Refused = null);

    // A win is verified within minutes; one refused for this long is not coming.
    private static readonly TimeSpan GiveUp = TimeSpan.FromDays(1);

    private readonly string? _path;
    private readonly Dictionary<long, Player> _players = [];
    private readonly Dictionary<long, WornTitle?> _before = []; // the title a reward being tried on covers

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
    public int Seen(ScoreProfile profile) => Math.Max(of(profile.Baid).Seen, profile.NijiiroRewardsSeen ?? 0);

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

    /// <summary>
    /// Puts a title on a profile <see cref="Apply"/> gave. Id 0 is the title worn before the last one, put back.
    /// </summary>
    public ScoreProfile Wear(ScoreProfile profile, int id, string title, int plate)
    {
        var player = of(profile.Baid);
        if (id == 0)
            save(profile.Baid, player with { Title = _before.GetValueOrDefault(profile.Baid) is { } before && (before.Text, before.Plate) == (title, plate) ? before : null });
        else
        {
            _before[profile.Baid] = player.Title;
            var (own, ownPlate) = player.Title is { } worn ? (worn.OwnText, worn.OwnPlate) : (profile.Title, profile.TitlePlate);
            save(profile.Baid, player with { Title = new(id, title, plate, own, ownPlate), Refused = null });
        }
        return profile with { Title = title, TitlePlate = plate };
    }

    /// <summary>Puts a costume ([kigurumi, head, body, face, puchi]) on, into a preset (null: the one worn).</summary>
    public ScoreProfile Wear(ScoreProfile profile, int[] costume, int? preset)
    {
        var player = of(profile.Baid);
        save(profile.Baid, player with
        {
            Costume = new(costume, player.Costume?.Own ?? costumeOf(profile), preset ?? player.Costume?.Preset),
            Refused = null,
        });
        return profile with { Look = (profile.Look ?? DefaultLook) with { Costume = costume } };
    }

    /// <summary>What the player's TaikOnline profile does not have yet; null: nothing.</summary>
    public Player? Unsent(ScoreProfile profile) => of(profile.Baid) is var player
        && (player.Title is not null || player.Costume is not null || player.Seen > (profile.NijiiroRewardsSeen ?? int.MaxValue)) ? player : null;

    /// <summary>The server took <paramref name="sent"/> but for what it <paramref name="refused"/> ("title", "costume").</summary>
    public void Sent(long baid, Player sent, IReadOnlyCollection<string> refused, DateTimeOffset now)
    {
        var player = of(baid);
        var over = refused.Count > 0 && sent.Refused is { } since && now - since > GiveUp;
        // Only what was sent: something put on meanwhile is still to go.
        if (player.Title == sent.Title && (over || !refused.Contains("title")))
            player = player with { Title = null };
        if (player.Costume == sent.Costume && (over || !refused.Contains("costume")))
            player = player with { Costume = null };
        save(baid, player with { Refused = refused.Count > 0 && !over ? player.Refused ?? now : null });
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
