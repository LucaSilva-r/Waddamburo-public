using System.Runtime.InteropServices;
using SkiaSharp;
using Waddamburo.App.Presentation;
using Waddamburo.Formats.Nut;
using Waddamburo.Game.Flow;
using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scores;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Skins.Nijiiro;
using Waddamburo.Skins.Nijiiro.Lua;

namespace Waddamburo.App.Frontends;

// The online lobby and TaikOnline's screen on Nijiiro: the shared flows with its Don-chan, name plates and music.
internal sealed partial class NijiiroSceneFlow
{
    // Don-chan as the screens of ours want him: facing in from his own side, moving (a Lua scene may have left him otherwise).
    private static void faceIn(GameShell shell, bool twoSides)
    {
        for (var side = 0; side < 2; side++)
        {
            shell.DonRenderer?.SetPaused(side, false);
            shell.DonRenderer?.SetReversed(side, twoSides && side == 1);
        }
    }

    // A role's name plate: a profile's, or none.
    private static bool setPlate(GameShell shell, string role, int side, ScoreProfile? profile)
    {
        if (shell.Active.Movie(role) is not { } plate)
            return false;
        plate.Hidden = profile is null;
        if (profile is not null)
            NijiiroGameplaySkin.SetNamePlate(plate, side, profile.DisplayName, TaikoGuest.Title(profile), profile.TitlePlate);
        return true;
    }

    /// <summary>
    /// Online play on the entry's screen: its boards show the lobby's choices and rooms (entry/main.as reads the lobby's
    /// names), the lobby movie the rest over them. The entry goes on as it (GameShell's StartOnline) and back.
    /// </summary>
    internal sealed class OnlineLobbyFlow(GameShell shell, NijiiroSceneFlow screens) : OnlineFlow(shell)
    {
        protected override bool OwnMascots => false; // the entry's, as tellEntry dresses them

        protected override bool ShowsProblems => true;

        public override void Enter(SceneId scene)
        {
            screens.enterOnline();
            base.Enter(scene);
        }

        public override void Advance(LumenInputSnapshot input)
        {
            Shell.OwnDrumSounds = Shell.Hosts.Entry?.Movie; // both movies play their own
            base.Advance(input);
            screens._installation?.Audio.Pump();
        }

        public override void Tick(FlowInput input)
        {
            base.Tick(input);
            screens.tellOnline();
        }

        public override void Exit(SceneId scene)
        {
            foreach (var layer in Shell.Active.Player.Layers)
                layer.Player.Publish("lobby.page", LumenHostValue.Undefined);
            Shell.OwnDrumSounds = null;
            screens._partner = null;
            if (!Shell.Scenes.Continuing)
                screens._installation?.Audio.StopAll();
            base.Exit(scene);
        }

        public override void HoldRim(int direction) => screens.HoldRim(direction);

        protected override WdRequests Requests() => screens.stageRequests(base.Requests())
            .Handle("drum.sounds", static _ => null);

        protected override void Publish(LumenPlayer movie)
        {
            base.Publish(movie);
            var side = Shell.Players.JoinedSides.Count > 0 ? Shell.Players.JoinedSides.Min : 0;
            movie.Publish("entry.setup", LumenHostValue.FromBoolean(false));
            for (var drum = 0; drum < 2; drum++)
                movie.Publish("player.joined", LumenHostValue.FromBoolean(drum == side || screens._partner is not null), drum + 1);
        }
    }

    // The other player of the room, on the drum this one leaves free.
    private ScoreProfile? _partner;

    // Its movies are up already when the entry goes on as it; else it starts as the entry does.
    private void enterOnline()
    {
        if (Shell.Scenes.Continuing)
            return;
        _installation ??= open();
        _entryMovie = null;
        _cardOn = -1;
        Array.Clear(_costumes);
        NijiiroLuaScreen.Don?.Reset();
    }

    private void tellOnline()
    {
        _partner = Shell.Lobby.PartnerConnected ? Shell.Lobby.Current?.Partner : null;
        tellEntry();
    }

    /// <summary>TaikOnline's screen: the costumes from Nijiiro's models, their pictures drawn from them (it has none).</summary>
    internal sealed class TaikOnlineFlow(GameShell shell, NijiiroSceneFlow screens) : DonRoomFlow(shell)
    {
        // Renderer.HasCostume's types, by CostumeEditor.Parts' order; a make has none there, 6 is its picture's.
        private static readonly int[] s_types = [3, 5, 4, 6, 7];
        private const string Portrait = "don-portrait:";
        private readonly Dictionary<int, RenderTextureId?> _puchi = [];

        public override void Enter(SceneId scene)
        {
            base.Enter(scene);
            faceIn(Shell, twoSides: false);
        }

        public override void Advance(LumenInputSnapshot input)
        {
            base.Advance(input);
            screens._installation?.Audio.Pump();
            hideAllButSmoke();
        }

        public override void Exit(SceneId scene)
        {
            base.Exit(scene);
            Shell.DonRenderer?.SetCameraLayout(DonCameraLayout.Frame);
        }

        protected override string[] motions(string? root) => motionFiles(root, "animation", ".nuanmb");

        protected override IReadOnlyDictionary<string, int[]> parts(string? root)
        {
            int[] ids(string folder) => root is not null && Path.Combine(root, "model", folder) is var path && Directory.Exists(path)
                ? [.. Directory.EnumerateFileSystemEntries(path, $"{folder}_???000*").Select(Path.GetFileNameWithoutExtension)
                    .Select(name => int.TryParse(name.AsSpan(folder.Length + 1, 3), out var id) ? id : -1).Where(static id => id >= 0).Distinct().Order()] : [];
            return new Dictionary<string, int[]>
            {
                ["kigurumi"] = ids("cos"), ["head"] = ids("head"), ["body"] = ids("body"), ["make"] = ids("paint"), ["puchi"] = ids("acce"),
            };
        }

        protected override LumenNativeSurfaceKey? partPicture(int part, int id) =>
            new($"{Portrait}{(id == 0 ? 5 : s_types[part])}:{id}");

        public override RenderTextureId? Resolve(LumenNativeSurfaceKey key)
        {
            if (!key.Value.StartsWith(Portrait, StringComparison.Ordinal))
                return base.Resolve(key);
            if (key.Value[Portrait.Length..].Split(':') is not [var kind, var number] || Shell.DonRenderer is not { } renderer)
                return null;
            var (type, id) = (int.Parse(kind, System.Globalization.CultureInfo.InvariantCulture), int.Parse(number, System.Globalization.CultureInfo.InvariantCulture));
            return type != 7 || id == 0 ? renderer.Portrait(type, id) : _puchi.TryGetValue(id, out var known) ? known : _puchi[id] = puchi(renderer.AssetRoot, id);
        }

        // A puchi chara's first sprite, as Green's cards show theirs.
        private RenderTextureId? puchi(string root, int id)
        {
            var path = Path.Combine(root, "model", "acce", $"acce_{id:000}000.nutexb");
            if (!File.Exists(path) || NutexbFile.Parse(File.ReadAllBytes(path)).Layers is not [var layer, ..])
                return null;
            var rgba = layer.Format switch
            {
                NutexbFile.FormatRgba8 => layer.Data.Span[..(layer.Width * layer.Height * 4)].ToArray(),
                NutexbFile.FormatBc3 => BlockCompressionDecoder.DecodeBc3(layer.Data.Span, layer.Width, layer.Height),
                _ => null,
            };
            if (rgba is null)
                return null;
            var sprite = new SKBitmap(new SKImageInfo(layer.Width, layer.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul));
            Marshal.Copy(rgba, 0, sprite.GetPixels(), rgba.Length);
            using var icon = Sync.AssetBridge.Puchi(sprite, 256); // (disposes the sprite)
            return DonPartIcons.Upload(Shell.Application, icon);
        }

        protected override bool showBoard(LumenPlayer[] movies, ScoreProfile profile) =>
            setPlate(Shell, "don-room-board", Shell.Credit.PlayerSide, profile);

        protected override void music(bool on)
        {
            if (screens._installation?.Audio is not { } audio)
                return;
            if (on)
                audio.PlayBgm("bgm_entry_v12a", "nameentry_loop");
            else
                audio.StopAll();
        }

        // The smoke of the entry's outfit window, alone.
        private const string Board = "costume_1p_instance/board_instance";

        private LumenPlayer? smoke => Shell.Active.Movie("don-room-effect");

        private void hideAllButSmoke()
        {
            if (smoke is not { } movie)
                return;
            movie.Hidden = _smokeTicks <= 0;
            if (_smokeTicks > 0 && --_smokeTicks == SmokeOut)
                movie.TryGotoLabel(Board + "/smoke_instance", "smoke_out");
        }

        // The room swaps the costume 12 ticks after the smoke starts.
        private const int SmokeTime = 34, SmokeOut = 17;
        private int _smokeTicks;

        protected override void puff(LumenPlayer[] movies)
        {
            screens._installation?.Audio.PlaySound("se_common_v12a", "costume_change_c", 0);
            if (smoke is not { } movie)
                return;
            movie.TryGotoLabel("costume_1p_instance", "fade_in_end", play: false);
            var names = new List<string>();
            foreach (var clip in movie.InspectDisplayList().ToArray())
            {
                if (clip.Level == 0) continue;
                names.RemoveRange(clip.Level - 1, names.Count - (clip.Level - 1));
                names.Add(clip.Name.Length > 0 ? clip.Name : $"#{clip.CharacterId}");
                var path = string.Join('/', names);
                if (!$"{Board}/smoke_instance/".StartsWith(path + "/", StringComparison.Ordinal) && !path.StartsWith(Board + "/smoke_instance/", StringComparison.Ordinal))
                    movie.SetInstanceHidden(path, true);
            }
            movie.TryGotoLabel(Board + "/smoke_instance", "smoke_in");
            _smokeTicks = SmokeTime;
        }
    }
}
