using System.Buffers.Binary;
using System.Text;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Tests;

public sealed class VgmstreamTests
{
    // vgmstream opens a file, duplicates the handle and closes the first: the second must go on, from where the first was.
    [Fact]
    public void ADuplicatedHandleOutlivesTheFirst()
    {
        var memory = new byte[256];
        var files = new VgmstreamFiles("/in.nus3bank", new MemoryStream(Encoding.ASCII.GetBytes("0123456789")), "/out.wav", new MemoryStream()) { Memory = () => memory };
        Encoding.ASCII.GetBytes("/in.nus3bank\0").CopyTo(memory, 100);
        BinaryPrimitives.WriteInt32LittleEndian(memory.AsSpan(0), 200); // one part of four bytes, at 200
        BinaryPrimitives.WriteInt32LittleEndian(memory.AsSpan(4), 4);
        var read = (Func<int, int, int, int, int>)files.Function("fd_read");
        var close = (Func<int, int>)files.Function("fd_close");

        var first = ((Func<int, int, int, int, int>)files.Function("syscall_openat"))(-100, 100, 0, 0);
        Assert.Equal(0, read(first, 0, 1, 16));
        var second = ((Func<int, int>)files.Function("syscall_dup"))(first);
        Assert.NotEqual(first, second);
        Assert.Equal(0, close(first));
        Assert.NotEqual(0, read(first, 0, 1, 16));
        Assert.Equal(0, read(second, 0, 1, 16));
        Assert.Equal("4567", Encoding.ASCII.GetString(memory, 200, 4));
        Assert.Equal(4, BinaryPrimitives.ReadInt32LittleEndian(memory.AsSpan(16)));
    }

    [Fact]
    public void AnyOtherFileIsNotThere()
    {
        var memory = Encoding.ASCII.GetBytes("/etc/passwd\0");
        var files = new VgmstreamFiles("/in.bin", Stream.Null, "/out.wav", Stream.Null) { Memory = () => memory };
        Assert.True(((Func<int, int, int, int, int>)files.Function("syscall_openat"))(-100, 0, 0, 0) < 0);
    }

    [Fact]
    public void AnotherZipIsRefusedWithAReason()
    {
        var path = Path.GetTempFileName();
        try
        {
            using (var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Update))
                zip.CreateEntry("vgmstream-cli.exe");
            Assert.Contains("vgmstream-cli.wasm", Assert.Throws<InvalidDataException>(() => VgmstreamModule.Load(path)).Message);
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The player's own zip cannot be here: WADDAMBURO_VGMSTREAM (the zip) and WADDAMBURO_VGMSTREAM_SOUND (a file it decodes)
    // run this one, and WADDAMBURO_VGMSTREAM_WAV (vgmstream's own output with -i -L) compares it.
    [Fact]
    public void ThePlayersVgmstreamDecodes()
    {
        if (Environment.GetEnvironmentVariable("WADDAMBURO_VGMSTREAM") is not { Length: > 0 } zip
            || Environment.GetEnvironmentVariable("WADDAMBURO_VGMSTREAM_SOUND") is not { Length: > 0 } sound)
            return;
        var module = VgmstreamModule.Load(zip);
        var wavs = Enumerable.Range(0, 4).Select(static _ => Path.GetTempFileName()).ToArray();
        try
        {
            Parallel.ForEach(wavs, wav => Assert.Null(module.Decode(sound, 0, wav)));
            var expected = File.ReadAllBytes(Environment.GetEnvironmentVariable("WADDAMBURO_VGMSTREAM_WAV") ?? wavs[0]);
            Assert.True(expected.Length > 44);
            foreach (var wav in wavs)
                Assert.True(expected.AsSpan().SequenceEqual(File.ReadAllBytes(wav)));
            Assert.NotNull(module.Decode(zip, 0, wavs[0])); // not a sound
            var last = 0d;
            Assert.Null(module.Decode(sound, 0, wavs[0], share => last = share));
            Assert.InRange(last, .5, 1);
            // How an import stops midway: what its progress throws comes out.
            Assert.Throws<OperationCanceledException>(() => module.Decode(sound, 0, wavs[0], static share =>
            {
                if (share > .3)
                    throw new OperationCanceledException();
            }));
        }
        finally
        {
            foreach (var wav in wavs)
                File.Delete(wav);
        }
    }
}
