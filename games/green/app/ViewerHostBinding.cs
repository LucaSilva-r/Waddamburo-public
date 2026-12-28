using Waddamburo.Lumen.Runtime;

namespace Waddamburo.App.Frontends;

/// <summary>
/// The Lumen object for the movie viewer: a game's movie takes its in-game path, and what it calls is written to the
/// console. Nothing is played: in the game the screens' translators (games/green/skin) answer.
/// </summary>
internal sealed class ViewerHostBinding : ILumenHostBinding
{
    public static ViewerHostBinding Instance { get; } = new();

    // The viewer has no cabinet: a coin is always taken, so that input-driven movies can be tried.
    private static readonly string[] Granted = ["IsReady", "IsStartLumen", "EntryCoin"];
    private static readonly string[] Traced = ["RequestSE", "RequestSystemSE", "NotifyPlayLoopVO", "StopVoice", "SetNextScene"];

    private ViewerHostBinding()
    {
    }

    public void Install(LumenHostContext context)
    {
        context.RegisterExternalInterfaceCall(static call => traced("ExternalInterface.call", call));
        context.RegisterObject("Lumen", static lumen =>
        {
            foreach (var name in Granted)
                lumen.RegisterMethod(name, static _ => LumenHostValue.FromBoolean(true));
            lumen.RegisterMethod("IsFreePlay", static _ => LumenHostValue.FromBoolean(false));
            lumen.RegisterMethod("InitInfo", static _ => LumenHostValue.Undefined);
            foreach (var name in Traced)
                lumen.RegisterMethod(name, call => traced("Lumen." + name, call));
        });
    }

    private static LumenHostValue traced(string name, LumenHostCall call)
    {
        Console.WriteLine($"{name}({string.Join(", ", call.Arguments.Select(HostValueText.Format))})");
        return LumenHostValue.Undefined;
    }
}
