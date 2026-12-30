using System.Collections.Immutable;
using Waddamburo.App.Cli;
using Waddamburo.Formats;
using Waddamburo.Formats.Ddp;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Game;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Tools;

internal static class MovieViewer
{
    /// <summary>The viewer on a movie package folder (movie.json + textures) instead of an archive movie.</summary>
    public static int RunPackage(string directory, int windowWidth, int windowHeight, int? seekFrame, int? frameLimit,
        int? tickLimit, string? screenshotPath, ImmutableArray<CallbackInvocation> callbackInvocations, SdlKeyboardTimeline inputTimeline) =>
        // Script errors are tolerated here (the movie plays without those scripts): the load below reports them.
        run(LumenMovieContent.LoadPackage(directory, Presentation.GameMovieContent.DecodeImage, scriptErrors: []), windowWidth, windowHeight, seekFrame,
            frameLimit, tickLimit, screenshotPath, callbackInvocations, inputTimeline, directory);

    private static LumenMovieContent loadNulm(string path)
    {
        var content = LumenMovieContent.LoadNulm(path);
        Frontends.FrontendModules.MovieRead(path, content); // as the game does
        return content;
    }

    /// <summary>The viewer on a loose x64 Lumen movie (*.nulm + companion *.nutexb).</summary>
    public static int RunNulm(string nulmPath, int windowWidth, int windowHeight, int? seekFrame, int? frameLimit,
        int? tickLimit, string? screenshotPath, ImmutableArray<CallbackInvocation> callbackInvocations, SdlKeyboardTimeline inputTimeline) =>
        run(loadNulm(nulmPath), windowWidth, windowHeight, seekFrame,
            frameLimit, tickLimit, screenshotPath, callbackInvocations, inputTimeline);

    /// <summary>
    /// The movie editor on a whole skin: its home page (screens, components), the scene view, and any package opened
    /// from them. <paramref name="root"/> empty: the nearest movies/ folder with a skin.json, up from here (a checkout's
    /// submodule), else the one beside the executable.
    /// </summary>
    public static int RunSkin(string root, int windowWidth, int windowHeight, int? frameLimit, int? tickLimit, string? screenshotPath,
        SdlKeyboardTimeline inputTimeline)
    {
        if (root.Length == 0)
            root = Waddamburo.Editor.SkinStage.FindRoot();
        root = Path.GetFullPath(root);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"No skin folder at {root}.");
        Console.WriteLine($"Skin: {root}");
        var data = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--data=", StringComparison.Ordinal))?[7..]
            ?? GameDataLayout.DefaultRoot();
        var library = new Waddamburo.Editor.SkinLibrary(GameDataLayout.OwnFolder(Path.GetFullPath(data), "waddamburo"),
            Waddamburo.Game.Scenes.InstalledSkins.Bundled, Waddamburo.Game.Scenes.InstalledSkins.Starter);
        while (true)
        {
            string? next = null;
            var result = run(LumenMovieContent.Placeholder("skin", ""), windowWidth, windowHeight, null, frameLimit, tickLimit, screenshotPath, [], inputTimeline,
                skin: root, library: library, switchSkin: path => next = path, data: Path.GetFullPath(data));
            if (next is null) return result;
            root = next;
        }
    }

    /// <summary>
    /// Standalone Green archive &amp; translation studio: starts directly on the Translation Project Overview
    /// without skin editing or a live game window.
    /// </summary>
    public static int RunTranslation(string projectFolder, int windowWidth, int windowHeight, int? frameLimit, int? tickLimit, string? screenshotPath,
        SdlKeyboardTimeline inputTimeline)
    {
        var data = Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--data=", StringComparison.Ordinal))?[7..]
            ?? GameDataLayout.DefaultRoot();
        string? initialProject = string.IsNullOrWhiteSpace(projectFolder) ? null : Path.GetFullPath(projectFolder);
        return run(LumenMovieContent.Placeholder("translation", ""), windowWidth, windowHeight, null, frameLimit, tickLimit, screenshotPath, [], inputTimeline,
            data: Path.GetFullPath(data), translationProject: initialProject, startTranslation: true);
    }

    public static int Run(
        string archivePath,
        string movieName,
        int windowWidth,
        int windowHeight,
        int? seekFrame,
        int? frameLimit,
        int? tickLimit,
        string? screenshotPath,
        ImmutableArray<CallbackInvocation> callbackInvocations,
        SdlKeyboardTimeline inputTimeline,
        string? rescriptPath = null)
    {
        var archiveLength = new FileInfo(archivePath).Length;
        if (archiveLength > ParserLimits.Default.MaxFileBytes)
        {
            throw new InvalidDataException(
                $"Archive size {archiveLength} exceeds the configured {ParserLimits.Default.MaxFileBytes}-byte limit.");
        }
        var archiveBytes = File.ReadAllBytes(archivePath);
        var archive = DdpArchive.Open(archiveBytes);
        var content = LumenMovieContent.Load(archive.OpenMovie(movieName));
        if (rescriptPath is not null)
            content = content.WithDefinition(Waddamburo.Formats.Package.MovieRescript.Apply(content.Definition,
                File.ReadAllText(rescriptPath), Path.GetFileName(rescriptPath)));
        return run(content, windowWidth, windowHeight, seekFrame, frameLimit, tickLimit,
            screenshotPath, callbackInvocations, inputTimeline);
    }

    private static int run(LumenMovieContent content, int windowWidth, int windowHeight, int? seekFrame, int? frameLimit,
        int? tickLimit, string? screenshotPath, ImmutableArray<CallbackInvocation> callbackInvocations, SdlKeyboardTimeline inputTimeline,
        string? package = null, string? skin = null, Waddamburo.Editor.SkinLibrary? library = null, Action<string>? switchSkin = null, string? data = null,
        string? translationProject = null, bool startTranslation = false)
    {
        var plain = Environment.GetCommandLineArgs().Contains("--plain", StringComparer.Ordinal);
        foreach (var diagnostic in content.Diagnostics)
        {
            var output = diagnostic.Severity is DiagnosticSeverity.Error ? Console.Error : Console.Out;
            output.WriteLine($"{diagnostic.Severity} {diagnostic.Code} at 0x{diagnostic.Offset:X}: {diagnostic.Message}");
        }
        if (content.Diagnostics.Any(diagnostic => diagnostic.Severity is DiagnosticSeverity.Error))
            throw new InvalidDataException("Movie has semantic errors and cannot be presented safely.");

        using var application = new SdlApplication(
            $"Waddamburo — {content.Name}",
            windowWidth,
            windowHeight,
            debugGpu: false,
            resizable: screenshotPath is null,
            highPixelDensity: screenshotPath is null);
        Console.WriteLine($"Renderer: {application.GpuDriver}");
        var shaderRoots = new List<string>();
        if (skin is not null) shaderRoots.Add(skin);
        if (package is not null)
        {
            for (var dir = Path.GetFullPath(package); dir is not null; dir = Path.GetDirectoryName(dir))
                if (File.Exists(Path.Combine(dir, "skin.json"))) { shaderRoots.Add(dir); break; }
        }
        shaderRoots.Add(Waddamburo.Game.Scenes.InstalledSkins.Bundled);
        application.SetSkinShaderRoots(shaderRoots);
        var interactive = frameLimit is null && tickLimit is null;
        var inspect = Environment.GetCommandLineArgs().FirstOrDefault(static each => each.StartsWith("--inspect", StringComparison.Ordinal));
        var inspecting = skin is not null || (!plain && (interactive || inspect is not null));
        // A package is edited; a game movie is described in the same shape, to look at only (never written).
        Waddamburo.Editor.MovieDocument? document = null;
        if (package is not null && !plain)
            document = new Waddamburo.Editor.MovieDocument(package);
        else if (inspecting)
        {
            var (description, names) = Waddamburo.Formats.Package.MovieReference.Describe(content.Definition,
                [.. content.Textures.Select(static texture => (texture.Width, texture.Height))]);
            document = new Waddamburo.Editor.MovieDocument(description, names);
        }
        var scriptErrors = new List<Waddamburo.Formats.Package.ActionScriptException>();
        // Reloads happen on every step of a drag in the editor: a texture file is decoded once, and uploaded once.
        var decoded = new Dictionary<string, (int Width, int Height, byte[] Rgba)?>(StringComparer.Ordinal);
        var uploaded = new Dictionary<byte[], RenderTextureId>(ReferenceEqualityComparer.Instance);
        (int Width, int Height, byte[] Rgba)? decodeOnce(byte[] file)
        {
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(file));
            return decoded.TryGetValue(key, out var image) ? image : decoded[key] = Presentation.GameMovieContent.DecodeImage(file);
        }
        RenderTextureId upload(LumenTextureContent texture)
        {
            if (!texture.Bc7.IsEmpty)
            {
                if (application.SupportsBc7 && texture.Width % 4 == 0 && texture.Height % 4 == 0)
                    return application.UploadBlocks(TextureBlockFormat.Bc7, checked((uint)texture.Width), checked((uint)texture.Height), texture.Bc7.Span);
                var decodedRgba = Bc7.Decode(texture.Bc7.Span, texture.Width, texture.Height);
                return application.UploadRgba8(checked((uint)texture.Width), checked((uint)texture.Height), decodedRgba);
            }
            var pixels = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(texture.Rgba8)!;
            return uploaded.TryGetValue(pixels, out var id) ? id
                : uploaded[pixels] = application.UploadRgba8(checked((uint)texture.Width), checked((uint)texture.Height), pixels);
        }
        if (package is not null)
            content = LumenMovieContent.LoadPackage(package, decodeOnce, scriptErrors: scriptErrors); // Through the cache, so a reload reuses everything.
        var textureIds = content.Textures.Select(upload).ToArray();
        foreach (var error in scriptErrors)
            Console.Error.WriteLine(error.Message);
        // Textures by their movie.json name (same order as the movie's), for the editor's thumbnails.
        var named = new Dictionary<string, (nint, int, int)>(StringComparer.Ordinal);
        void nameTextures(LumenMovieContent loadedContent, RenderTextureId[] ids)
        {
            named.Clear();
            if (document?.Root["textures"] is System.Text.Json.Nodes.JsonObject list && list.Count == ids.Length)
                foreach (var (entry, index) in list.Select(static (entry, index) => (entry, index)))
                    named[entry.Key] = ((nint)ids[index].Value, loadedContent.Textures[index].Width, loadedContent.Textures[index].Height);
        }
        // Dynamic text fields, in the bundled title font (the game uses the player's font);
        // before the player, so its first frame's scripts can measure text.
        var viewerFont = BundledFonts.Extract(Path.Combine(Path.GetDirectoryName(ReleaseConsole.CrashFolder)!, "fonts")).Title;
        using var textFields = new Presentation.TextFieldTextures(application, viewerFont);
        var player = content.CreatePlayer(
            stageWidth: content.Definition.Properties?.StageWidth ?? 1280,
            stageHeight: content.Definition.Properties?.StageHeight ?? 720,
            hostBinding: Frontends.FrontendModules.ViewerHost);
        // The provider's names hold their samples (a list: its sample in every place), so a skin's movie shows something.
        // ponytail: lists get 64 places, whatever their length name says.
        foreach (var name in Waddamburo.Lumen.Provider.WdNames.All.Where(static name => name.Sample.Length > 0 && name.Kind is Waddamburo.Lumen.Provider.WdKind.State or Waddamburo.Lumen.Provider.WdKind.List))
        {
            var value = name.Sample is "true" or "false" ? LumenHostValue.FromBoolean(name.Sample == "true")
                : double.TryParse(name.Sample, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var number)
                    ? LumenHostValue.FromNumber(number) : LumenHostValue.FromString(name.Sample);
            if (name.Kind == Waddamburo.Lumen.Provider.WdKind.State)
                player.Publish(name.Name, value);
            else
                for (var index = 0; index < 64; index++)
                    player.PublishItem(name.Name, index, value);
        }
        // Diagnostic: WADDAMBURO_FILL_PLACEHOLDERS=don1p,don2p draws those native fills as solid boxes (red, blue, green,
        // ...), 360 px square, so movies that hold host-drawn art (the Dons) show where it goes.
        var placeholders = new Dictionary<LumenNativeSurfaceKey, RenderTextureId>();
        uint[] colours = [0xFF3030FF, 0xFFFF6040, 0xFF40D040, 0xFF20D0F0];
        foreach (var (name, index) in (DiagnosticSwitches.FillPlaceholders ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries).Select((name, index) => (name, index)))
        {
            var rgba = new byte[8 * 8 * 4];
            for (var pixel = 0; pixel < 64; pixel++)
                BitConverter.TryWriteBytes(rgba.AsSpan(pixel * 4), colours[index % colours.Length]);
            var key = new LumenNativeSurfaceKey($"placeholder:{name}");
            placeholders[key] = application.UploadRgba8(8, 8, rgba);
            player.SetNativeFill(name, key, LumenNativeSurfacePlacement.Centered(360, 360));
        }
        if (seekFrame is int requestedFrame)
            player.Seek(requestedFrame);
        void invoke(CallbackInvocation invocation)
        {
            if (!player.TryInvokeCallback(invocation.Name, invocation.Arguments))
                throw new ArgumentException($"Lumen callback '{invocation.Name}' is not registered or could not complete.");
            Console.WriteLine($"Invoked Lumen callback: {invocation.Name}");
        }
        foreach (var invocation in callbackInvocations.Where(static invocation => invocation.Tick is null))
            invoke(invocation);
        var dataRoot = data ?? Environment.GetCommandLineArgs().FirstOrDefault(arg => arg.StartsWith("--data=", StringComparison.Ordinal))?[7..]
            ?? GameDataLayout.DefaultRoot();
        var appHome = Boot.AppHome ?? GameDataLayout.OwnFolder(dataRoot, BuildInfo.Nightly ? "waddamburo-nightly" : "waddamburo");
        var translationPrefPath = Path.Combine(appHome, "translation-project.txt");
        string? savedTranslationRoot = null;
        try
        {
            if (File.Exists(translationPrefPath))
            {
                var candidate = File.ReadAllText(translationPrefPath).Trim();
                if (!string.IsNullOrWhiteSpace(candidate) && Directory.Exists(candidate))
                    savedTranslationRoot = candidate;
            }
        }
        catch (IOException) { }
        var textRoot = skin ?? (package is null ? null : findSkinUp(package)) ?? Path.Combine(appHome, "movies");
        var translationRoot = translationProject ?? savedTranslationRoot ?? textRoot;
        if (translationProject is not null) Directory.CreateDirectory(translationRoot);
        var overrides = Presentation.TextureOverrideRenderer.Open(translationRoot, viewerFont);
        // The Studio's language (kept between runs); a project from before languages gets its text moved to strings/.
        var languagePrefPath = Path.Combine(appHome, "translation-language.txt");
        void openStrings()
        {
            try
            {
                if (File.Exists(languagePrefPath) && File.ReadAllText(languagePrefPath).Trim() is { Length: > 0 } saved)
                    overrides.Strings.Language = saved;
            }
            catch (IOException) { }
            if (startTranslation && overrides.Strings.Migrate() is > 0 and var moved)
                Console.WriteLine($"Translation: moved the text of {moved} replacement(s) to {Waddamburo.Game.Scenes.TranslationStrings.Folder}/{overrides.Strings.Fallback}.json");
        }
        openStrings();
        var overrideUploads = new List<RenderTextureId>();
        bool refreshOverrides = false;
        void previewOverrides()
        {
            foreach (var previous in overrideUploads) application.ReleaseTexture(previous);
            overrideUploads.Clear();
            if (package is not null || !Directory.Exists(overrides.DirectoryPath)) return;
            textureIds = [.. content.Textures.Select(texture =>
            {
                var replacement = overrides.Resolve(texture);
                if (ReferenceEquals(texture, replacement)) return upload(texture);
                var id = application.UploadRgba8((uint)replacement.Width, (uint)replacement.Height, replacement.Pixels());
                overrideUploads.Add(id);
                return id;
            })];
            nameTextures(content, textureIds);
        }
        var readPath = DiagnosticSwitches.Read;
        object? lastRead = null;
        var debugger = interactive ? new InteractiveMovieDebugger(player) : null;
        // The movie inspector (tree, clip state, callbacks) over an interactive window; --plain leaves the bare movie.
        // --inspect[=clip] shows it in a --ticks / --screenshot run too, with that clip selected.
        if (inspecting)
            // The service menu's plain Japanese font, bundled with the app: names in the game's movies are often Japanese.
            Platform.Sdl.ImGuiLayer.JapaneseFontPath = Cli.BundledFonts.Extract(Path.Combine(Path.GetTempPath(), "Waddamburo", "fonts")).Service;
        using var inspector = !inspecting ? null
            : new Waddamburo.Editor.MovieInspectorSession(application, () => player, content.Name, gameData: package is null,
                select: inspect?.Split('=', 2) is [_, var clip] && !clip.StartsWith("sprite:", StringComparison.Ordinal) ? clip : null, document: document);
        // A package open in a window is reloaded when one of its files is saved (scripts, movie.json, textures): the
        // movie starts again from its first frame. A mistake is printed and the last good version keeps playing.
        DateTime stamp() => Directory.EnumerateFiles(package!, "*", SearchOption.AllDirectories).Max(File.GetLastWriteTimeUtc);
        var loaded = package is null || (debugger is null && inspector is null) ? default : stamp();
        var scriptsEnabled = true;
        Waddamburo.Editor.SkinStage? skinStage = null;
        Waddamburo.Editor.SceneDocument? skinScenes = null;
        Action? exampleTick = null;
        using var server = skin is not null && interactive ? new Waddamburo.Editor.SkinLinkServer() : null;
        using var child = server is null ? null : new Waddamburo.Editor.GameChild(data!, skin!, server.Port);
        var skinLive = server is null ? null : new Waddamburo.Editor.SkinLive(server);
        string? shownSprite = null;
        string? shownSpriteId = null;
        LumenPlayer previewPlayer(LumenMovieContent movie)
        {
            var spriteName = shownSpriteId is null ? shownSprite : document?.Assets().FirstOrDefault(asset => asset.Id == shownSpriteId)?.Name;
            var id = spriteName is null ? null : document?.CharacterId(spriteName);
            var stageW = movie.Definition.Properties?.StageWidth ?? 1280;
            var stageH = movie.Definition.Properties?.StageHeight ?? 720;
            var preview = new LumenPlayer(movie.Definition, stageW, stageH, rootCharacterId: id,
                hostBinding: Frontends.FrontendModules.ViewerHost, scriptsEnabled: scriptsEnabled) { Name = movie.Name };
            if (id is not null)
                preview.SetInstanceOffset("", stageW / 2, stageH / 2);
            // In a skin: the data the package's part gets in the game's screens (Song Select's list...), as the previews do.
            exampleTick = null;
            if (skinStage is not null && package is not null && skinScenes is not null)
            {
                var folder = Path.GetRelativePath(skinStage.Root, package).Replace('\\', '/');
                var uses = Waddamburo.Game.Scenes.SkinScenes.Screens.Keys.SelectMany(key => skinScenes.Layers(key).Concat(skinStage.Fixed?.Invoke(key) ?? []));
                exampleTick = skinStage.GiveExampleData(preview, folder, uses);
            }
            return preview;
        }
        void reload(bool force = false)
        {
            var now = stamp();
            if (now == loaded && !force)
                return;
            loaded = now;
            try
            {
                var errors = new List<Waddamburo.Formats.Package.ActionScriptException>();
                var fresh = LumenMovieContent.LoadPackage(package!, decodeOnce, scriptErrors: errors, movieJson: document?.Text, readFile: document is null ? null : document.ReadFile);
                if (fresh.Diagnostics.FirstOrDefault(static each => each.Severity is DiagnosticSeverity.Error) is { } problem)
                    throw new InvalidDataException($"{problem.Code}: {problem.Message}");
                var freshPlayer = previewPlayer(fresh);
                // ponytail: textures no longer used stay on the GPU until the viewer closes.
                textureIds = [.. fresh.Textures.Select(upload)];
                nameTextures(fresh, textureIds);
                foreach (var error in errors)
                    Console.Error.WriteLine(error.Message);
                if (inspector is not null)
                    inspector.ScriptErrors = errors;
                player = freshPlayer;
                content = fresh;
                if (debugger is not null)
                    debugger.Player = player;
            }
            catch (Exception exception) when (exception is FormatException or IOException or InvalidDataException)
            {
                Console.Error.WriteLine($"Not reloaded: {exception.Message}");
            }
        }
        nameTextures(content, textureIds);
        if (inspector is not null)
        {
            var icons = new Dictionary<string, nint>(StringComparer.Ordinal);
            foreach (var icon in Waddamburo.Editor.EditorIcons.Names)
                if (Presentation.GameMovieContent.DecodeImage(Waddamburo.Editor.EditorIcons.Svg(icon)) is { } image)
                    icons[icon] = (nint)application.UploadRgba8((uint)image.Width, (uint)image.Height, image.Rgba).Value;
            inspector.IconOf = name => icons.TryGetValue(name, out var texture) ? texture : null;
            // One sprite alone on stage, its origin in the middle (null: the whole movie again).
            inspector.ShowSprite = name =>
            {
                shownSprite = name;
                shownSpriteId = name is null ? null : document?.AssetId("sprites", name);
                player = previewPlayer(content);
                if (debugger is not null)
                    debugger.Player = player;
            };
            inspector.SetScriptsEnabled = enabled =>
            {
                scriptsEnabled = enabled;

            };
            inspector.ScriptErrors = scriptErrors;
            inspector.TextureOf = name => named.TryGetValue(name, out var texture) ? texture : null;
        }
        // A whole skin: the home page first; the package being edited plays live in every preview of the skin.
        void liveSkinPackage()
        {
            if (skinStage is null)
                return;
            var relative = package is null ? null : Path.GetRelativePath(skinStage.Root, package).Replace('\\', '/');
            if (relative is null || relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) || document is not { ReadOnly: false } open)
                skinStage.SetLive(null);
            else
                skinStage.SetLive(relative, () => open.Text, open.ReadFile);
        }
        if (skin is not null && inspector is not null)
        {
            skinStage = new Waddamburo.Editor.SkinStage(application, skin, Presentation.GameMovieContent.DecodeImage, Frontends.FrontendModules.ViewerHost, textFields.Resolve);
            // Gameplay: the layout's layers (lane, gauge, notes...) under the skin's, as the game composes them, where the
            // skin's places put them (made again when they change).
            var scenes = skinScenes = new Waddamburo.Editor.SceneDocument(skin);
            (string Text, Waddamburo.Editor.SkinStage.ScreenVariant Variant, Waddamburo.Game.Scenes.SkinScenes.Layer[] Layers)? gameplay = null;
            Waddamburo.Game.Scenes.SkinScenes.Layer[] gameplayLayers()
            {
                var variant = skinStage!.Variant;
                if (gameplay is { } made && made.Text == scenes.Text && made.Variant == variant)
                    return made.Layers;
                var screens = new Frontends.WaddamburoScreens { Skin = scenes.Parsed };
                // The engine's note templates (notes, bar lines) are left out: they only show where it puts each note.
                // The variant: whose lane (the right drum's alone: its katsu movies), two lanes, a dan course's.
                var layers = screens.Placed(Waddamburo.Game.Scenes.FlowScenes.Gameplay, new Random(1),
                        side: variant.Players == Waddamburo.Editor.SkinStage.Players.Right ? 1 : 0,
                        twoPlayers: variant.Players == Waddamburo.Editor.SkinStage.Players.Both, dojo: variant.Dojo)
                    .Where(static layer => Waddamburo.Game.Scenes.GameplaySceneComposition.PlaceName(Path.GetFileNameWithoutExtension(layer.MovieId)) is not null)
                    .Select(layer =>
                    {
                        var folder = Waddamburo.Game.Scenes.DirectoryLumenMovieContentSource.PackageFolder(skin, layer.ArchiveId, layer.MovieId) is { } found
                            ? Path.GetRelativePath(skin, found).Replace('\\', '/')
                            : $"{Path.GetDirectoryName(layer.ArchiveId)?.Replace('\\', '/')}/{Path.GetFileNameWithoutExtension(layer.MovieId)}";
                        return Waddamburo.Game.Scenes.SkinScenes.Layer.FromMatrix(folder, layer.HostId, layer.Transform) with { Anchor = layer.Anchor };
                    }).ToArray();
                gameplay = (scenes.Text, variant, layers);
                return layers;
            }
            skinStage.Fixed = key => key == "gameplay" ? gameplayLayers() : [];
            inspector.Skin = skinStage;
            inspector.Scenes = scenes;
            inspector.Library = library;
            inspector.Template = library?.Template(skin) == true;
            inspector.SwitchSkin = path => { switchSkin?.Invoke(path); application.RequestQuit(); };
            if (skinLive is not null && child is not null)
            {
                skinStage.Live = skinLive;
                skinLive.ScreenChanged += inspector.FollowGame;
                skinLive.Notice += inspector.GameNotice;
                inspector.Child = child;
                child.Start();
            }
            inspector.ShowHome();
            // --inspect=scene:<screen> starts on that screen's scene view.
            // --inspect=scene:<screen>[:left|right|both][:dojo] starts on that screen's scene view, in that variant.
            if (inspect?.Split('=', 2) is [_, var start] && start.StartsWith("scene:", StringComparison.Ordinal))
            {
                var parts = start[6..].Split(':');
                var players = parts.Contains("both") ? Waddamburo.Editor.SkinStage.Players.Both
                    : parts.Contains("right") ? Waddamburo.Editor.SkinStage.Players.Right : Waddamburo.Editor.SkinStage.Players.Left;
                skinStage.Variant = new(players, parts.Contains("dojo"));
                // :w<width> shows the screen at that stage width (960 4:3 ... 1680 21:9).
                if (parts.FirstOrDefault(static part => part.StartsWith('w')) is { } wide && float.TryParse(wide[1..], System.Globalization.CultureInfo.InvariantCulture, out var width))
                    inspector.SceneStageWidth = width;
                if (!inspector.Template) inspector.ShowScene(parts[0]);
            }
            else if (inspect?.Split('=', 2) is [_, "text"])
                inspector.ShowText();
        }
        // --inspect=sprite:<part of its name> starts on that sprite alone.
        if (inspect?.Split('=', 2) is [_, var wanted] && wanted.StartsWith("sprite:", StringComparison.Ordinal))
            inspector?.ShowSpriteNamed(wanted[7..]);
        if (inspect?.Split('=', 2) is [_, var asset] && asset.Split(':', 3) is ["asset", var group, var assetName])
            inspector?.SelectAsset(group, assetName);
        Action reloadDocument = () =>
        {
            reload(force: true);
            skinStage?.LiveChanged();
            // Linked to a game: the edit reaches it too, unsaved (it swaps the movie in place).
            if (skinLive is { Connected: true } && skinStage is not null && package is not null && document is { ReadOnly: false } edited)
            {
                var folder = Path.GetRelativePath(skinStage.Root, package).Replace('\\', '/');
                if (!folder.StartsWith("..", StringComparison.Ordinal))
                    skinLive.Edited(folder, edited.Text);
            }
        };
        Action markSaved = () => { loaded = package is null ? default : stamp(); skinStage?.Reload(); };
        if (document is not null) { document.Changed += reloadDocument; document.Saved += markSaved; }
        if (inspector is not null)
        {
            DdpArchive readArchive(string path)
            {
                if (new FileInfo(path).Length > ParserLimits.Default.MaxFileBytes)
                    throw new InvalidDataException("The Lumen archive exceeds the file size limit.");
                return DdpArchive.Open(File.ReadAllBytes(path));
            }
            inspector.GameDataArchives = () =>
            {
                var list = new List<(string Label, string FullPath)>();
                var packed = Path.Combine(dataRoot, "data", "lumendata", "packed");
                if (Directory.Exists(packed))
                    foreach (var path in Directory.EnumerateFiles(packed, "*.ddp", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
                        list.Add(($"[DDP] {Path.GetRelativePath(packed, path).Replace('\\', '/')}", path));
                foreach (var (relative, fullPath) in Presentation.TranslationPack.ShippedNutFiles(dataRoot, nutdataOnly: true))
                {
                    var label = relative.StartsWith("data/nutdata/", StringComparison.OrdinalIgnoreCase) ? relative["data/nutdata/".Length..] : relative;
                    list.Add(($"[NUT] {label}", fullPath));
                }
                return list;
            };
            inspector.ArchiveMovies = path => [.. readArchive(path).Index.Movies.Select(movie => movie.Name)];
            inspector.OpenMovie = (path, movie) =>
            {
                bool isNut = Path.GetExtension(path).Equals(".nut", StringComparison.OrdinalIgnoreCase);
                bool isNulm = Path.GetExtension(path).Equals(".nulm", StringComparison.OrdinalIgnoreCase);
                if (movie is null && !isNut && !isNulm && !Path.GetFileName(path).Equals(Waddamburo.Formats.Package.MoviePackage.FileName, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Choose the movie.json file of a movie package.");
                var nextPackage = movie is null && !isNut && !isNulm ? Path.GetDirectoryName(Path.GetFullPath(path))! : null;
                var errors = new List<Waddamburo.Formats.Package.ActionScriptException>();
                LumenMovieContent next;
                if (nextPackage is not null)
                    next = LumenMovieContent.LoadPackage(nextPackage, decodeOnce, scriptErrors: errors);
                else if (isNulm)
                    next = loadNulm(path);
                else if (isNut)
                {
                    if (new FileInfo(path).Length > ParserLimits.Default.MaxFileBytes)
                        throw new InvalidDataException("The NUT file exceeds the file size limit.");
                    next = LumenMovieContent.FromNutPack(Path.GetFileName(path), Waddamburo.Formats.Nut.NutFile.Parse(File.ReadAllBytes(path)));
                }
                else
                    next = LumenMovieContent.Load(readArchive(path).OpenMovie(movie!));
                if (next.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
                    throw new InvalidDataException("The movie contains semantic errors and cannot be opened.");
                Waddamburo.Editor.MovieDocument nextDocument;
                if (nextPackage is not null) nextDocument = new(nextPackage);
                else
                {
                    var (description, names) = Waddamburo.Formats.Package.MovieReference.Describe(next.Definition,
                        [.. next.Textures.Select(texture => (texture.Width, texture.Height))]);
                    nextDocument = new(description, names);
                }
                var nextTextures = next.Textures.Select(upload).ToArray();
                if (document is not null) { document.Changed -= reloadDocument; document.Saved -= markSaved; }
                document = nextDocument;
                package = nextPackage;
                content = next;
                textureIds = nextTextures;
                nameTextures(content, textureIds);
                previewOverrides();
                shownSprite = shownSpriteId = null;
                player = previewPlayer(content);
                if (debugger is not null) debugger.Player = player;
                inspector.SetDocument(document, content.Name, gameData: package is null);
                inspector.TextStyles = new Waddamburo.Editor.TextDocument(package is null ? translationRoot : textRoot);
                inspector.ScriptErrors = errors;
                document.Changed += reloadDocument;
                document.Saved += markSaved;
                loaded = package is null ? default : stamp();
                liveSkinPackage();
            };
        }
        RenderFrame createFrame(double interpolationFraction) => LumenRenderFrameAdapter.Compose(
                player.CreateRenderSnapshot((float)interpolationFraction),
                RenderColor.Black,
                index => index < textureIds.Length
                    ? textureIds[index]
                    : throw new InvalidDataException($"Render snapshot references missing texture {index}."),
                surface => placeholders.TryGetValue(surface, out var placeholder) ? placeholder : textFields.Resolve(surface));
        // The skin's fonts and text styles (its text.json; the skin found up from a lone package), read again when saved.

        (DateTime Skin, DateTime Translation)? textStamp = null;
        void readSkinText()
        {
            static DateTime stampOf(string? root)
            {
                if (root is null) return DateTime.MinValue;
                var file = Path.Combine(root, Waddamburo.Game.Scenes.SkinText.FileName);
                return File.Exists(file) ? File.GetLastWriteTimeUtc(file) : DateTime.MinValue;
            }
            var stamp = (stampOf(textRoot), stampOf(translationRoot));
            if (stamp == textStamp)
                return;
            refreshOverrides = textStamp.HasValue;
            textStamp = stamp;
            string?[] roots = string.Equals(translationRoot, textRoot, StringComparison.OrdinalIgnoreCase)
                ? [textRoot, Waddamburo.Game.Scenes.InstalledSkins.Bundled]
                : [translationRoot, textRoot, Waddamburo.Game.Scenes.InstalledSkins.Bundled];
            Waddamburo.Game.Scenes.SkinText.Current = Waddamburo.Game.Scenes.SkinText.Find(roots,
                static problem => Console.Error.WriteLine($"Skin text styles ignored: {problem}"));
            // ponytail: the theme is read with the text styles (a theme.json edit shows after the next text.json one).
            Waddamburo.Game.Scenes.SkinTheme.Load(roots, static problem => Console.Error.WriteLine($"Skin theme ignored: {problem}"));
        }
        readSkinText();
        previewOverrides();
        if (inspector is not null)
        {
            // Text authoring: the skin's text.json, edited with undo (unsaved styles drawn at once), and previews drawn as
            // the game draws text fields.
            var activeTextRoot = package is null ? translationRoot : textRoot;
            if (activeTextRoot is not null)
                inspector.TextStyles = new Waddamburo.Editor.TextDocument(activeTextRoot);
            inspector.TextTexture = textFields.Resolve;
            inspector.TranslationProjectRoot = translationRoot;
            inspector.OverrideFolder = overrides.DirectoryPath;
            inspector.SetTranslationProject = folder =>
            {
                var (resolved, _) = Waddamburo.Editor.TranslationProject.ResolveDirectories(folder);
                Directory.CreateDirectory(resolved);
                translationRoot = resolved;
                overrides = Presentation.TextureOverrideRenderer.Open(translationRoot, viewerFont);
                openStrings();
                inspector.TranslationStrings = overrides.Strings;
                try
                {
                    Directory.CreateDirectory(appHome);
                    File.WriteAllText(translationPrefPath, translationRoot);
                }
                catch (IOException) { }
                inspector.TranslationProjectRoot = translationRoot;
                inspector.OverrideFolder = overrides.DirectoryPath;
                if (package is null)
                    inspector.TextStyles = new Waddamburo.Editor.TextDocument(translationRoot);
                textStamp = null;
                readSkinText();
                refreshOverrides = true;
            };
            inspector.TranslationStrings = overrides.Strings;
            inspector.SetTranslationLanguage = language =>
            {
                overrides.Strings.Language = language;
                try
                {
                    Directory.CreateDirectory(appHome);
                    File.WriteAllText(languagePrefPath, language);
                }
                catch (IOException) { }
                refreshOverrides = true;
            };
            inspector.ReloadTranslationStyles = () =>
            {
                overrides.Strings.Reload();
                if (package is null)
                    inspector.TextStyles = new Waddamburo.Editor.TextDocument(translationRoot);
                textStamp = null;
                readSkinText();
                refreshOverrides = true;
            };
            inspector.RenderTranslation = (key, bytes, original, stylesRoot) =>
            {
                // The text in the Studio's language, from the strings of the project the bytes come from.
                var strings = stylesRoot is null ? overrides.Strings : new Waddamburo.Game.Scenes.TranslationStrings(stylesRoot) { Language = overrides.Strings.Language };
                if (strings.Localize(key, bytes) is not { } localized) return null;
                bytes = localized;
                // ponytail: the other project's styles are swapped in globally for the one render (redraws text once after).
                var current = Waddamburo.Game.Scenes.SkinText.Current;
                if (stylesRoot is not null)
                    Waddamburo.Game.Scenes.SkinText.Current = Waddamburo.Game.Scenes.SkinText.Find([stylesRoot],
                        static problem => Console.Error.WriteLine($"Merged text styles ignored: {problem}")).WithFallback(current);
                try
                {
                    var image = Presentation.TextureOverrideRenderer.Replacement(bytes,
                        new LumenTextureContent(0, original.Width, original.Height, ImmutableArray.Create(original.Rgba)), viewerFont);
                    return new(image.Width, image.Height, image.Pixels());
                }
                finally { if (stylesRoot is not null) Waddamburo.Game.Scenes.SkinText.Current = current; }
            };
            System.Diagnostics.Process? game = null;
            inspector.GameRunning = () => game is { HasExited: false };
            inspector.PickInGame = () =>
            {
                if (game is not { HasExited: false } running) return;
                running.StandardInput.WriteLine("pick");
                running.StandardInput.Flush();
            };
            inspector.LaunchGame = () =>
            {
                if (game is { HasExited: false }) game.Kill(entireProcessTree: true); // a fresh start in the language now

                var start = Waddamburo.Editor.GameChild.Command($"--game-data={dataRoot}",
                    $"--translation={translationRoot}", $"--translation-language={overrides.Strings.Language}", "--no-crash-screen");
                start.RedirectStandardOutput = start.RedirectStandardError = start.RedirectStandardInput = true;
                game = new System.Diagnostics.Process { StartInfo = start };
                // Its output passes through; a texture picked in its inspect mode (F4) opens here.
                game.OutputDataReceived += (_, line) =>
                {
                    if (line.Data is not { } text) return;
                    Console.WriteLine(text);
                    if (text.StartsWith(Flow.GameShell.PickPrefix, StringComparison.Ordinal)
                        && text[Flow.GameShell.PickPrefix.Length..].Split('\t') is [var archive, var movie, var index] && int.TryParse(index, out var texture))
                        inspector.Reveal(Path.Combine(dataRoot, "data", "lumendata", "packed", archive), movie, texture);
                };
                game.ErrorDataReceived += (_, line) => { if (line.Data is { } text) Console.Error.WriteLine(text); };
                game.Start();
                game.BeginOutputReadLine();
                game.BeginErrorReadLine();
            };
            inspector.ScanTranslationOverview = () => Presentation.TranslationPack.ScanOverview(dataRoot, translationRoot, viewerFont, overrides.Strings.Language);
            inspector.ExportTranslation = (path, withTitles) => Presentation.TranslationPack.Export(dataRoot, overrides.DirectoryPath, viewerFont, path, includeSongTitles: withTitles, language: overrides.Strings.Language);
            inspector.TranslationStudio = startTranslation;
            if (startTranslation)
                inspector.ShowTranslationOverview();
            LumenTextureContent original(string name)
            {
                var index = document!.Root["textures"]!.AsObject().Select(entry => entry.Key).ToList().IndexOf(name);
                if (package is not null || index < 0) throw new InvalidOperationException("Select an archive texture.");
                return content.Textures[index];
            }
            inspector.CaptionFont = viewerFont;
            inspector.OriginalTexture = name => (nint)upload(original(name)).Value;
            inspector.OriginalPixels = name => original(name).Pixels();
            inspector.ReadComposition = name => overrides.Composition(original(name));
            inspector.TextureForKey = key =>
            {
                if (package is not null || document is null) return null;
                var size = key.Split('/')[0];
                var names = document.Root["textures"]!.AsObject().Select(entry => entry.Key).ToList();
                for (int i = 0; i < names.Count && i < content.Textures.Length; i++)
                    if ($"{content.Textures[i].Width}x{content.Textures[i].Height}" == size && overrides.Key(content.Textures[i]) == key)
                        return names[i];
                return null;
            };
            RenderTextureId? compositionPreview = null;
            inspector.DrawComposition = (name, layout, width, height) =>
            {
                var pixels = Presentation.TextureOverrideRenderer.Render(layout, width, height, viewerFont, layout.KeepOriginal ? original(name).Pixels() : null);
                if (compositionPreview is { } previous) application.ReleaseTexture(previous);
                compositionPreview = application.UploadRgba8((uint)width, (uint)height, pixels);
                return (nint)compositionPreview.Value.Value;
            };
            inspector.SaveTextureOverride = (name, bytes) =>
            {
                overrides.Save(original(name), bytes);
                refreshOverrides = true;
            };
            inspector.ExportTexturePng = (name, destination) =>
            {
                var tex = original(name);
                var targetPath = Path.HasExtension(destination) ? destination : destination + ".png";
                Waddamburo.Upscale.PngFile.Write(targetPath, (uint)tex.Width, (uint)tex.Height, tex.Pixels());
            };
            inspector.ExportAllTexturesPng = folder =>
            {
                if (package is not null) throw new InvalidOperationException("Open a .ddp or .nut archive first.");
                Directory.CreateDirectory(folder);
                var names = document!.Root["textures"]!.AsObject().Select(entry => entry.Key).ToList();
                var invalid = Path.GetInvalidFileNameChars();
                for (int i = 0; i < names.Count; i++)
                {
                    var tex = content.Textures[i];
                    var safe = string.Concat(names[i].Select(c => invalid.Contains(c) ? '_' : c));
                    if (string.IsNullOrWhiteSpace(safe)) safe = $"texture_{i}";
                    Waddamburo.Upscale.PngFile.Write(Path.Combine(folder, $"{safe}.png"), (uint)tex.Width, (uint)tex.Height, tex.Pixels());
                }
                return names.Count;
            };
        }
        var simulationTick = 0;
        var treeEvery = int.TryParse(DiagnosticSwitches.TreeEvery, out var every) ? every : 0;
        var treeFilter = DiagnosticSwitches.TreeFilter?.Split('|', StringSplitOptions.RemoveEmptyEntries) ?? [];
        var result = application.Run(
            createFrame,
            keyboard =>
            {
                if (refreshOverrides)
                {
                    previewOverrides();
                    refreshOverrides = false;
                }
                simulationTick++;
                skinLive?.Drain();
                if (simulationTick % 30 == 0)
                    readSkinText();
                if (package is not null && (debugger is not null || inspector is not null) && simulationTick % 30 == 0)
                    reload();
                keyboard = inputTimeline.Apply(simulationTick, keyboard);
                foreach (var invocation in callbackInvocations.Where(invocation => invocation.Tick == simulationTick))
                    invoke(invocation);
                if (debugger is null)
                {
                    if (inspector?.TakeTick() != false)
                    {
                        exampleTick?.Invoke();
                        player.Advance(LumenInputAdapter.CreateSnapshot(keyboard));
                    }
                    // Diagnostic: WADDAMBURO_TREE_EVERY=N prints the display list every N ticks (lines containing
                    // WADDAMBURO_TREE_FILTER, '|'-separated, when set).
                    if (treeEvery > 0 && simulationTick % treeEvery == 0)
                        foreach (var line in player.DescribeDisplayList().Where(line => treeFilter.Length == 0 || treeFilter.Any(line.Contains)))
                            Console.WriteLine($"[tree {simulationTick}] {line}");
                    // Diagnostic: WADDAMBURO_READ=main.isAllEnd prints that script value when it changes.
                    if (readPath is not null && player.ReadScriptValue(readPath) is var read && !Equals(read, lastRead))
                    {
                        Console.WriteLine($"[read] tick {simulationTick}: {readPath} = {read ?? "null"}");
                        lastRead = read;
                    }
                }
                else if (inspector?.TakeTick() != false)
                    debugger.Tick(keyboard);
            },
            frameLimit,
            tickLimit,
            screenshotPath is null ? null : capture => ScreenshotWriter.Write(screenshotPath, capture));
        if (!player.Callbacks.IsEmpty)
        {
            Console.WriteLine("Lumen callbacks: " + string.Join(", ", player.Callbacks.Select(callback =>
                $"{callback.Name}({string.Join(", ", callback.Parameters)})")));
        }
        foreach (var diagnostic in player.Diagnostics)
        {
            Console.WriteLine(
                $"{diagnostic.Severity} {diagnostic.Code} at character {diagnostic.CharacterId} frame {diagnostic.Frame}: {diagnostic.Message}");
        }
        if (result.DroppedTicks > 0)
            Console.Error.WriteLine($"Warning PLT_DROPPED_TICKS: dropped {result.DroppedTicks} simulation ticks.");
        return result.RenderedFrames;
    }

    private static string? findSkinUp(string folder)
    {
        for (var directory = new DirectoryInfo(folder); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "skin.json")))
                return directory.FullName;
        return null;
    }
}
