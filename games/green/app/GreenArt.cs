using Waddamburo.App.Presentation;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;
using Waddamburo.Skins.Green.Art;

namespace Waddamburo.App.Frontends;

/// <summary>
/// Green's art from its NUT archives: drum tones, costume icons, dan challenge plates, the boot's music credits, Waiwai's
/// results art. The hosts name a fill by its key (<c>DanChallengeArt.Key</c>, <c>CopyrightArt.Key</c>...); each part
/// decodes its texture the first time it is asked.
/// </summary>
internal sealed class GreenArt : IGameArt
{
    private readonly Lazy<ToneArt> _tones;
    private readonly Lazy<CostumeIconTextures> _costumeIcons;
    private readonly Lazy<DanChallengeArt> _dan;
    private readonly Lazy<CopyrightArt> _copyright;
    private readonly Lazy<FeatureBoardArt> _featureBoards;
    private readonly Lazy<SeasonArt> _seasons;
    private readonly Lazy<WaiwaiResultTextures> _waiwaiResults;
    private readonly Lazy<AiRewardTextures> _aiRewards;

    public GreenArt(SdlApplication application, string fontPath, string dataRoot)
    {
        var nut = new NutData(texture => SceneTextures.UploadOne(application, texture), dataRoot);
        _tones = new(() => new ToneArt(nut));
        _costumeIcons = new(() => new CostumeIconTextures(application, nut, dataRoot));
        _dan = new(() => new DanChallengeArt(nut, application, fontPath));
        _copyright = new(() => new CopyrightArt(nut));
        _featureBoards = new(() => new FeatureBoardArt(nut));
        _seasons = new(() => new SeasonArt(nut));
        _waiwaiResults = new(() => new WaiwaiResultTextures(nut));
        _aiRewards = new(() => new AiRewardTextures(nut));
    }

    public RenderTextureId? Resolve(LumenNativeSurfaceKey surface) =>
        _dan.Value.Resolve(surface) ?? _seasons.Value.Resolve(surface) ?? _copyright.Value.Resolve(surface)
        ?? _featureBoards.Value.Resolve(surface) ?? _costumeIcons.Value.Resolve(surface) ?? _waiwaiResults.Value.Resolve(surface)
        ?? _aiRewards.Value.Resolve(surface) ?? _tones.Value.Resolve(surface);

    // Costume icons: bilinear drawing rounded their corners (reported by the user).
    public bool IsPixelArt(LumenNativeSurfaceKey surface) => CostumeIconTextures.IsIcon(surface);

    public int CostumeCount(int type) => _costumeIcons.Value.Count(type);

    public LumenNativeSurfaceKey CostumePicture(int type, int id) => CostumeIconTextures.Centred(type, id);

    public int CopyrightPages => _copyright.Value.Pages;

    public bool HasFeatureBoard(string art) => _featureBoards.Value.Has(art);
}
