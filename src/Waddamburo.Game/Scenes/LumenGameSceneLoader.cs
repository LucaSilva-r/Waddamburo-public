using System.Collections.Immutable;
using Waddamburo.Formats.Diagnostics;
using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Scenes;

public interface ILumenMovieContentSource
{
    ValueTask<LumenMovieContent> LoadAsync(
        string archiveId,
        string movieId,
        CancellationToken cancellationToken);
}

public interface ILumenMovieContentScope : ILumenMovieContentSource, IDisposable;

public interface IScopedLumenMovieContentSource : ILumenMovieContentSource
{
    ILumenMovieContentScope CreateSceneScope();
}

/// <summary>Creates a fresh host and optional post-construction initializer for one layer.</summary>
public interface ILumenLayerHostFactory
{
    LumenLayerHost Create(SceneLayerDefinition layer);
}

public sealed record LumenLayerHost(
    ILumenHostBinding? Binding,
    Action<LumenPlayer>? Initialize = null);

public sealed record LoadedLumenLayer(
    SceneLayerDefinition Definition,
    LumenMovieContent Content,
    uint TextureOffset,
    uint TextureCount);

/// <summary>CPU-owned loaded Lumen scene; platform adapters own uploaded textures.</summary>
public sealed class LumenGameSceneInstance : IGameSceneInstance
{
    private readonly ImmutableArray<object> _hostLifetimes;
    private bool _disposed;

    internal LumenGameSceneInstance(
        SceneId id,
        LumenScenePlayer player,
        ImmutableArray<LoadedLumenLayer> layers,
        ImmutableArray<object> hostLifetimes,
        ImmutableArray<LumenLayerHost> hosts = default)
    {
        Id = id;
        _hosts = hosts.IsDefault ? [] : hosts;
        Player = player;
        Layers = layers;
        Textures = [.. layers.SelectMany(static layer => layer.Content.Textures)];
        _hostLifetimes = hostLifetimes;
    }

    public SceneId Id { get; private set; }

    public void ContinueAs(SceneId scene) => Id = scene;

    public LumenScenePlayer Player { get; }

    public ImmutableArray<LoadedLumenLayer> Layers { get; private set; }

    /// <summary>The movie on the layer with this role (its host id), or null.</summary>
    public LumenPlayer? Movie(string hostId)
    {
        for (var index = 0; index < Layers.Length; index++)
            if (Layers[index].Definition.HostId == hostId)
                return Player.Layers[index].Player;
        return null;
    }

    private readonly ImmutableArray<LumenLayerHost> _hosts;

    /// <summary>
    /// Puts a new version of a layer's movie in its place, the screen going on (a skin's package saved while it is up):
    /// the same host, everything the engine gave the old movie (its states and lists), its request handler and tap; its
    /// textures after the scene's (<see cref="Textures"/> grows by them). Returns the new movie.
    /// </summary>
    public LumenPlayer Swap(int index, LumenMovieContent content)
    {
        var old = Player.Layers[index];
        var host = index < _hosts.Length ? _hosts[index] : new LumenLayerHost(null);
        // Everything the old movie was told, before the new one's first frame reads it.
        var player = content.CreatePlayer(Player.StageWidth, Player.StageHeight, new InGameBinding(host.Binding),
            beforeFirstFrame: made =>
            {
                foreach (var provided in old.Player.ProvidedNow())
                {
                    if (provided.Kind == Lumen.Provider.WdKind.List) made.PublishItem(provided.Name, provided.Index, provided.Values[0], provided.Drum);
                    else made.Publish(provided.Name, provided.Values[0], provided.Drum);
                }
            });
        player.Name = old.Player.Name;
        player.Archive = old.Player.Archive;
        player.RequestHandler = old.Player.RequestHandler;
        player.ProviderTap = old.Player.ProviderTap;
        host.Initialize?.Invoke(player);
        var offset = (uint)Textures.Length;
        var count = (uint)content.Textures.Length;
        Player.ReplaceLayer(index, old with { Player = player, TextureOffset = offset, TextureCount = count });
        Layers = Layers.SetItem(index, new LoadedLumenLayer(Layers[index].Definition, content, offset, count));
        Textures = Textures.AddRange(content.Textures);
        return player;
    }

    /// <summary>
    /// Points a layer's movie at the textures of a fresh decode of it (its texture replacements changed), the movie
    /// playing on where it is: the new textures go after the scene's, the old ones stay unused until the scene ends.
    /// </summary>
    public void Retexture(int index, LumenMovieContent content)
    {
        var offset = (uint)Textures.Length;
        var count = (uint)content.Textures.Length;
        Player.ReplaceLayer(index, Player.Layers[index] with { TextureOffset = offset, TextureCount = count });
        Layers = Layers.SetItem(index, Layers[index] with { TextureOffset = offset, TextureCount = count });
        Textures = Textures.AddRange(content.Textures);
    }

    public ImmutableArray<LumenTextureContent> Textures { get; private set; }

    /// <summary>Keeps texture dimensions and indices while dropping uploaded CPU pixels.</summary>
    public void ReleaseUploadedTexturePixels()
    {
        foreach (var layer in Layers)
            layer.Content.ReleaseDecodedTexturePixels();
        Textures = [.. Textures.Select(static texture => texture with { Rgba8 = [], Bc7 = default, Blocks = default })];
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        foreach (var lifetime in _hostLifetimes.Reverse())
        {
            if (lifetime is IAsyncDisposable asyncDisposable)
                await asyncDisposable.DisposeAsync().ConfigureAwait(false);
            else if (lifetime is IDisposable disposable)
                disposable.Dispose();
        }
    }
}

/// <summary>Loads immutable content and constructs isolated players for every scene layer.</summary>
public sealed class LumenGameSceneLoader : IGameSceneLoader
{
    private readonly ILumenMovieContentSource _contentSource;
    private readonly ILumenLayerHostFactory _hostFactory;
    private readonly float _stageWidth;
    private readonly float _stageHeight;

    /// <summary>
    /// Called for each movie of a scene being loaded, before its first frame runs: the host publishes what the movie
    /// may read at once (the screen, the results...), so a skin's scripts never see a screen's values arrive late.
    /// </summary>
    public Action<SceneId, LumenPlayer>? Prepare { get; set; }

    public LumenGameSceneLoader(
        ILumenMovieContentSource contentSource,
        ILumenLayerHostFactory hostFactory,
        float stageWidth = 1280,
        float stageHeight = 720)
    {
        _contentSource = contentSource ?? throw new ArgumentNullException(nameof(contentSource));
        _hostFactory = hostFactory ?? throw new ArgumentNullException(nameof(hostFactory));
        if (!float.IsFinite(stageWidth) || stageWidth <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageWidth));
        if (!float.IsFinite(stageHeight) || stageHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(stageHeight));
        _stageWidth = stageWidth;
        _stageHeight = stageHeight;
    }

    public async ValueTask<IGameSceneInstance> LoadAsync(
        SceneDefinition definition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(definition);
        var loaded = ImmutableArray.CreateBuilder<LoadedLumenLayer>(definition.Layers.Length);
        var players = ImmutableArray.CreateBuilder<LumenSceneLayer>(definition.Layers.Length);
        var lifetimes = ImmutableArray.CreateBuilder<object>(definition.Layers.Length);
        var hosts = ImmutableArray.CreateBuilder<LumenLayerHost>(definition.Layers.Length);
        uint textureOffset = 0;
        using var scope = (_contentSource as IScopedLumenMovieContentSource)?.CreateSceneScope();
        var contentSource = (ILumenMovieContentSource?)scope ?? _contentSource;
        try
        {
            foreach (var layer in definition.Layers)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var content = await contentSource
                    .LoadAsync(layer.ArchiveId, layer.MovieId, cancellationToken)
                    .ConfigureAwait(false);
                if (content.Diagnostics.Any(static diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
                    throw new InvalidDataException($"Lumen movie '{layer.MovieId}' contains semantic errors.");

                var host = _hostFactory.Create(layer)
                    ?? throw new InvalidOperationException($"Host factory returned null for '{layer.HostId}'.");
                if (host.Binding is IDisposable or IAsyncDisposable)
                    lifetimes.Add(host.Binding);
                hosts.Add(host);
                var prepare = Prepare;
                var player = content.CreatePlayer(_stageWidth, _stageHeight, new InGameBinding(host.Binding), beforeFirstFrame: made =>
                {
                    made.Name = layer.MovieId;
                    made.Archive = layer.ArchiveId;
                    prepare?.Invoke(definition.Id, made);
                });
                host.Initialize?.Invoke(player);
                var textureCount = checked((uint)content.Textures.Length);
                loaded.Add(new LoadedLumenLayer(layer, content, textureOffset, textureCount));
                players.Add(new LumenSceneLayer(player, layer.Transform, textureOffset, textureCount) { Anchor = layer.Anchor, Ui = layer.Ui });
                textureOffset = checked(textureOffset + textureCount);
            }

            return new LumenGameSceneInstance(
                definition.Id,
                new LumenScenePlayer(_stageWidth, _stageHeight, players.MoveToImmutable()),
                loaded.MoveToImmutable(),
                lifetimes.ToImmutable(),
                hosts.MoveToImmutable());
        }
        catch
        {
            for (var index = lifetimes.Count - 1; index >= 0; index--)
            {
                var lifetime = lifetimes[index];
                if (lifetime is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else if (lifetime is IDisposable disposable)
                    disposable.Dispose();
            }
            throw;
        }
    }
}

/// <summary>
/// The game gives every movie a global Lumen object; movies without one run their developer mode
/// (sample data, self-start). Unregistered methods on the default object return undefined.
/// </summary>
internal sealed class InGameBinding(ILumenHostBinding? inner) : ILumenHostBinding
{
    public void Install(LumenHostContext context)
    {
        inner?.Install(context);
        if (!context.IsRegistered("Lumen"))
            context.RegisterObject("Lumen", static _ => { });
    }
}
