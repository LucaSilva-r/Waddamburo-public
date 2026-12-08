using System.Diagnostics;
using System.Reflection;

namespace Waddamburo.Editor;

/// <summary>The preview process belongs to one open skin and exits when its editor closes.</summary>
public sealed class GameChild(string data, string skin, int port) : IDisposable
{
    private Process? _process;
    private readonly Queue<string> _lines = new();
    public bool Muted { get; set; } = true;
    public bool Running => _process is { HasExited: false };
    public int? ExitCode => _process is { HasExited: true } process ? process.ExitCode : null;
    public string Log { get { lock (_lines) return string.Join(Environment.NewLine, _lines); } }

    public static ProcessStartInfo Command(params string[] arguments)
    {
        var executable = Environment.GetEnvironmentVariable("APPIMAGE") ?? Environment.ProcessPath ?? throw new InvalidOperationException("Cannot locate the running application.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
#pragma warning disable IL3000 // under `dotnet` (a development run, never single-file)
            start.ArgumentList.Add(Assembly.GetEntryAssembly()!.Location);
#pragma warning restore IL3000
        foreach (var arg in arguments) start.ArgumentList.Add(arg);
        return start;
    }

    public static string[] Arguments(string data, string skin, int port, bool muted) =>
        [$"--game-data={data}", $"--skin-dev={skin}", $"--attach={port}", "--no-crash-screen", .. muted ? new[] { "--skin-muted" } : Array.Empty<string>()];

    public void Start()
    {
        if (Running) return;
        Stop();
        var start = Command(Arguments(data, skin, port, Muted));
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        var process = _process = new Process { StartInfo = start };
        void line(object sender, DataReceivedEventArgs e)
        {
            if (e.Data is null) return;
            lock (_lines)
            {
                if (_lines.Count == 50) _lines.Dequeue();
                _lines.Enqueue(e.Data);
            }
        }
        lock (_lines) _lines.Clear();
        process.OutputDataReceived += line;
        process.ErrorDataReceived += line;
        try
        {
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();
        }
        catch { process.Dispose(); _process = null; throw; }
    }

    public void Stop()
    {
        if (_process is not { } process) return;
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (process.HasExited) { }
        process.WaitForExit();
        process.Dispose();
        _process = null;
    }

    public void Restart() { Stop(); Start(); }
    public void Dispose() => Stop();
}
