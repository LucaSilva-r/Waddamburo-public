using System.Buffers.Binary;
using System.Text;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// All that vgmstream's WebAssembly program can reach (<see cref="VgmstreamModule"/>): one file to read, one to write,
/// a clock and its messages. Its system calls, by the names Emscripten gives them, whatever runs the program.
/// </summary>
internal sealed class VgmstreamFiles(string inputName, Stream input, string outputName, Stream output)
{
    private const int NoSuchFile = 44, BadHandle = 8, NotATerminal = 59, NoSeek = 70, TooManyFiles = 33;

    /// <summary>The program's memory now (growing it moves it).</summary>
    public Func<Span<byte>> Memory { get; set; } = static () => [];

    /// <summary>Makes the memory at least this many bytes.</summary>
    public Func<long, bool> Grow { get; set; } = static _ => false;

    /// <summary>Told how far into the input it has read (0 to 1).</summary>
    public Action<double>? Progress { get; init; }

    /// <summary>What it printed.</summary>
    public string Said => _said.ToString();

    private readonly StringBuilder _said = new();
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();

    // One open file; duplicated handles share it, position included.
    private sealed class OpenFile(Stream stream)
    {
        public Stream Stream { get; } = stream;
        public long Position { get; set; }
    }

    private readonly OpenFile?[] _open = new OpenFile?[64]; // 0 to 2: the console

    public sealed class ExitException(int code) : Exception
    {
        public int Code { get; } = code;
    }

    public static bool Knows(string name) => new VgmstreamFiles("", Stream.Null, "", Stream.Null).find(name) is not null;

    /// <summary>The system call of a name, as a delegate of its own parameters.</summary>
    public Delegate Function(string name) => find(name) ?? throw new InvalidDataException($"vgmstream needs {name}.");

    private Delegate? find(string name) => name switch
    {
        "assert_fail" => new Action<int, int, int, int>((what, _, _, _) => throw new InvalidOperationException(text(what))),
        "abort_js" => new Action(static () => throw new InvalidOperationException("It stopped itself.")),
        "exit" or "proc_exit" => new Action<int>(static code => throw new ExitException(code)),
        "syscall_openat" => new Func<int, int, int, int, int>((_, path, _, _) => open(text(path))),
        "syscall_dup" => new Func<int, int>(handle => file(handle) is { } same ? add(same) : -BadHandle),
        "syscall_fcntl64" => new Func<int, int, int, int>(static (_, _, _) => 0),
        "syscall__newselect" => new Func<int, int, int, int, int, int>(static (_, _, _, _, _) => 0),
        "syscall_ioctl" => new Func<int, int, int, int>(static (_, _, _) => -NotATerminal),
        "fd_close" => new Func<int, int>(close),
        "fd_read" => new Func<int, int, int, int, int>(read),
        "fd_write" => new Func<int, int, int, int, int>(write),
        "fd_seek" => new Func<int, int, int, int, int, int>(seek),
        "fd_fdstat_get" => new Func<int, int, int>(status),
        "emscripten_memcpy_js" => new Action<int, int, int>((to, from, count) => Memory().Slice(from, count).CopyTo(Memory()[to..])),
        "emscripten_resize_heap" => new Func<int, int>(bytes => Grow((uint)bytes) ? 1 : 0),
        "emscripten_get_now" or "emscripten_date_now" => new Func<double>(() => _clock.Elapsed.TotalMilliseconds),
        "clock_time_get" => new Func<int, int, int, int, int>((_, _, _, to) => { put(to, _clock.Elapsed.Ticks * 100L); return 0; }),
        "gmtime_js" or "localtime_js" => new Action<int, int, int>(static (_, _, _) => { }),
        "tzset_js" => new Action<int, int, int, int>(static (_, _, _, _) => { }),
        "environ_get" => new Func<int, int, int>(static (_, _) => 0),
        "environ_sizes_get" => new Func<int, int, int>((count, size) => { put(count, 0); put(size, 0); return 0; }),
        _ => null,
    };

    private OpenFile? file(int handle) => handle >= 3 && handle < _open.Length ? _open[handle] : null;

    private int add(OpenFile opened)
    {
        var free = Array.IndexOf(_open, null, 3);
        if (free < 0)
            return -TooManyFiles;
        _open[free] = opened;
        return free;
    }

    private int open(string path) => path == inputName ? add(new OpenFile(input)) : path == outputName ? add(new OpenFile(output)) : -NoSuchFile;

    private int close(int handle)
    {
        if (file(handle) is null)
            return BadHandle;
        _open[handle] = null;
        return 0;
    }

    private int read(int handle, int vectors, int count, int done)
    {
        if (file(handle) is not { } opened)
            return BadHandle;
        var total = 0;
        for (var index = 0; index < count; index++)
        {
            var target = vector(vectors, index);
            opened.Stream.Position = opened.Position;
            var got = opened.Stream.ReadAtLeast(target, target.Length, throwOnEndOfStream: false);
            opened.Position += got;
            total += got;
            if (got < target.Length)
                break;
        }
        if (opened.Stream == input && input.Length > 0)
            Progress?.Invoke((double)opened.Position / input.Length);
        put(done, total);
        return 0;
    }

    private int write(int handle, int vectors, int count, int done)
    {
        var opened = file(handle);
        if (opened is null && handle is not (1 or 2))
            return BadHandle;
        var total = 0;
        for (var index = 0; index < count; index++)
        {
            var source = vector(vectors, index);
            if (opened is null)
                _said.Append(Encoding.UTF8.GetString(source));
            else
            {
                opened.Stream.Position = opened.Position;
                opened.Stream.Write(source);
                opened.Position += source.Length;
            }
            total += source.Length;
        }
        put(done, total);
        return 0;
    }

    private int seek(int handle, int low, int high, int from, int result)
    {
        if (file(handle) is not { } opened)
            return NoSeek;
        var position = ((long)high << 32 | (uint)low) + from switch { 1 => opened.Position, 2 => opened.Stream.Length, _ => 0 };
        if (position < 0)
            return 28; // EINVAL
        opened.Position = position;
        put(result, position);
        return 0;
    }

    private int status(int handle, int to)
    {
        var target = Memory().Slice(to, 24);
        target.Clear();
        target[0] = (byte)(file(handle) is null ? 2 : 4); // a console, a file
        return 0;
    }

    private Span<byte> vector(int vectors, int index)
    {
        var memory = Memory();
        var entry = memory.Slice(vectors + index * 8, 8);
        return memory.Slice(BinaryPrimitives.ReadInt32LittleEndian(entry), BinaryPrimitives.ReadInt32LittleEndian(entry[4..]));
    }

    private string text(int address)
    {
        var from = Memory()[address..];
        return Encoding.UTF8.GetString(from[..Math.Max(0, from.IndexOf((byte)0))]);
    }

    private void put(int address, int value) => BinaryPrimitives.WriteInt32LittleEndian(Memory()[address..], value);

    private void put(int address, long value) => BinaryPrimitives.WriteInt64LittleEndian(Memory()[address..], value);
}
