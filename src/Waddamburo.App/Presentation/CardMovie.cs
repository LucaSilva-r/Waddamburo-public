using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's card prompt movie (indicator/card, a cabinet's): drawn in place of the pairing pill. It reads card.* (the
/// pairing code, the player linking a card, a card just linked) and answers each card.revision with card.drawn.
/// </summary>
internal sealed class CardMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
    : SkinOverlayMovie(scene, compose, "card", "card.revision", "card.drawn", "card prompt")
{
    /// <summary>What shows now (CabinetPairing.Shown); hidden when nothing does.</summary>
    public void Show(string? code, int seconds, string? linking, string? linked)
    {
        Hidden = code is null && linking is null && linked is null;
        Changed($"{code}|{seconds}|{linking}|{linked}");
        static LumenHostValue text(string? value) => value is null ? LumenHostValue.Undefined : LumenHostValue.FromString(value);
        Player.Publish("card.code", text(code));
        Player.Publish("card.codeSeconds", code is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(seconds));
        Player.Publish("card.linking", text(linking));
        Player.Publish("card.linkSeconds", linking is null ? LumenHostValue.Undefined : LumenHostValue.FromNumber(seconds));
        Player.Publish("card.linked", text(linked));
    }
}
