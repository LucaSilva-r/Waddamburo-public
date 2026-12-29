using Waddamburo.Lumen.Rendering;
using Waddamburo.Game.Don;

namespace Waddamburo.Game.Tests;

internal sealed class SyntheticDonPresentation : IDonPresentationController
{
    public List<DonMotionRequest> Requests { get; } = [];

    public List<DonPresentationLayout> ResetLayouts { get; } = [];

    public void Reset(DonPresentationLayout layout) => ResetLayouts.Add(layout);

    public LumenNativeSurfaceKey GetSurface(int playerIndex) => new($"don:{playerIndex}");

    public void SetMotion(DonMotionRequest request) => Requests.Add(request);

    public List<(int Side, DonCostume Costume)> Costumes { get; } = [];

    public List<(int Side, int Puchi)> Accessories { get; } = [];

    public void SetCostume(int playerIndex, DonCostume costume) => Costumes.Add((playerIndex, costume));

    public void SetAccessory(int playerIndex, int puchi) => Accessories.Add((playerIndex, puchi));
}
