using Waddamburo.Platform.Sdl;

namespace Waddamburo.App.Flow.Cabinet;

/// <summary>
/// A touch screen in arcade mode. Every screen is played on the virtual drum, never by pointing at things: the credit's
/// own flow moves the game. Beside the drum there is only what a cabinet has around its screen, in a row at the top
/// centre and only where it does something: the coin slot and the card reader (phones, which have no real ones). Nothing
/// shows until a touch (<see cref="TouchPresence"/>). The service menu has no button: a swipe down from the top opens it
/// everywhere (<see cref="TopSwipe"/>).
/// </summary>
internal static class CabinetTouch
{
    /// <param name="TakesCoins">A coin would count: credits are needed and a player can still join.</param>
    /// <param name="Card1">Player 1's saved card would be read now.</param>
    /// <param name="Card2">Player 2's saved card would be read now.</param>
    public readonly record struct State(bool TakesCoins, bool Card1, bool Card2);

    /// <summary>The buttons, left to right, centred on the stage.</summary>
    public static TouchKey[] Buttons(State state)
    {
        (SdlKeyboardKey Key, TouchIcon Icon)[] shown =
        [
            .. state.TakesCoins ? [(SdlKeyboardKey.F2, TouchIcon.Coin)] : Array.Empty<(SdlKeyboardKey, TouchIcon)>(),
            .. state.Card1 ? [(SdlKeyboardKey.CardP1, TouchIcon.Card1)] : Array.Empty<(SdlKeyboardKey, TouchIcon)>(),
            .. state.Card2 ? [(SdlKeyboardKey.CardP2, TouchIcon.Card2)] : Array.Empty<(SdlKeyboardKey, TouchIcon)>(),
        ];
        const float size = TouchDrum.BackSize * 720;
        return [.. shown.Select((button, index) => TouchKey.Round(button.Key, button.Icon, 640 + size * (index + 1 - shown.Length / 2f)))];
    }
}
