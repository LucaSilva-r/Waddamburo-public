using Waddamburo.Catalog;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Song Select on our own script (skins/nijiiro/song_select): its flow is the engine's (SongSelectFlow); this adds what is
/// Nijiiro's own on that screen (name plates, Don-chan, the records board) and keeps what the results ask for.
/// </summary>
internal sealed partial class NijiiroSceneFlow
{
    private bool own => Shell.Active.Id == FlowScenes.SongSelect;

    // The engine's flow under a screen on our script; null: the game's Lua runs it.
    private FlowScene? ownFlow => own ? songSelect : ownEntry ? entry : null;

    public override bool Back() => ownFlow?.Back() == true;

    private LumenPlayer? _own; // the movie told
    private (object?, object?, string?, string?) _ownTold;

    /// <summary>The installation's folders for the engine's Song Select (SongSelectSetup.Folders).</summary>
    public IReadOnlyList<SongSelectFolder> SongFolders() => (_installation ??= open())?.Catalog is { } catalog ? songFolders(catalog) : [];

    // A credit draws one song at random: the song drawn was played (the script reports it).
    private bool _randomUsed;

    private void enterOwn()
    {
        _own = null;
        songSelect.DonMotion = NijiiroLuaScreen.MoveDon;
        songSelect.MovieJoins = true;
        songSelect.ChartSections = sections;
        if (NijiiroLuaScreen.Don is not { } don)
            return;
        don.Reset();
    }

    // The plates, the records and the songs of the credit: told again when a player changes under the screen.
    private void tellOwn()
    {
        if (Shell.Active.Player.Layers.Select(static layer => layer.Player).FirstOrDefault(static movie => movie.UsesProvider) is not { } movie)
            return;
        movie.Publish("song.uraGlitch", LumenHostValue.FromBoolean(Shell.Arcade.GlitchUra || cursorUid() == GlitchSong));
        var now = (TaikoGuest.Profiles[0], TaikoGuest.Profiles[1], Name(0), Name(1));
        if (movie == _own && now == _ownTold)
            return;
        (_own, _ownTold) = (movie, now);
        NijiiroLuaScreen.BindDon(movie);
        movie.Publish("song.stage", LumenHostValue.FromNumber(Stage));
        movie.Publish("song.stages", Shell.Arcade.Home ? LumenHostValue.Undefined : LumenHostValue.FromNumber(Stages));
        movie.Publish("song.randomUsed", LumenHostValue.FromBoolean(_randomUsed && !Shell.Arcade.Home));
        if (Shell.Credit.AiBattle)
        {
            var (wins, toNext) = aiBattleWins;
            movie.Publish("ai.mood", LumenHostValue.FromNumber(Shell.Credit.AiMood));
            movie.Publish("ai.wins", LumenHostValue.FromNumber(wins));
            movie.Publish("ai.toReward", HasAccount(0) ? LumenHostValue.FromNumber(toNext) : LumenHostValue.Undefined);
        }
        for (var side = 0; side < 2; side++)
        {
            if (side == 1 && Shell.Credit.AiBattle)
            {
                Shell.Don?.SetLook(side, NijiiroLuaScreen.AiDonLook);
                continue; // the script names him
            }
            Shell.Don?.SetLook(side, Look(side));
            NijiiroGameplaySkin.SetNamePlate(movie, side, Name(side) ?? "", Title(side) ?? "", TitlePlate(side), $"main/plate_{side + 1}p_instance/main");
            tellRecord(movie, side);
        }
    }

    private const int GlitchSong = 993; // 彁, the one whose board breaks up as it turns to ura

    private int? cursorUid() => songSelect.Cursor()?.Song.Descriptor.Key is { Source: SongSourceKind.Nijiiro } key
        ? _installation?.Catalog.Songs.FirstOrDefault(song => song.Id == key.StableId)?.UniqueId : null;

    // The songs with each result, for the player's board.
    private void tellRecord(LumenPlayer movie, int side)
    {
        var course = Math.Clamp(crownCourse(side), 0, 3);
        movie.Publish("player.recordCourse", LumenHostValue.FromNumber(course), side + 1);
        var record = new int[10];
        if (HasAccount(side))
            foreach (var (score, crown) in bests(side, course))
            {
                if (crown is >= 1 and <= 3)
                    record[crown - 1]++;
                if (NijiiroLuaScreen.ScoreRank(score) is > 0 and var rank)
                    record[2 + rank]++;
            }
        for (var index = 0; index < record.Length; index++)
            movie.PublishItem("player.record", index, HasAccount(side) ? LumenHostValue.FromNumber(record[index]) : LumenHostValue.Undefined, side + 1);
    }

    // AI battle: the player's best crowns on a chart's sections, none yet as 0.
    private string? sections(SongDescriptor song, SongChartDescriptor chart)
    {
        if (!Shell.Credit.AiBattle || Shell.AiBattle.Player(Shell.Credit.PlayerSide) is not { } player)
            return null;
        if (sectionCrowns(player.Baid, chart) is { Count: > 0 } best)
            return string.Join(",", best);
        var planned = song.Key.Source == SongSourceKind.Nijiiro && chart.Course is { } course
            ? _installation?.Catalog.Songs.FirstOrDefault(known => known.Id == song.Key.StableId)?.AiSections.ElementAtOrDefault((int)course) : null;
        return string.Join(",", new int[planned ?? 5]);
    }

    // The engine's labels of the folders it makes itself (or knows by genre); a themed folder keeps the game's own name.
    private static readonly Dictionary<string, string> s_folderLabels = new(StringComparer.Ordinal)
    {
        ["pops"] = "J-POP", ["anime"] = "アニメ", ["kids"] = "童謡", ["vocaloid"] = "ボーカロイド", ["game"] = "ゲームミュージック",
        ["namco"] = "ナムコオリジナル", ["variety"] = "バラエティ", ["classic"] = "クラシック",
        ["sort_select"] = SongSelectCatalogView.CourseStarLabel, ["favorite"] = SongSelectCatalogView.FavouritesLabel,
        ["recent"] = SongSelectCatalogView.HistoryLabel, ["howto"] = SongSelectCatalogView.TutorialLabel, ["dani"] = SongSelectCatalogView.DanLabel,
    };

    // The installation's folders in its order, the running event's first.
    private IReadOnlyList<SongSelectFolder> songFolders(NijiiroCatalogData catalog)
    {
        var running = runningEvent;
        var folders = running is null ? catalog.SongFolders() : catalog.SongFolders(running);
        var songs = catalog.Songs.DistinctBy(static song => song.UniqueId).ToDictionary(static song => song.UniqueId, static song => song.Id);
        return [.. folders.Select(folder =>
        {
            var live = running is not null && folder.Id == running.Folder;
            return new SongSelectFolder(s_folderLabels.GetValueOrDefault(folder.Id, folder.Id),
                live ? running!.Name : catalog.Wordlist.GetValueOrDefault("folder_" + folder.Id, folder.Id),
                live ? running!.Intro : catalog.Wordlist.GetValueOrDefault("folder_intro_" + folder.Id),
                [.. folder.Songs.Where(songs.ContainsKey).Select(id => new SongKey(SongSourceKind.Nijiiro, songs[id]))])
            {
                SubtitleFirst = folder.Swapped.Where(songs.ContainsKey).Select(id => new SongKey(SongSourceKind.Nijiiro, songs[id])).ToHashSet(),
            };
        })];
    }

    // The cover a screen of ours is entered under opens once it is up.
    private void openOwn(bool ready)
    {
        if (!Shell.Overlay.IsShown || Shell.Scenes.FadePending)
            _opening = false;
        if (!_opening || Shell.Overlay.Player is not { } cover || Shell.Tick - _enteredAt < 2 || !ready)
            return;
        if (!_revealing)
        {
            Shell.Overlay.Reveal();
            _revealing = true;
        }
        else if (!cover.IsPlaying)
        {
            Shell.Overlay.Clear();
            _opening = false;
        }
    }

    // What the results and the song's own parts need of a pick.
    private void prepareResults(PlayRequest request)
    {
        _lastSong = request.Song.StableId;
        _lastTitle = request.Song.Source != SongSourceKind.Nijiiro && Shell.FindSong(request.Song) is { } song
            ? Shell.TitleOf(song.Descriptor.Title) : null;
        _randomUsed |= Shell.Hosts.SongSelect?.Session.Report("randomUsed") is true;
        for (var lane = 0; lane < request.Players.Length; lane++)
        {
            var side = (int)request.Players[lane].Player;
            // Score saving runs before Results. Keep each lane's previous score for its own chart.
            _previousBest[lane] = Shell.Arcade.ArcadeScore ? 0 : Shell.Best(side, request.Players[lane].Chart.ToString())?.Score ?? 0;
            TaikoGuest.LastCourse[side] = Math.Min((int)request.Players[lane].Course, (int)TaikoCourse.Oni);
        }
        if (Shell.Skin.Gameplay is NijiiroGameplaySkin skin)
            (skin.PreviousBests, skin.CreditSongs) = (_previousBest, Shell.Arcade.Home ? 0 : Stages);
        _lastStage = !Shell.Arcade.Home && Stage >= Stages;
        NijiiroScreens.Instance.Song = request.Song.Source == SongSourceKind.Nijiiro ? request.Song.StableId : null;
    }
}
