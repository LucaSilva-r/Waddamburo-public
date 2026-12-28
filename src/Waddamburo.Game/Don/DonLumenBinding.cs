using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.Don;

/// <summary>Connects the authored Don fill markers in a Lumen movie to native render targets.</summary>
public static class DonLumenBinding
{
    public static readonly LumenNativeSurfacePlacement Placement =
        LumenNativeSurfacePlacement.Centered(600, 600) with { UniformScale = true };

    /// <param name="player">The movie receiving the native fill markers.</param>
    /// <param name="presentation">The Don presentation supplying render targets.</param>
    /// <param name="layout">The view to use when resetting the presentation.</param>
    /// <param name="reset">False binds the markers without resetting the view and motions (a movie
    /// joining a scene whose Dons are already playing).</param>
    public static void Attach(
        LumenPlayer player,
        IDonPresentationController presentation,
        DonPresentationLayout layout = DonPresentationLayout.Standard,
        bool reset = true)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(presentation);
        if (reset)
            presentation.Reset(layout);
        player.SetNativeFill("don1pM", presentation.GetSurface(0), Placement);
        player.SetNativeFill("don2pM", presentation.GetSurface(1), Placement);
    }
}
