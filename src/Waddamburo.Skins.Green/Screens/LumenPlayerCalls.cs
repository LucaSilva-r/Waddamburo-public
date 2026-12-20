using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green;

internal static class LumenPlayerCalls
{
    public static void Call(LumenPlayer player, string name, params LumenHostValue[] arguments)
    {
        if (player.UsesProvider)
            return; // one of ours: it reads the provider, the game's calls are not for it
        if (!player.TryInvokeCallback(name, arguments))
            throw new InvalidDataException($"Movie is missing callback '{name}'.");
    }
}
