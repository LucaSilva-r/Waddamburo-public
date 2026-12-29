using Waddamburo.App.Tools;
using Waddamburo.Game;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Providers.Stock;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

/// <summary>The player's own Nijiiro files, opened: movies, sounds, the word list and the songs.</summary>
internal sealed class NijiiroInstallation
{
    private readonly GameShell _shell;
    private readonly (double Scale, bool Background) _upscale; // as the movies were read
    private NijiiroTexturePool? _retired;

    private NijiiroInstallation(GameShell shell, NijiiroMovieSource source, NijiiroTexturePool textures, NijiiroAudioPlayer audio, NijiiroCatalogData catalog)
    {
        (_shell, Source, Textures, Audio, Catalog) = (shell, source, textures, audio, catalog);
        Builder = new(source, textures);
        _upscale = upscale(shell);
    }

    public NijiiroMovieSource Source { get; }

    public NijiiroTexturePool Textures { get; }

    public NijiiroMovieBuilder Builder { get; }

    public NijiiroAudioPlayer Audio { get; }

    public NijiiroCatalogData Catalog { get; }

    private readonly System.Collections.Concurrent.ConcurrentQueue<LumenMovieContent> _decoded = new();

    // The screens of a credit in the order they come: the attract runs meanwhile, so none loads when it opens.
    // ponytail: every movie stays up for good, as those already shown did (~230 MiB of textures); evict by screen if a
    // small GPU runs out.
    public void LoadAhead() => _ = Task.Run(() =>
    {
        foreach (var movie in Source.MoviesOf("common", "result", "ai_result").Prepend("000_default/attract/title").Where(Source.Exists))
            try
            {
                _decoded.Enqueue(Source.Load(movie));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException)
            {
                // Its own screen reports it.
            }
    });

    /// <summary>One texture a tick.</summary>
    public void UploadAhead()
    {
        if (_decoded.TryPeek(out var movie) && Textures.UploadAhead(movie))
            _decoded.TryDequeue(out _);
    }

    /// <summary>
    /// This one, or read again when upscaling (or its background threads, which take textures as they go up) was turned on or
    /// off since. The old textures go a screen later, as a held frame may still show them.
    /// </summary>
    public NijiiroInstallation Refreshed()
    {
        _retired?.Release();
        _retired = null;
        if (_upscale == upscale(_shell))
            return this;
        var (source, textures) = movies(_shell, Source.DataRoot);
        var again = new NijiiroInstallation(_shell, source, textures, Audio, Catalog) { _retired = Textures };
        again.LoadAhead();
        return again;
    }

    private static (double Scale, bool Background) upscale(GameShell shell) =>
        shell.Arcade.UpscaleTextures && shell.Upscale is { } tool ? (tool.Scale, shell.Arcade.UpscaleThreads > 0) : default;

    // The screens' movies, their textures upscaled as the settings say (gameplay's go through the shell's movie source).
    private static (NijiiroMovieSource, NijiiroTexturePool) movies(GameShell shell, string data)
    {
        return (new NijiiroMovieSource(data)
        {
            Decoded = (archive, content) =>
            {
                shell.MovieContent.Decoded?.Invoke(archive, content);
                shell.MovieContent.Loaded?.Invoke(archive, content.Name);
            },
        }, new NijiiroTexturePool(shell.Application) { Uploaded = Presentation.SceneTextures.QueueBc7 });
    }

    /// <summary><see cref="DataFolder"/>'s movies, scripts, sounds and (with the keys) its word list and songs.</summary>
    public static NijiiroInstallation? Open(GameShell shell)
    {
        var data = DataFolder(shell.Arcade);
        if (data is null)
        {
            Console.Error.WriteLine("Nijiiro's frontend needs nijiiro_folder (a Nijiiro installation's Data/x64) in config.cfg.");
            return null;
        }
        var catalog = NijiiroCatalogData.Empty;
        var provider = new NijiiroCatalogProvider(data, keys: NijiiroKeys.Parse(shell.Arcade.NijiiroDatatableKey, shell.Arcade.NijiiroFumenKey));
        try
        {
            catalog = new NijiiroCatalogData(wordlist(provider, shell.Arcade),
                songEntries(provider))
            {
                AiRewards = [.. provider.ReadAiRewards().Select(static r => new NijiiroReward(r.Wins, r.Type, r.UniqueId, r.NameKey, r.Plate))],
                TitlePlates = provider.ReadTitlePlates(),
                Folders = [.. provider.ReadFolders().Select(static f => new NijiiroFolder(f.Id, f.UniqueId, f.Songs) { Swapped = f.Swapped })],
                GuestCostumes = provider.ReadGuestCostumes(),
            };
            NijiiroLuaScreen.DonMotions = provider.ReadDonMotions();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            Console.Error.WriteLine($"Nijiiro: no word list or songs ({exception.Message}); check nijiiro_datatable_key.");
        }
        // The songs the other installations have and this one doesn't (each release drops some).
        var others = ArcadeSettings.Folders(shell.Arcade.NijiiroFolder)
            .Select(folder => new NijiiroCatalogProvider(folder, keys: provider.Keys))
            .Where(other => other.Exists && other.Root != data).ToArray();
        foreach (var other in others)
        {
            try
            {
                catalog = catalog.WithMissingSongsOf(new(wordlist(other, shell.Arcade), songEntries(other)));
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
            {
                Console.Error.WriteLine($"Nijiiro: the songs of {other.Root} are left out ({exception.Message}).");
            }
        }
        LumenPlayer.GameWord = catalog.Wordlist.GetValueOrDefault;
        if (shell.Skin.Gameplay is NijiiroGameplaySkin skin)
            (skin.Wordlist, skin.English) = (catalog.Wordlist, shell.Arcade.Language != "ja");
        Console.WriteLine($"Nijiiro: {catalog.Songs.Count} songs by genre: " + string.Join(", ",
            catalog.Songs.GroupBy(static song => song.GenreNo).OrderBy(static g => g.Key).Select(static g => $"{g.Key}={g.Count()}")));
        var (source, textures) = movies(shell, data);
        var installation = new NijiiroInstallation(shell, source, textures, new NijiiroAudioPlayer(data, shell.Audio)
        {
            OtherSoundRoots = [.. others.Select(static other => Path.Combine(other.Root, "sound"))],
        }, catalog);
        installation.LoadAhead();
        installation.Audio.Warm("se_common_v12a", "voice_common_v12a", "voice_entry_v12a", "voice_senkuoku_v12a", "se_daniodai_v12e", "se_result_v12a");
        return installation;
    }

    // The menus' words in the player's language, song names as the title setting says (English: the game's own
    // englishUsText; Japanese where it has none).
    private static Dictionary<string, string> wordlist(NijiiroCatalogProvider provider, ArcadeSettings arcade)
    {
        var words = provider.ReadWordlist(preferEnglish: arcade.Language != "ja");
        // The mode board the game has not got.
        words["mode_select_online"] = Strings.T("nijiiro.online");
        words["mode_select_comment_online"] = Strings.T("nijiiro.online_comment");
        foreach (var (board, title, comment) in new[]
        {
            ("quick", "nijiiro.board_quick", "nijiiro.board_quick_comment"),
            ("host", "nijiiro.board_host", "nijiiro.board_host_comment"),
            ("find", "nijiiro.board_find", "nijiiro.board_find_comment"),
            ("code", "nijiiro.board_code", "nijiiro.board_code_comment"),
            ("taikonline", "nijiiro.board_taikonline", "nijiiro.board_taikonline_comment"),
            ("refresh", "nijiiro.board_refresh", "nijiiro.board_refresh_comment"),
            ("back", "nijiiro.board_back", "nijiiro.board_back_comment"),
        })
        {
            words["mode_select_" + board] = Strings.T(title);
            words["mode_select_comment_" + board] = Strings.T(comment);
        }
        words["room_host"] = Strings.T("nijiiro.room_host");
        words["room_locked"] = Strings.T("nijiiro.room_locked");
        if (arcade.EnglishTitles != arcade.Language is not "ja")
            foreach (var (key, text) in provider.ReadWordlist(preferEnglish: arcade.EnglishTitles))
                if (key.StartsWith("song_", StringComparison.Ordinal))
                    words[key] = text;
        return words;
    }

    /// <summary>
    /// The Data/x64 (the folder holding lumen/) the screens come from; null: none. The first nijiiro_folder with their
    /// scripts: an older release, there for its songs, has none.
    /// </summary>
    internal static string? DataFolder(ArcadeSettings arcade)
    {
        var roots = ArcadeSettings.Folders(arcade.NijiiroFolder).Select(static folder => new NijiiroCatalogProvider(folder).Root)
            .Where(static root => Directory.Exists(Path.Combine(root, "lumen"))).ToArray();
        return roots.FirstOrDefault(static root => File.Exists(Path.Combine(root, "script", "attract", "title.tlb"))) ?? roots.FirstOrDefault();
    }

    /// <summary>Gameplay plays Nijiiro's enso movies: its loose movies load, its layout table places them.</summary>
    public static void UseEnsoMovies(DirectoryLumenMovieContentSource movies, ArcadeSettings arcade)
    {
        if (DataFolder(arcade) is not { } data)
            return;
        movies.NulmRoot = Path.Combine(data, "lumen");
        Presentation.GameGlyphs.Use(Path.Combine(data, "font"), english: arcade.Language != "ja");
        NijiiroScreens.Instance.MovieFolder = Path.Combine(data, "movie");
        try
        {
            var provider = new NijiiroCatalogProvider(data, keys: NijiiroKeys.Parse(arcade.NijiiroDatatableKey, arcade.NijiiroFumenKey));
            NijiiroScreens.Instance.Parts = provider.ReadEnsoPositions(target: 0)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.DuetParts = provider.ReadEnsoPositions(target: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.SecondParts = provider.ReadEnsoPositions(target: 1, playerNo: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.DojoParts = provider.ReadEnsoPositions(target: 2)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.AiParts = provider.ReadEnsoPositions(target: 3)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.AiSecondParts = provider.ReadEnsoPositions(target: 3, playerNo: 1)
                .ToDictionary(static pair => pair.Key, static pair => (pair.Value.LumenPath, pair.Value.X, pair.Value.Y));
            NijiiroScreens.Instance.RandomParts = provider.ReadRandomEnsoParts();
            NijiiroScreens.Instance.SongParts = provider.ReadSongEnsoParts(NijiiroGameplayScene.SongParts.Values.Select(static part => part.Field).Append("donBg2p"));
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or System.Security.Cryptography.CryptographicException)
        {
            Console.Error.WriteLine($"Nijiiro: no enso layout ({exception.Message}); gameplay is Waddamburo's.");
        }
    }

    private static NijiiroSongEntry[] songEntries(NijiiroCatalogProvider provider) =>
        [.. provider.ReadMusicEntries().Select(static e => new NijiiroSongEntry(e.UniqueId, e.Id, e.GenreNo, e.Stars) { AiSections = e.AiSections })];
}
