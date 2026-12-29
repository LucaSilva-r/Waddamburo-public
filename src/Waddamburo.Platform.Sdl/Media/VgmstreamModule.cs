using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using WebAssembly;
using WebAssembly.Runtime;

namespace Waddamburo.Platform.Sdl.Media;

/// <summary>
/// The player's own vgmstream (<c>vgmstream-wasm.zip</c>, an official release) run inside the game: its command
/// line program, with the files it opens and writes given by <see cref="VgmstreamFiles"/>. It can reach nothing else.
/// The names of its functions are shortened differently in each release; the script beside it in the zip says which is
/// which (it is only read for that, never run).
/// </summary>
public sealed partial class VgmstreamModule
{
    /// <summary>Whether this build can run it: it is compiled to .NET code at run time, which NativeAOT (iOS, Switch) cannot.</summary>
    // ponytail: an interpreter behind run() brings those in (measured: wasm3 is 3 times as fast as a C# one).
    public static bool Supported => RuntimeFeature.IsDynamicCodeSupported;

    private readonly InstanceCreator<Exports> _create;
    private readonly IReadOnlyDictionary<string, string> _imports; // shortened name -> its own

    private VgmstreamModule(InstanceCreator<Exports> create, IReadOnlyDictionary<string, string> imports) =>
        (_create, _imports) = (create, imports);

    /// <summary>Reads the zip, or a folder it was unpacked to.</summary>
    /// <exception cref="InvalidDataException">It is not vgmstream's WebAssembly release, or one this cannot run.</exception>
    public static VgmstreamModule Load(string path)
    {
        if (!Supported)
            throw new PlatformNotSupportedException("This build cannot run vgmstream's WebAssembly release.");
        byte[] program;
        string script;
        if (Directory.Exists(path))
        {
            program = File.ReadAllBytes(Path.Combine(path, ProgramName));
            script = File.ReadAllText(Path.Combine(path, ScriptName));
        }
        else
        {
            using var zip = ZipFile.OpenRead(path);
            program = read(zip, ProgramName);
            script = Encoding.UTF8.GetString(read(zip, ScriptName));
        }
        var imports = ImportTable().Match(script) is { Success: true } table
            ? table.Groups[1].Value.Split(',').Select(static pair => pair.Split(':')).Where(static pair => pair.Length == 2)
                .ToDictionary(static pair => pair[0].Trim(), static pair => pair[1].Trim('_', ' '))
            : throw unreadable("its script names no imports");
        try
        {
            using var stream = new MemoryStream(program);
            var module = Module.ReadFromBinary(stream);
            foreach (var (own, pattern) in (ReadOnlySpan<(string, string)>)[
                (nameof(Exports.memory), "wasmMemory"), (nameof(Exports.construct), "___wasm_call_ctors"),
                (nameof(Exports.main), "_main=Module\\[\"_main\"\\]"), (nameof(Exports.allocate), "__emscripten_stack_alloc")])
            {
                var name = Regex.Match(script, pattern + "=wasmExports\\[\"(\\w+)\"\\]");
                (module.Exports.FirstOrDefault(export => export.Name == name.Groups[1].Value)
                    ?? throw unreadable($"it has no {own}")).Name = own;
            }
            foreach (var import in module.Imports)
                if (!imports.TryGetValue(import.Field, out var name) || !VgmstreamFiles.Knows(name))
                    throw unreadable($"it needs {name ?? import.Field}");
            return new VgmstreamModule(compile(module), imports);
        }
        catch (Exception exception) when (exception is ModuleLoadException or CompilerException)
        {
            throw new InvalidDataException($"vgmstream could not be read: {exception.Message}", exception);
        }

        static byte[] read(ZipArchive zip, string name)
        {
            using var entry = (zip.Entries.FirstOrDefault(entry => entry.Name == name) ?? throw unreadable($"no {name} in it")).Open();
            using var bytes = new MemoryStream();
            entry.CopyTo(bytes);
            return bytes.ToArray();
        }

        static InvalidDataException unreadable(string why) => new($"This is not a vgmstream-wasm.zip the game can run: {why}.");
    }

    public const string ProgramName = "vgmstream-cli.wasm", ScriptName = "vgmstream-cli.js";

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Exports))]
    private static InstanceCreator<Exports> compile(Module module)
    {
        using var renamed = new MemoryStream();
        module.WriteToBinary(renamed);
        renamed.Position = 0;
        return Compile.FromBinary<Exports>(renamed, new CompilerConfiguration
        {
            // Codecs with more parameters than Func and Action have.
            GetDelegateForType = static (parameters, returns) => parameters <= 16
                ? CompilerConfiguration.GetStandardDelegateForType(parameters, returns)
                : manyParameters(parameters, returns),
        });
    }

    private static Type? manyParameters(int parameters, int returns) =>
        ManyParameters.FirstOrDefault(type => type.GetGenericArguments().Length == parameters + returns && type.Name.StartsWith(returns == 0 ? "Action" : "Func", StringComparison.Ordinal));

    /// <summary>
    /// Decodes one sound of a file (<paramref name="subsong"/> from one; zero: its first) to a WAV with its loop points.
    /// Null when done, else what vgmstream said. Runs on any thread, several at once.
    /// <paramref name="progress"/> is told how far into the file it is (0 to 1).
    /// </summary>
    public string? Decode(string source, uint subsong, string wav, Action<double>? progress = null)
    {
        using var input = File.OpenRead(source);
        using var output = new FileStream(wav, FileMode.Create, FileAccess.ReadWrite);
        var files = new VgmstreamFiles("/in" + Path.GetExtension(source), input, "/out.wav", output) { Progress = progress };
        List<string> arguments = ["vgmstream-cli", "-i", "-L", "-o", "/out.wav"];
        if (subsong != 0)
            arguments.AddRange(["-s", subsong.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        arguments.Add("/in" + Path.GetExtension(source));
        try
        {
            var code = run(files, arguments);
            return code == 0 && output.Length > 0 ? null : files.Said.Trim() is { Length: > 0 } said ? said : $"it ended with {code}";
        }
        catch (Exception exception) when (exception is RuntimeException or InvalidOperationException or ArgumentOutOfRangeException or OverflowException)
        {
            return $"{files.Said.Trim()} {exception.Message}".Trim(); // a broken file: it stopped inside
        }
    }

    private unsafe int run(VgmstreamFiles files, List<string> arguments)
    {
        UnmanagedMemory memory = null!;
        files.Memory = () => new Span<byte>((void*)memory.Start, checked((int)memory.Size));
        files.Grow = bytes =>
        {
            var pages = (uint)((bytes + 0xffffL) >> 16);
            return pages <= memory.Current || memory.Grow(pages - memory.Current) != uint.MaxValue;
        };
        var imports = new ImportDictionary();
        foreach (var (shortened, name) in _imports)
            imports.Add("a", shortened, new FunctionImport(files.Function(name)));
        using var instance = _create(imports);
        var program = instance.Exports;
        memory = program.memory;
        program.construct();
        var addresses = arguments.Select(argument => push(Encoding.UTF8.GetBytes(argument + "\0"))).Append(0).ToArray();
        try
        {
            return program.main(arguments.Count, push(MemoryMarshal.AsBytes<int>(addresses)));
        }
        catch (VgmstreamFiles.ExitException exit)
        {
            return exit.Code;
        }

        int push(ReadOnlySpan<byte> bytes)
        {
            var address = program.allocate((bytes.Length + 15) & ~15);
            bytes.CopyTo(files.Memory()[address..]);
            return address;
        }
    }

    [GeneratedRegex(@"wasmImports=\{([^}]*)\}")]
    private static partial Regex ImportTable();

    /// <summary>What the program exports, by the names <see cref="Load"/> gives them.</summary>
    [SuppressMessage("Style", "IDE1006:Naming Styles", Justification = "The names of the program's exports.")]
    public abstract class Exports
    {
        public abstract UnmanagedMemory memory { get; }
        public abstract void construct();
        public abstract int main(int count, int arguments);
        public abstract int allocate(int bytes);
    }
}
