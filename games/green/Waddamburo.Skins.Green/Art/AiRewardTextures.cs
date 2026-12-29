using Waddamburo.Lumen.Rendering;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.Skins.Green.Art;

/// <summary>
/// AI battle's reward names (nutdata aibattle/reward/totalwins: get/ and next/image.nut, one texture per ghostinfo.xml
/// winningparam subid; subid N is the reward at <c>AiBattleRanks.RewardWins[N - 1]</c> wins). The reward screen shows the
/// reward got and the next one (dummy_get_reward_name, dummy_next_reward_name), remind the next (dummy_reward_name).
/// </summary>
public sealed class AiRewardTextures(NutData nutData)
{
    private const string Folder = "S11100-1/aibattle/reward/totalwins/";
    private const string Prefix = "ai-reward:";

    /// <summary>The reward got at <paramref name="subid"/>.</summary>
    public static LumenNativeSurfaceKey Got(int subid) => new($"{Prefix}get:{subid}");

    /// <summary>The next reward, <paramref name="subid"/>.</summary>
    public static LumenNativeSurfaceKey Next(int subid) => new($"{Prefix}next:{subid}");

    public RenderTextureId? Resolve(LumenNativeSurfaceKey key)
    {
        if (!key.Value.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        var parts = key.Value[Prefix.Length..].Split(':');
        return parts is [var kind and ("get" or "next"), var index] && int.TryParse(index, out var subid)
            ? nutData.Texture($"{Folder}{kind}/image.nut", subid)
            : null;
    }
}
