using SharpCompress.Archives;
using Waddamburo.Formats.Packages;

namespace Waddamburo.App.Cli;

/// <summary>
/// Takes a game's data out of the player's own dump, on the device itself: an archive (zip, 7z, rar, tar,
/// any folder layout inside), arcade update packages (DATA00010.BIN and on, also inside an archive), several of them in
/// one go. Only the files <paramref name="match"/> gives a place are written (Green's: <see cref="GreenData.Match"/>), so
/// nothing else of a 20 GB dump lands on the phone. Later
/// sources overwrite earlier ones. Each file is written beside its place and moved in once complete, so a cancelled or
/// broken import never leaves a cut file, and one already there at its size is not written again (a retry resumes).
/// </summary>
public sealed class DumpImport(string root, Func<string, string?> match)
{
    private Stream? _source;

    /// <summary>Whether a file in its place (its path, the dump's size for it) is this one changed after an earlier import
    /// (converted), and stays.</summary>
    public Func<string, long, bool>? Kept { get; init; }

    /// <summary>Where the files are already, when root is a folder of its own for the new ones: one there at its size is
    /// not written to root.</summary>
    // ponytail: by size alone, as a resumed import; a damaged file of the right size stays.
    public string? Installed { get; init; }

    /// <summary>A file is in its place, whole (written now, or found there): its path. From the thread that imports.</summary>
    public Action<string>? Landed { get; init; }

    /// <summary>Files written (or found already in place) so far.</summary>
    public int Files => Volatile.Read(ref _files);

    private int _files;

    /// <summary>What the last source turned out to be ("7Zip, solid", "zip", "arcade package"), for the import's report.</summary>
    public string? Kind { get; private set; }

    /// <summary>Entries read so far (files and folders, the game's or not).</summary>
    public int Entries => Volatile.Read(ref _entries);

    private int _entries;
    private readonly HashSet<string> _seen = new(StringComparer.Ordinal);

    /// <summary>The entry being read (inside the archive or package), and whether it is written (else skipped: a solid
    /// archive still has to decompress it).</summary>
    public (string Entry, bool Taken)? Current => _current is { } current ? (current.Item1, current.Item2) : null;

    private volatile Tuple<string, bool>? _current; // a reference: read whole from the screen's thread

    /// <summary>How far through the source being read (0 to 1).</summary>
    public double Progress => _source is { CanSeek: true, Length: > 0 } source ? (double)source.Position / source.Length : 0;

    /// <summary>The files an archive lists and their sizes, read from its directory alone (nothing is unpacked); none for an update package.</summary>
    public static List<(string Name, long Size)> List(Stream source)
    {
        Span<byte> head = stackalloc byte[4];
        var read = source.ReadAtLeast(head, 4, throwOnEndOfStream: false);
        source.Position = 0;
        if (ArcadePackage.IsPackage(head[..read]))
            return [];
        if (head[..read] is [(byte)'P', (byte)'K', ..])
        {
            using var zip = openZip(source);
            return [.. zip.Entries.Select(static entry => (entry.FullName, entry.Length))];
        }
        using var archive = ArchiveFactory.OpenArchive(source);
        return [.. archive.Entries.Where(static entry => entry.Key is not null).Select(static entry => (entry.Key!, entry.Size))];
    }

    // Zips from Japanese Windows name their files in Shift-JIS, unmarked: read so when they are no UTF-8.
    // ponytail: Shift-JIS alone; another code page's names come out wrong, as they do elsewhere.
    private static System.IO.Compression.ZipArchive openZip(Stream source)
    {
        var zip = new System.IO.Compression.ZipArchive(source, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true);
        if (!zip.Entries.Any(static entry => entry.FullName.Contains('\uFFFD')))
            return zip;
        zip.Dispose();
        source.Position = 0;
        System.Text.Encoding.RegisterProvider(System.Text.CodePagesEncodingProvider.Instance);
        return new System.IO.Compression.ZipArchive(source, System.IO.Compression.ZipArchiveMode.Read, leaveOpen: true, System.Text.Encoding.GetEncoding(932));
    }

    /// <summary>Imports one source (seekable: a file).</summary>
    public void Import(Stream source, CancellationToken token = default)
    {
        _source = source;
        Span<byte> head = stackalloc byte[4];
        var read = source.ReadAtLeast(head, 4, throwOnEndOfStream: false);
        source.Position = 0;
        Kind = null;
        if (ArcadePackage.IsPackage(head[..read]))
        {
            Kind = "arcade package";
            ArcadePackage.Extract(source, open, token);
            return;
        }
        var magic = new byte[4];
        if (head[..read] is [(byte)'P', (byte)'K', ..])
        {
            Kind = "zip";
            // Zip through .NET's own reader: SharpCompress's (0.50.4) ends some large deflated entries a few KB early.
            // Loose files first, then update packages by name (DATA.BIN, the base, before DATA00010.BIN and on): the
            // order a cabinet applies them in, so the newest copy of a file wins.
            using var zip = openZip(source);
            foreach (var entry in zip.Entries.OrderBy(entry => isPackage(entry.FullName, entry.Length))
                         .ThenBy(entry => isPackage(entry.FullName, entry.Length) ? entry.Name : "", StringComparer.OrdinalIgnoreCase))
                take(entry.FullName, entry.FullName.EndsWith('/'), entry.Length, entry.Open, magic, token);
            return;
        }
        using var archive = ArchiveFactory.OpenArchive(source);
        Kind = $"{archive.Type}{(archive.IsSolid ? ", solid" : "")}";
        if (!archive.IsSolid && archive.Type != SharpCompress.Common.ArchiveType.SevenZip)
        {
            foreach (var entry in archive.Entries)
                take(entry.Key, entry.IsDirectory, entry.Size, entry.OpenEntryStream, magic, token);
            return;
        }
        // Front to back, the only fast way through a solid 7z or rar.
        // ponytail: archive order, so packages inside a solid archive layer as stored; sort them like above if one ships so.
        using var reader = archive.ExtractAllEntries();
        while (reader.MoveToNextEntry())
            take(reader.Entry.Key, reader.Entry.IsDirectory, reader.Entry.Size, reader.OpenEntryStream, magic, token);
    }

    private void take(string? key, bool folder, long size, Func<Stream> read, byte[] magic, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _entries);
        if (folder || key is null)
            return;
        _current = Tuple.Create(key, match(key) is not null);
        if (match(key) is not null)
        {
            using var target = open(key, size);
            if (target is null)
                return;
            using var data = read();
            data.CopyTo(target);
        }
        else if (isPackage(key, size))
        {
            // An update package inside the archive: streamed, never written out whole.
            using var data = read();
            if (data.ReadAtLeast(magic, 4, throwOnEndOfStream: false) == 4 && ArcadePackage.IsPackage(magic))
                try
                {
                    ArcadePackage.Extract(new EntryStream(magic, data), open, token);
                }
                catch (Exception error) when (error is EndOfStreamException or InvalidDataException)
                {
                    throw new InvalidDataException($"{key}: {error.Message}", error);
                }
        }
    }

    private bool isPackage(string? key, long size) =>
        size > 1 << 20 && key is not null && match(key) is null
        && (key.EndsWith(".bin", StringComparison.OrdinalIgnoreCase) || key.EndsWith(".pkg", StringComparison.OrdinalIgnoreCase));

    // Where a file goes, or null when the game does not use it or it is already there whole.
    private Stream? open(string entry, long size)
    {
        if (match(entry) is not { } path)
            return null;
        _current = Tuple.Create(entry, true);
        var target = Path.Combine(root, path);
        // A file met again in this import (an update over the base) is always written; one only left by an earlier,
        // cut import is kept when its size matches.
        var first = _seen.Add(path);
        var here = Installed is null ? target : Path.Combine(Installed, path);
        if (first && new FileInfo(here) is { Exists: true } existing && (existing.Length == size || Kept?.Invoke(here, size) == true))
        {
            Landed?.Invoke(here);
            Interlocked.Increment(ref _files);
            return null;
        }
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        return new Landing(target, size, () =>
        {
            if (first)
                Interlocked.Increment(ref _files);
            Landed?.Invoke(target);
        });
    }

    // Writes beside the target and is moved in when closed with all of it written (a source that broke off midway
    // leaves it short: deleted).
    private sealed class Landing(string target, long size, Action done)
        : FileStream(target + ".import", FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16)
    {
        protected override void Dispose(bool disposing)
        {
            var complete = disposing && Length == size;
            base.Dispose(disposing);
            if (!disposing)
                return;
            if (complete)
            {
                File.Move(Name, target, overwrite: true);
                done();
            }
            else
                File.Delete(Name);
        }
    }

    // An archive entry, read with a prefix put back in front.
    private sealed class EntryStream(byte[] prefix, Stream rest) : Stream
    {
        private int _at;

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_at < prefix.Length)
            {
                var count = Math.Min(buffer.Length, prefix.Length - _at);
                prefix.AsSpan(_at, count).CopyTo(buffer);
                _at += count;
                return count;
            }
            return rest.Read(buffer);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                rest.Dispose();
            base.Dispose(disposing);
        }
    }
}
