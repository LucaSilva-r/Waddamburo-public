using System.Collections.Immutable;
using Waddamburo.Game.Sound;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Green.Sound;

/// <summary>
/// Entry and Song Select: the movies name bank cues by id (RequestSE(bank, cue)); drum feedback,
/// genre voices and the voice replay are the game's.
/// </summary>
public sealed class FrontendSounds(GreenSounds bank) : ISongSelectSoundController
{
    /// <summary>Entry's sound calls.</summary>
    public void RequestSound(LumenFrontendSoundRequest request)
    {
        switch (request.Kind)
        {
            case LumenFrontendSoundRequestKind.Effect:
                playBankCue(request.Arguments);
                break;
            case LumenFrontendSoundRequestKind.SystemEffect:
                playEntrySystemEffect(request.Arguments);
                break;
            case LumenFrontendSoundRequestKind.LoopVoice:
                bank.ReplayLatestVoice();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }
    }

    public void RequestSound(SongSelectSoundRequest request)
    {
        switch (request.Kind)
        {
            case SongSelectSoundRequestKind.Effect:
                playBankCue(request.Arguments);
                break;
            case SongSelectSoundRequestKind.LoopVoice:
                bank.ReplayLatestVoice();
                break;
            case SongSelectSoundRequestKind.SystemEffect:
                GreenSounds.TraceUnmapped(request.Kind.ToString(), request.Arguments);
                break;
            case SongSelectSoundRequestKind.PlayerEffect:
                playPlayerEffect(request.Arguments);
                break;
            case SongSelectSoundRequestKind.TonePreview:
                playTonePreview(request.Arguments);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(request));
        }
    }

    // The tone board's preview, by name: the game's nuSound2BankStr.bin gives ids 7-9 to SE_SELECT_NEIRO_000_004
    // (a later tone layout), but song_select's SoundDef means 000_005, whose cue n is tone n (SE_GAME_NEIRO_00n).
    // Later tones: the banks named after their five tones (005_009, 010_014, 015_019) hold a don and a ka cue per tone
    // (cues 2n, 2n + 1; the ka's header delays it 360 ms), played together.
    private static readonly string[] TonePreviewBanks = ["SE_SELECT_NEIRO_000_005_C", "SE_SELECT_NEIRO_000_005_L", "SE_SELECT_NEIRO_000_005_R"];

    private static (string Bank, int[] Cues) tonePreview(int tone) => tone <= 5 ? ("SE_SELECT_NEIRO_000_005", [tone])
        : ($"SE_SELECT_NEIRO_{tone / 5 * 5:000}_{tone / 5 * 5 + 4:000}", [tone % 5 * 2, tone % 5 * 2 + 1]);

    private void playTonePreview(ImmutableArray<LumenHostValue> arguments)
    {
        if (!GreenSounds.TryInteger(arguments, 0, out var bankId) || !GreenSounds.TryInteger(arguments, 1, out var tone)
            || bankId is < 7 or > 9 || tone < 0)
            return;
        foreach (var range in new[] { "000_005", "005_009", "010_014", "015_019" })
            foreach (var side in new[] { "_C", "_L", "_R" })
                bank.StopBank($"SE_SELECT_NEIRO_{range}{side}");
        // A drum sound: on the drum hit bus, as in play (its volume setting), not the menu bus.
        var (name, cues) = tonePreview(tone);
        foreach (var cue in cues)
            bank.Play(name + TonePreviewBanks[bankId - 7][^2..], cue, SoundBus.Drum);
    }

    public void PlayEntryVoice(int cue) => bank.Play("VO_ENTRY", cue);

    /// <summary>A cue the game plays itself (countdowns, the card band).</summary>
    public void PlayCue(string bankName, int cue) => bank.Play(bankName, cue);

    public void SelectCategoryVoice(string category, string? featureArt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        var cue = FeatureVoice(featureArt) ?? category switch
        {
            "Namco Original" => 0,
            "Pop" or "J-POP" => 1,
            "Game Music" => 2,
            "Classical" => 3,
            "Variety" => 4,
            "Anime" => 5,
            "Children and Folk" or "Kids" => 6,
            "Vocaloid" => 7,
            "How to Play" => 12, // the tutorial folder (traced session22)
            "Dan Dojo" => 11, // traced session30
            "Difficulty" => 59, // the by-difficulty folder (traced session36)
            "Favourites" => 9, // traced session38
            "Recently Played" => 10, // traced session38
            // Not in Green: the gap in the cue order (genres 0-7, then favourites 9, history 10) sits where
            // GenreResource.RECOMMEND does, just before FAVORITE; user-confirmed by ear.
            "Recommended" => 8,
            // The mode-switch folder (traced 65 in normal Song Select, 66 in Waiwai's).
            "To Waiwai" => 65,
            "To Normal" => 66,
            _ => -1,
        };
        if (cue < 0)
        {
            Console.WriteLine($"Category voice for \"{category}\" is unmapped.");
            StopVoice();
            return;
        }
        bank.Play("VO_SELECT", cue, SoundBus.Voice);
    }

    public void StopVoice() => bank.StopVoice();

    /// <summary>
    /// A Green feature folder's voice: VO_SELECT 13 + its featureboard index (listened to in the bank: アイドルマスター,
    /// art 5, is cue 18; 東方Project, 6, is 19). Other releases' art has no voice of Green's.
    /// ponytail: indices other than 5-6 follow the pattern unheard.
    /// </summary>
    public static int? FeatureVoice(string? featureArt) =>
        featureArt is { } art && art.StartsWith("S11100-1:", StringComparison.Ordinal)
            && int.TryParse(art.AsSpan("S11100-1:".Length), out var index) && index >= 0 ? 13 + index : null;

    public void StopVoice(int cue) => bank.StopVoice(cue);

    private void playBankCue(ImmutableArray<LumenHostValue> arguments)
    {
        if (!GreenSounds.TryInteger(arguments, 0, out var bankId) || !GreenSounds.TryInteger(arguments, 1, out var cueId)
            || cueId < 0 || !bank.TryGetBankName(bankId, out var bankName))
        {
            GreenSounds.TraceUnmapped("Effect", arguments);
            return;
        }
        bank.Play(bankName, cueId);
    }

    private void playPlayerEffect(ImmutableArray<LumenHostValue> arguments)
    {
        if (!GreenSounds.TryInteger(arguments, 0, out _) || !GreenSounds.TryInteger(arguments, 1, out var hitKind))
        {
            GreenSounds.TraceUnmapped("PlayerEffect", arguments);
            return;
        }
        int? cue = hitKind switch
        {
            0 => 0, // Don
            1 => 3, // Ka
            2 => 6, // Close-folder substitution
            12 => 12, // SE_ERROR: a board that can't be decided (traced session37)
            _ => null,
        };
        if (cue is { } value)
            bank.Play("SE_COM", value, SoundBus.Drum);
        else
            GreenSounds.TraceUnmapped("PlayerEffect", arguments);
    }

    private void playEntrySystemEffect(ImmutableArray<LumenHostValue> arguments)
    {
        if (!GreenSounds.TryInteger(arguments, 0, out var group) || !GreenSounds.TryInteger(arguments, 1, out var hitKind)
            || group is not (0 or 1))
        {
            GreenSounds.TraceUnmapped("SystemEffect", arguments);
            return;
        }
        var cue = EntryDrumCue(group, hitKind);
        if (cue is { } value)
            bank.Play("SE_COM", value, SoundBus.Drum);
        else
            GreenSounds.TraceUnmapped("SystemEffect", arguments);
    }

    // Entry uses the side-specific Don and Ka cues. Song Select uses the centred pair.
    public static int? EntryDrumCue(int side, int hitKind) => (side, hitKind) switch
    {
        (0, 0) => 1,
        (1, 0) => 2,
        (0, 1) => 4,
        (1, 1) => 5,
        _ => null,
    };
}
