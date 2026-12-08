using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Flow;

/// <summary>A skin's script locked the game (<see cref="LumenScriptWatchdog"/>): the error screen names where.</summary>
internal sealed class SkinLockedException(string skin, LumenScriptWatchdog.Hang hang)
    : Exception($"The skin \"{skin}\" stopped responding in {hang.Movie}: {hang.Calls} ran {hang.Instructions:N0} instructions.")
{
    public string Skin { get; } = skin;
    public LumenScriptWatchdog.Hang Hang { get; } = hang;
}
