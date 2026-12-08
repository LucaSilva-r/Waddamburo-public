using System.Collections.Concurrent;
using Waddamburo.Formats;
using Waddamburo.Game;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Loads and caches loose x64 Nijiiro Lumen movies (<c>*.nulm</c> + <c>*.nutexb</c>) from a <c>Data/x64</c>
/// (or <c>Data/x64/lumen</c>) directory.
/// </summary>
public sealed class NijiiroMovieSource : ILumenMovieContentSource
{
    public const float StageWidth = 1920f;
    public const float StageHeight = 1080f;

    private readonly string _lumenRoot;
    private readonly ParserLimits _limits;
    private readonly ConcurrentDictionary<string, LumenMovieContent> _cache = new(StringComparer.OrdinalIgnoreCase);

    public NijiiroMovieSource(string rootPath, ParserLimits? limits = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        var full = Path.GetFullPath(rootPath);
        var lumenSubdir = Path.Combine(full, "lumen");
        _lumenRoot = Directory.Exists(lumenSubdir) ? lumenSubdir : full;
        DataRoot = Directory.Exists(lumenSubdir) ? full : Path.GetDirectoryName(full) ?? full;
        _limits = limits ?? ParserLimits.Default;
    }

    public string DataRoot { get; }

    public string LumenRoot => _lumenRoot;

    public string ResolveNulmPath(string relativeMoviePath)
    {
        var normalized = relativeMoviePath.Replace('\\', '/').TrimStart('/');
        if (!normalized.EndsWith(".nulm", StringComparison.OrdinalIgnoreCase))
            normalized += ".nulm";
        return Path.Combine(_lumenRoot, normalized);
    }

    public bool Exists(string relativeMoviePath) => File.Exists(ResolveNulmPath(relativeMoviePath));

    public LumenMovieContent Load(string relativeMoviePath)
    {
        var normalized = relativeMoviePath.Replace('\\', '/').TrimStart('/');
        if (!normalized.EndsWith(".nulm", StringComparison.OrdinalIgnoreCase))
            normalized += ".nulm";
        return _cache.GetOrAdd(normalized, key => LumenMovieContent.LoadNulm(Path.Combine(_lumenRoot, key), _limits));
    }

    public ValueTask<LumenMovieContent> LoadAsync(string archiveId, string movieId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var path = string.IsNullOrWhiteSpace(archiveId) ? movieId : $"{archiveId.TrimEnd('/')}/{movieId.TrimStart('/')}";
        return ValueTask.FromResult(Load(path));
    }
}

/// <summary>
/// Deduplicated GPU texture pool for a Nijiiro scene: each distinct <c>*.nulm</c> uploads its BC7 layers once
/// and shares its <c>TextureOffset</c> across every layer and nested child movie instance.
/// </summary>
public sealed class NijiiroTexturePool(SdlApplication application)
{
    private readonly List<RenderTextureId> _textures = [];
    private readonly Dictionary<string, (uint Offset, uint Count)> _offsets = new(StringComparer.OrdinalIgnoreCase);

    public (uint Offset, uint Count) Register(string movieKey, LumenMovieContent content)
    {
        if (_offsets.TryGetValue(movieKey, out var existing))
            return existing;
        var offset = checked((uint)_textures.Count);
        foreach (var texture in content.Textures)
            _textures.Add(upload(texture));
        var entry = (offset, checked((uint)content.Textures.Length));
        _offsets[movieKey] = entry;
        All = [.. _textures];
        return entry;
    }

    /// <summary>Every uploaded texture, by index (the movies' quads index it).</summary>
    public RenderTextureId[] All { get; private set; } = [];

    public RenderTextureId Resolve(uint index) =>
        index < _textures.Count
            ? _textures[(int)index]
            : throw new InvalidDataException($"Nijiiro scene references missing texture {index}.");

    private RenderTextureId upload(LumenTextureContent texture)
    {
        if (!texture.Bc7.IsEmpty)
        {
            if (application.SupportsBc7 && texture.Width % 4 == 0 && texture.Height % 4 == 0)
                return application.UploadBlocks(TextureBlockFormat.Bc7, checked((uint)texture.Width), checked((uint)texture.Height), texture.Bc7.Span);
            var rgba = Bc7.Decode(texture.Bc7.Span, texture.Width, texture.Height);
            return application.UploadRgba8(checked((uint)texture.Width), checked((uint)texture.Height), rgba);
        }
        var pixels = System.Runtime.InteropServices.ImmutableCollectionsMarshal.AsArray(texture.Rgba8)!;
        return application.UploadRgba8(checked((uint)texture.Width), checked((uint)texture.Height), pixels);
    }
}

/// <summary>Helper for instantiating top-level and nested Nijiiro Lumen movies with shared GPU textures.</summary>
public sealed class NijiiroMovieBuilder(NijiiroMovieSource source, NijiiroTexturePool textures)
{
    public (LumenPlayer Player, uint TextureOffset, uint TextureCount) CreatePlayer(
        string relativeMoviePath,
        float? stageWidth = null,
        float? stageHeight = null)
    {
        var content = source.Load(relativeMoviePath);
        var (offset, count) = textures.Register(relativeMoviePath, content);
        var player = new LumenPlayer(
            content.Definition,
            stageWidth ?? content.Definition.Properties?.StageWidth ?? NijiiroMovieSource.StageWidth,
            stageHeight ?? content.Definition.Properties?.StageHeight ?? NijiiroMovieSource.StageHeight)
        {
            Name = content.Name,
            BaseTextureOffset = offset,
        };
        return (player, offset, count);
    }

    public LumenSceneLayer CreateLayer(string relativeMoviePath, LumenMatrix? transform = null)
    {
        var (player, _, _) = CreatePlayer(relativeMoviePath, NijiiroMovieSource.StageWidth, NijiiroMovieSource.StageHeight);
        return new LumenSceneLayer(player, transform ?? LumenMatrix.Identity, 0, uint.MaxValue);
    }

    public LumenPlayer? MountChild(LumenPlayer parent, string clipPath, string childMoviePath)
        => MountChild(parent, clipPath, childMoviePath, out _);

    public LumenPlayer? MountChild(LumenPlayer parent, string clipPath, string childMoviePath, out string canonicalPath)
    {
        if (!source.Exists(childMoviePath))
        {
            canonicalPath = "";
            return null;
        }
        var (child, _, _) = CreatePlayer(childMoviePath);
        return parent.SetInstanceLoadedMovie(clipPath, new LumenLoadedMovie(child, 0), out canonicalPath) ? child : null;
    }
}
