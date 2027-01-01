using System.Collections.Concurrent;
using System.Collections.Immutable;
using Waddamburo.Formats.IO;

namespace Waddamburo.Formats.Ddp;

/// <summary>
/// Provides zero-copy movie and texture views over one caller-owned DDP buffer.
/// Keep the source memory alive and unchanged while using returned views.
/// </summary>
public sealed class DdpArchive
{
    private readonly ReadOnlyMemory<byte> _data;

    private DdpArchive(ReadOnlyMemory<byte> data, DdpArchiveIndex index)
    {
        _data = data;
        Index = index;
    }

    public DdpArchiveIndex Index { get; }

    public static DdpArchive Open(ReadOnlyMemory<byte> data, ParserLimits? limits = null) =>
        new(data, DdpArchiveIndex.Parse(data, limits));

    private static readonly ConcurrentDictionary<string, WeakReference<DdpArchive>> OpenFiles = new();

    /// <summary>
    /// An archive file, memory-mapped (<see cref="MappedFileMemory"/>): textures read once for an upload cost no
    /// heap, and the OS can drop their pages again. While the archive is in use, opening its file again returns it
    /// (as the first open parsed it, with that open's limits).
    /// </summary>
    public static DdpArchive OpenFile(string path, ParserLimits? limits = null)
    {
        var fullPath = Path.GetFullPath(path);
        if (OpenFiles.TryGetValue(fullPath, out var open) && open.TryGetTarget(out var archive))
            return archive;
        archive = Open(contents(fullPath), limits);
        OpenFiles[fullPath] = new WeakReference<DdpArchive>(archive);
        return archive;
    }

    // Read whole where the platform or the file system can't map it.
    private static ReadOnlyMemory<byte> contents(string path)
    {
        try { return MappedFileMemory.Map(path); }
        catch (Exception exception) when (exception is IOException or NotSupportedException or UnauthorizedAccessException
            or DllNotFoundException or EntryPointNotFoundException)
        { return File.ReadAllBytes(path); }
    }

    public DdpMovieView OpenMovie(string name) => OpenMovie(Index.GetMovie(name));

    public DdpMovieView OpenMovie(DdpMovieEntry movie)
    {
        ArgumentNullException.ThrowIfNull(movie);
        if (movie.Index < 0 || movie.Index >= Index.Movies.Length ||
            !ReferenceEquals(Index.Movies[movie.Index], movie))
            throw new ArgumentException("The movie entry does not belong to this DDP archive.", nameof(movie));

        var textures = ImmutableArray.CreateBuilder<DdpTextureView>(movie.TextureEnd - movie.TextureBegin);
        for (var index = movie.TextureBegin; index < movie.TextureEnd; index++)
        {
            var texture = Index.Textures[index];
            textures.Add(new DdpTextureView(texture, slice(texture.Offset, texture.Length)));
        }

        return new DdpMovieView(movie, slice(movie.Offset, movie.Length), textures.MoveToImmutable());
    }

    private ReadOnlyMemory<byte> slice(long offset, uint length) =>
        _data.Slice(checked((int)offset), checked((int)length));
}

public sealed record DdpMovieView(
    DdpMovieEntry Entry,
    ReadOnlyMemory<byte> Data,
    ImmutableArray<DdpTextureView> Textures);

public sealed record DdpTextureView(
    DdpTextureEntry Entry,
    ReadOnlyMemory<byte> Data);
