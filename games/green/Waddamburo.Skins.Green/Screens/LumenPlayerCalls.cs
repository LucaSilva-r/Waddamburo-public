using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

internal static class LumenPlayerCalls
{
    /// <summary>The movie's ending is over: it sets a flag among its globals.</summary>
    public static bool IsEnd(LumenPlayer player) => player.ReadScriptValue("_global.isAllEnd") is true;

    public static void Call(LumenPlayer player, string name, params LumenHostValue[] arguments)
    {
        if (player.UsesProvider)
            return; // one of ours: it reads the provider, the game's calls are not for it
        if (!player.TryInvokeCallback(name, arguments))
            throw new InvalidDataException($"Movie is missing callback '{name}'.");
    }
}
