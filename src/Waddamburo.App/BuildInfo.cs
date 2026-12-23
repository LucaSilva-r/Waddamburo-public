using System.Reflection;

namespace Waddamburo.App;

/// <summary>What build this is.</summary>
internal static class BuildInfo
{
    /// <summary>The full version (X.Y.Z, or 0.0.0-dev+commit), as logs name it.</summary>
    public static string Version { get; } = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion ?? "unknown";

    /// <summary>"Waddamburo vX.Y.Z", without the commit: the mark on a game's screens.</summary>
    public static string Mark { get; } = "Waddamburo v" + Version.Split('+')[0];

    /// <summary>An untagged development build (version 0.0.0-dev+commit): its developer options show.</summary>
    public static bool Dev { get; } = typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion.Contains("-dev", StringComparison.Ordinal) == true;

    /// <summary>A nightly (version X.Y.Z-nightly): its own files beside the stable build's (<see cref="Cli.GameDataLayout"/>).</summary>
    public static bool Nightly { get; } = (typeof(BuildInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion ?? "").Split('+')[0].EndsWith("-nightly", StringComparison.Ordinal);
}
