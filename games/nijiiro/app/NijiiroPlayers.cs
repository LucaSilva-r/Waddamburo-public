using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Who plays, as Nijiiro's screens show and ask for them (the game's Lua through <see cref="INijiiroPlayerData"/>, our scripts
/// through the flow): names, looks and outfits, play options, scores, the rewards they wear, and the cabinet's card.
/// </summary>
/// <param name="shell">The running game.</param>
/// <param name="rewards">What each player got and wears.</param>
internal sealed class NijiiroPlayers(GameShell shell, NijiiroRewards rewards) : INijiiroPlayerData
{
    /// <summary>The installation's words and guest outfits.</summary>
    public NijiiroCatalogData? Catalog { get; set; }

    /// <summary>The screen shows a lone right-drum player as 1P.</summary>
    public bool RightSolo { get; set; }

    /// <summary>The song just played is counted already.</summary>
    public bool OnResults { get; set; }

    /// <summary>The outfit each drum chose at the entry (0: the player's own).</summary>
    public int[] Costumes { get; } = new int[2];

    private readonly int[][]?[] _guestOutfits = new int[][]?[2]; // this credit's, for players without an account

    /// <summary>A new credit: nobody has chosen an outfit.</summary>
    public void ForgetOutfits()
    {
        Array.Clear(Costumes);
        Array.Clear(_guestOutfits);
    }

    /// <summary>A player who moves to the other drum takes their outfit along.</summary>
    public void SwapOutfits()
    {
        (Costumes[0], Costumes[1]) = (Costumes[1], Costumes[0]);
        (_guestOutfits[0], _guestOutfits[1]) = (_guestOutfits[1], _guestOutfits[0]);
    }

    public ScoreProfile Dressed(ScoreProfile profile) => rewards.Apply(profile);

    /// <summary>What this drum's Don-chan wears for a player (null: a guest), with the outfit chosen.</summary>
    public DonLook? LookOf(int side, ScoreProfile? profile) =>
        NijiiroLuaScreen.Preset(profile is null ? guestLook(side, side) : rewards.Apply(profile).Look, Costumes[side]);

    // (With an online partner beside them everyone stays on their own drum's side.)
    public int MapSide(int side) => RightSolo && shell.Credit.PartnerSide is null && (uint)side < 2 ? 1 - side : side;

    public NijiiroOptions Options(int side)
    {
        side = MapSide(side);
        var options = TaikoGuest.Options[side];
        return new NijiiroOptions(options.SpeedIndex, options.Doron, options.Abekobe, (int)options.Random, TaikoGuest.Tones[side],
            options.NotePosition, options.SongSkip ? 1 : 0, options.VoiceOff ? 1 : 0);
    }

    public void SetOptions(int side, NijiiroOptions options)
    {
        var tone = options.Tone is >= 0 and < 20 && ToneAllowed(side, options.Tone) ? options.Tone : 0;
        side = MapSide(side);
        TaikoGuest.Tones[side] = tone;
        TaikoGuest.Options[side] = TaikoGuest.Options[side] with
        {
            SpeedIndex = Math.Clamp(options.Speed, 0, TaikoPlayOptions.Speeds.Length - 1),
            NotePosition = Math.Clamp(options.NoteDrawAdjust, -5, 5),
            Doron = options.Doron,
            Abekobe = options.Reverse,
            Random = (TaikoRandom)Math.Clamp(options.Random, 0, 2),
            SongSkip = options.EnsoSkip != 0,
            VoiceOff = options.VoiceSkip != 0,
        };
    }

    public Waddamburo.Game.Scores.DonLook? Look(int side)
    {
        if ((uint)side >= 2) return null;
        var player = MapSide(side);
        return NijiiroLuaScreen.Preset(TaikoGuest.Profiles[player] is { } profile ? profile.Look : guestLook(side, player), Costumes[player]);
    }

    // Don-chan as 1P, Katsu-chan as 2P, with the outfits a guest may choose from.
    private Waddamburo.Game.Scores.DonLook guestLook(int shown, int player)
    {
        var don = NijiiroLuaScreen.DefaultLook;
        return (shown == 0 ? don : don with { Face = don.Body, Body = don.Face }) with
        {
            Presets = _guestOutfits[player] ??= Catalog?.GuestPresets(Random.Shared) ?? [],
        };
    }

    // What the players wear from their rewards, over the profiles they were seated with (or a newer one the server sent).
    public void Dress()
    {
        receive();
        for (var side = 0; side < 2; side++)
            if (TaikoGuest.Profiles[side] is { } profile && rewards.Apply(profile) is var dressed && dressed != profile)
                setProfile(side, dressed);
        for (var side = 0; side < 2; side++)
            if (TaikoGuest.Profiles[side] is { } profile)
                send(profile);
    }

    private readonly List<(Task<List<string>?> Answer, NijiiroRewards.Player What, long Baid)> _sent = [];

    // Puts them on the TaikOnline profile, between scenes: asked again at the next one while the server refuses (the win
    // is not verified yet) or does not answer.
    private void send(ScoreProfile profile)
    {
        if (_sent.Any(sent => sent.Baid == profile.Baid) || rewards.Unsent(profile) is not { } unsent || shell.Sync.ServerFor(profile) is not var (client, baid))
            return;
        var answer = Task.Run<List<string>?>(async () =>
        {
            try
            {
                return await client.NijiiroRewardsAsync(unsent.Seen, unsent.Title?.Id, unsent.Costume?.Costume, unsent.Costume?.Preset, baid).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException)
            {
                Console.Error.WriteLine($"Warning REWARDS: the server did not take Nijiiro's rewards ({exception.Message}).");
                return null;
            }
        });
        _sent.Add((answer, unsent, profile.Baid));
    }

    // The answers that came since the last scene.
    private void receive()
    {
        var answered = _sent.Where(static sent => sent.Answer.IsCompleted).ToArray();
        _sent.RemoveAll(answered.Contains);
        foreach (var (answer, what, baid) in answered)
        {
            if (answer.Result is not { } refused)
                continue;
            rewards.Sent(baid, what, refused, DateTimeOffset.UtcNow);
            for (var side = 0; side < 2; side++)
                if (TaikoGuest.Profiles[side] is { } profile && profile.Baid == baid)
                    TaikoGuest.Profiles[side] = profile with { NijiiroRewardsSeen = Math.Max(profile.NijiiroRewardsSeen ?? 0, what.Seen) };
        }
    }

    private void setProfile(int side, ScoreProfile profile)
    {
        TaikoGuest.Profiles[side] = profile;
        shell.Don?.SetLook(side, profile.Look);
    }

    public void Wear(int side, int titleId, string title, int plate)
    {
        side = MapSide(side);
        if (TaikoGuest.Profiles[side] is { } profile)
            setProfile(side, rewards.Wear(profile, titleId, title, plate));
    }

    public void Wear(int side, int[] costume)
    {
        side = MapSide(side);
        if (TaikoGuest.Profiles[side] is not { } profile)
            return;
        var preset = Costumes[side] - 1; // the entry's costume set: it takes the reward, and is the one worn from now on
        Costumes[side] = 0;
        setProfile(side, rewards.Wear(profile, costume, preset >= 0 ? preset : null));
    }

    public int TitlePlate(int side) => TaikoGuest.TitlePlate(MapSide(side));

    public bool ToneAllowed(int side, int tone) =>
        TaikoGuest.Profiles.ElementAtOrDefault(MapSide(side))?.Locked?.Tones?.Contains(tone) != true;

    public int CrownCourse(int side) => TaikoGuest.LastCourse[MapSide(side)] ?? (int)TaikoCourse.Oni;

    public int Stages => shell.Arcade.Home ? 1 : shell.Arcade.SongsPerSession;

    // The song being picked or played; on the results, which come after it is counted, the one just played.
    public int Stage => shell.Arcade.Home ? 1 : Math.Clamp(shell.Credit.SongsPlayed + (OnResults ? 0 : 1), 1, Stages);

    /// <summary>The cabinet's card reader (home has one that never reads).</summary>
    public NijiiroCardTouch Reader { get; } = new();

    public NijiiroCardTouch? Card => shell.Arcade.Home ? null : Reader;

    public bool CardPlaying => Reader.Card is { } card && TaikoGuest.Profiles.Any(profile => profile?.Baid == card.Baid);

    public void ClaimCard(int side)
    {
        if (Reader.Card is not { } read)
            return;
        var card = rewards.Apply(read);
        shell.CardClaimed(side, card);
        shell.Don?.SetLook(side, card.Look);
    }

    public void ReadCard()
    {
        if (shell.Arcade.Home || !Reader.Waiting)
            return;
        if (shell.Sync.Pairing?.Looking == true)
            Reader.Read();
        else if (shell.TakeCardFailure())
            Reader.Reject();
        else if (shell.TakeCard() is { } card)
            Reader.Accept(card);
    }

    public bool TwoPlayers => shell.Credit.TwoPlayers;

    public bool TimerFrozen => shell.Arcade.Home || shell.Arcade.TimerFreeze || !shell.Options.Countdown;

    public bool English => shell.Arcade.Language != "ja";

    public bool HasAccount(int side) => TaikoGuest.Profiles.ElementAtOrDefault(MapSide(side)) is not null;

    // A guest's is the game's own for the place they are shown in (a lone right-drum player's is 1P's).
    public string? Name(int side) => (uint)side >= 2 ? null
        : TaikoGuest.Profiles[MapSide(side)] is null && Catalog?.Wordlist.GetValueOrDefault($"name_entry_default_name_0{side + 1}")
            is { Length: > 0 } name ? name : TaikoGuest.Name(MapSide(side));

    public string? Title(int side) => (uint)side < 2 ? TaikoGuest.Title(MapSide(side)) : null;

    public IEnumerable<(long Score, int Crown)> Bests(int side, int course) =>
        [.. songs().Keys.Select(song => best(side, song, course)).OfType<(long Score, int Crown)>()];

    private Dictionary<string, SongDescriptor>? _songs;

    public void ForgetSongs() => _songs = null;

    public void ForgetSections() => _sectionCrowns.Clear();

    private Dictionary<string, SongDescriptor> songs() => _songs ??= shell.SongCatalog.Categories
        .SelectMany(static category => category.Songs)
        .Select(static entry => entry.Descriptor)
        .Where(static descriptor => descriptor.Key.Source == SongSourceKind.Nijiiro)
        .DistinctBy(static descriptor => descriptor.Key.StableId)
        .ToDictionary(static descriptor => descriptor.Key.StableId);

    private (long Score, int Crown)? best(int side, string songId, int course)
    {
        if (!songs().TryGetValue(songId, out var song) || song.Charts.FirstOrDefault(chart => chart.Course == (TaikoCourse)course) is not { } chart)
            return null;
        return shell.Best(MapSide(side), chart.Key.ToString()) is { } kept ? (kept.Score, (int)kept.Crown) : null;
    }

    // Asked for every song shown; a finished battle clears them.
    private readonly Dictionary<(long Baid, string Chart), IReadOnlyList<int>> _sectionCrowns = [];

    public IReadOnlyList<int> SectionCrowns(long baid, SongChartDescriptor chart)
    {
        var key = chart.Key.ToString();
        if (_sectionCrowns.TryGetValue((baid, key), out var known))
            return known;
        return _sectionCrowns[(baid, key)] = shell.Sync.Scores is { } scores && scores.ChartHashOf(key) is { } sha
            && scores.AiSectionBest(baid, sha) is { } best ? [.. best.Select(static section => section.Crown)] : [];
    }
}
