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
    private readonly ConcurrentDictionary<string, Lazy<LumenMovieContent>> _cache = new(StringComparer.OrdinalIgnoreCase);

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

    /// <summary>Called with every movie as it is read (its path under lumen/, before anything uses it); any thread.</summary>
    public Action<string, LumenMovieContent>? Decoded { get; init; }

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
        return _cache.GetOrAdd(normalized, key => new(() =>
        {
            var content = LumenMovieContent.LoadNulm(Path.Combine(_lumenRoot, key), _limits);
            Decoded?.Invoke(key, content);
            LumenPlayer.Compile(content.Definition);
            return content;
        })).Value;
    }

    /// <summary>
    /// The movies the scripts of these folders (under script/) name, in order. A compiled script keeps its strings as
    /// they are but without an end, so a name is the longest one that is a movie.
    /// </summary>
    public IEnumerable<string> MoviesOf(params string[] scriptFolders)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var folder in scriptFolders)
        {
            var path = Path.Combine(DataRoot, "script", folder);
            if (!Directory.Exists(path))
                continue;
            foreach (var script in Directory.EnumerateFiles(path, "*.tlb", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
                foreach (var name in NamesIn(readScript(script), Exists))
                    if (seen.Add(name))
                        yield return name;
        }
    }

    // Kept once read: a screen's script loads dozens of modules as it opens, 100 ms of small reads on a hard disk.
    private readonly ConcurrentDictionary<string, byte[]> _scripts = new(StringComparer.OrdinalIgnoreCase);

    private byte[] readScript(string path) => _scripts.GetOrAdd(Path.GetFullPath(path), File.ReadAllBytes);

    /// <summary>A compiled script by its name under script/ ("entry/entry"); null: no such script.</summary>
    public byte[]? Script(string name)
    {
        var path = Path.Combine(DataRoot, "script", name.Replace('/', Path.DirectorySeparatorChar) + ".tlb");
        return _scripts.ContainsKey(Path.GetFullPath(path)) || File.Exists(path) ? readScript(path) : null;
    }

    internal static IEnumerable<string> NamesIn(byte[] script, Func<string, bool> exists)
    {
        var text = System.Text.Encoding.Latin1.GetString(script);
        for (var at = text.IndexOf("lumen/", StringComparison.Ordinal); at >= 0; at = text.IndexOf("lumen/", at + 1, StringComparison.Ordinal))
        {
            var start = at + "lumen/".Length;
            var end = start;
            while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '_' or '/'))
                end++;
            for (; end > start; end--)
                if (exists(text[start..end]))
                {
                    yield return text[start..end];
                    break;
                }
        }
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
    private readonly Dictionary<LumenMovieContent, (uint Offset, uint Count)> _offsets = new(ReferenceEqualityComparer.Instance);
    private (LumenMovieContent Content, List<RenderTextureId> Uploaded)? _partial;

    /// <summary>A movie's textures up, and where they start; its pixels are let go of (they stay up for good).</summary>
    public (uint Offset, uint Count) Register(LumenMovieContent content)
    {
        while (!UploadAhead(content)) { }
        return _offsets[content];
    }

    /// <summary>Uploads one more of a movie's textures; true once all are up.</summary>
    public bool UploadAhead(LumenMovieContent content)
    {
        if (_offsets.ContainsKey(content))
            return true;
        // Another movie half way up: finished first, so at most one waits.
        if (_partial is { } other && !ReferenceEquals(other.Content, content))
            Register(other.Content);
        var (_, uploaded) = _partial ??= (content, []);
        if (uploaded.Count < content.Textures.Length)
        {
            var texture = content.Textures[uploaded.Count];
            uploaded.Add(upload(texture));
            Uploaded?.Invoke(uploaded[^1], texture);
        }
        if (uploaded.Count < content.Textures.Length)
            return false;
        _partial = null;
        _offsets[content] = (checked((uint)_textures.Count), checked((uint)uploaded.Count));
        _textures.AddRange(uploaded);
        All = [.. _textures];
        content.ReleaseDecodedTexturePixels();
        return true;
    }

    /// <summary>Called with every texture as it goes up.</summary>
    public Action<RenderTextureId, LumenTextureContent>? Uploaded { get; init; }

    /// <summary>Takes every texture down (nothing of the pool may be drawn after).</summary>
    public void Release()
    {
        foreach (var texture in _textures.Concat(_partial?.Uploaded ?? []))
            application.ReleaseTexture(texture);
        _textures.Clear();
        _offsets.Clear();
        _partial = null;
        All = [];
    }

    /// <summary>Every uploaded texture, by index (the movies' quads index it).</summary>
    public RenderTextureId[] All { get; private set; } = [];

    public RenderTextureId Resolve(uint index) =>
        index < _textures.Count
            ? _textures[(int)index]
            : throw new InvalidDataException($"Nijiiro scene references missing texture {index}.");

    private RenderTextureId upload(LumenTextureContent texture)
    {
        var id = uploadAs(texture);
        if (texture.Upscalable)
            application.MarkSharp(id, texture.Width, texture.Height);
        return id;
    }

    private RenderTextureId uploadAs(LumenTextureContent texture)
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
        var (offset, count) = textures.Register(content);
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
