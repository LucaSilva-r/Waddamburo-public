using System.Text.Json;
using System.Text.Json.Serialization;

namespace Waddamburo.Editor;

/// <summary>What the chart editor remembers between runs. The defaults are PeepoDrumKit's.</summary>
public sealed class ChartEditorSettings
{
    // The window
    public string? Layout { get; set; }
    public float Zoom { get; set; } = 1;
    public HashSet<string> Closed { get; set; } = ["Usage Guide", "Settings", "Templates", "Comments", "Text Editor", "Utilities"];
    public List<string> Recent { get; set; } = [];
    public bool RecentFullPath { get; set; } = true;
    /// <summary>By command: only those that are not the default.</summary>
    public Dictionary<string, List<string>> Keys { get; set; } = [];

    public List<ChartTemplate> Templates { get; set; } = [];

    // Charting
    public string Creator { get; set; } = "";
    public bool Follow { get; set; } = true;
    public bool Loop { get; set; }
    public bool StepAfterNote { get; set; }
    public bool GridFromBar { get; set; } = true;
    public List<int> Divisions { get; set; } = [.. ChartEditing.Divisions];
    public List<int> RoughDivisions { get; set; } = [.. ChartEditing.RoughDivisions];
    public List<int> FineDivisions { get; set; } = [.. ChartEditing.FineDivisions];
    public float SpeedStep { get; set; } = 10;
    public float SpeedStepRough { get; set; } = 25;
    public float SpeedStepFine { get; set; } = 5;
    public float BalloonHits { get; set; } = 16;
    public float RollHits { get; set; } = 8;
    public bool OnlyInspectorWhenSelected { get; set; } = true;
    public bool KeepOldSelected { get; set; } = true;
    public bool SelectInserted { get; set; } = true;
    public List<string> Patterns { get; set; } = [];
    public List<int[]> Ratios { get; set; } = [];
    public ChartScale Scale { get; set; }

    // The timeline
    public bool InvertWheel { get; set; }
    public float WheelDistance { get; set; } = 100;
    public float WheelDistanceFast { get; set; } = 250;
    public float WheelZoom { get; set; } = 1.2f;
    public float ScrollSpeed { get; set; } = 20;
    public bool SongTime { get; set; }
    public bool BranchLines { get; set; } = true;

    // The panels
    public bool ShowTranslations { get; set; }
    public bool ShowOtherHeaders { get; set; }
    public bool PrefixSubtitle { get; set; }
    public bool ShowScrollType { get; set; } = true;
    public bool ShowJudgeMove { get; set; } = true;
    public bool ShowSudden { get; set; } = true;
    public bool ShowDelay { get; set; } = true;
    public bool ShowForcedBranches { get; set; } = true;
    public bool ScrollByAngle { get; set; }

    // The preview
    public int MeasureNumbers { get; set; } = 1;
    public bool BarLinesBehind { get; set; } = true;
    public bool ShowComments { get; set; } = true;
    public int CommentSize { get; set; } = 28;

    // Sound
    public float Master { get; set; } = .75f;
    public float BalloonVolume { get; set; } = 1;
    public float MetronomeVolume { get; set; } = 1;

    public static string DefaultPath => Path.Combine(
        // Without Create a folder that is not there yet is "", and the file would land in the current one.
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create), "Waddamburo", "chart-editor.json");

    /// <summary>The settings of a file; the defaults when there is none or it cannot be read.</summary>
    public static ChartEditorSettings Load(string path)
    {
        try { return Read(File.ReadAllText(path)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            if (error is JsonException) Console.Error.WriteLine($"{path}: {error.Message}");
            return new();
        }
    }

    public static ChartEditorSettings Read(string json)
    {
        var read = JsonSerializer.Deserialize(json, ChartEditorJson.Default.ChartEditorSettings) ?? new();
        // Edited by hand it may say anything.
        read.Zoom = Math.Clamp(float.IsFinite(read.Zoom) ? read.Zoom : 1, .5f, 3);
        read.WheelZoom = Math.Clamp(float.IsFinite(read.WheelZoom) ? read.WheelZoom : 1.2f, 1.01f, 4);
        read.Ratios.RemoveAll(static ratio => ratio is not { Length: 2 });
        foreach (var (list, fallback) in new[] { (read.Divisions, ChartEditing.Divisions), (read.RoughDivisions, ChartEditing.RoughDivisions), (read.FineDivisions, ChartEditing.FineDivisions) })
        {
            list.RemoveAll(static division => division is < 1 or > 960);
            list.Sort();
            if (list.Count == 0) list.AddRange(fallback);
        }
        return read;
    }

    public string Write() => JsonSerializer.Serialize(this, ChartEditorJson.Default.ChartEditorSettings);

    public void AddRecent(string path)
    {
        Recent.Remove(path);
        Recent.Insert(0, path);
        if (Recent.Count > 30) Recent.RemoveRange(30, Recent.Count - 30);
    }
}

[JsonSerializable(typeof(ChartEditorSettings))]
[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
internal sealed partial class ChartEditorJson : JsonSerializerContext;
