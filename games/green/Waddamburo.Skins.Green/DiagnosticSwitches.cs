namespace Waddamburo.Skins.Green;

/// <summary>The diagnostic switches Green's skin reads (docs/development/diagnostics.md lists every project's).</summary>
internal static class DiagnosticSwitches
{
    /// <summary>WADDAMBURO_SCROLL_TRACE: 1: Song Select's scroll steps on the console.</summary>
    public static bool ScrollTrace => Environment.GetEnvironmentVariable("WADDAMBURO_SCROLL_TRACE") == "1";
}
