using Waddamburo.Formats.Audio;
using Waddamburo.Game.Sound;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// Nijiiro's sounds (Data/x64/sound/*.nus3bank) for the engine's sound names: drums (se_neiro_NN), the enso's
/// balloon / kusudama / banner cues (se_enso), Don-chan's combo, roll and full-combo voices (voice_enso), menu drums
/// and card / coin cues. Each tone carries its authored gain, pan, pitch and delay. A name Nijiiro has no sound for falls
/// back to <paramref name="fallback"/>.
/// </summary>
public sealed class NijiiroSoundSet(string soundRoot, ISoundSet fallback) : ISoundSet
{
    private readonly Dictionary<string, Nus3BankIndex?> _banks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<(string Bank, string Tone), SoundSource?> _tones = [];

    /// <summary>The 20 drum sounds (se_neiro_00..19).</summary>
    // ponytail: numbered, not named (the names are in the wordlist; add them with an options screen that shows them).
    public IReadOnlyList<string> Tones { get; } = [.. Enumerable.Range(0, 20).Select(static n => $"音色 {n}")];

    /// <summary>A bank's tone by name, with its authored settings; null when the bank or the tone is missing.</summary>
    public SoundSource? Tone(string bank, string tone)
    {
        if (_tones.TryGetValue((bank, tone), out var source))
            return source;
        if (!_banks.TryGetValue(bank, out var index))
        {
            var path = Path.Combine(soundRoot, bank + ".nus3bank");
            try { index = File.Exists(path) ? Nus3BankIndex.Load(path) : null; }
            catch (Exception exception) when (exception is IOException or InvalidDataException) { index = null; }
            _banks[bank] = index;
        }
        source = index is not null && index.TryGetTone(tone, out var found)
            ? new SoundSource(Path.Combine(soundRoot, bank + ".nus3bank"), checked((int)found.Subsong), $"{bank}/{tone}")
            {
                Settings = () => new(found.Gain, found.PanDegrees, (int)MathF.Round(found.PitchCents), found.Delay),
            }
            : null;
        _tones[(bank, tone)] = source;
        return source;
    }

    public IReadOnlyList<SoundCue> Describe(SoundRequest request)
    {
        // Tones end _c for one player (centred), _l / _r for the left and right drum of two.
        var side = request.Side switch { 0 => "l", 1 => "r", _ => "c" };
        SoundCue[] cues = request.Name switch
        {
            "drum.don" or "drum.ka" => cue($"se_neiro_{Math.Clamp(request.Tone, 0, 19):00}_v12a",
                $"{(request.Name == "drum.don" ? "don" : "katsu")}_{side}", SoundBus.Drum),
            "ui.don" => cue("se_common_v12a", $"don_{side}", SoundBus.Drum),
            "ui.ka" => cue("se_common_v12a", $"katsu_{side}", SoundBus.Drum),
            "ui.cancel" => cue("se_common_v12a", $"primal_cancel_{side}", SoundBus.Drum),
            "ui.error" => cue("se_common_v12a", $"beep_{side}"),
            // Our scripts name the game's own: bank/tone.
            var name when name.Split('/') is [var bank, var tone] =>
                cue(bank, tone, bank.StartsWith("voice_", StringComparison.Ordinal) ? SoundBus.Voice : SoundBus.Menu),
            "roll.voice" => cue("voice_enso_v12a", $"renda_{side}", SoundBus.Voice),
            "balloon.popped" => cue("se_enso_v12a", $"balloon_success_{side}"),
            "kusudama.popped" => cue("se_enso_v12a", "kusudama_success"),
            "kusudama.failed" => cue("se_enso_v12a", "kusudama_failure"),
            "combo.voice" => cue("voice_enso_v12a", $"combo_{request.Variant:0000}_{side}", SoundBus.Voice),
            "banner.fail" => cue("se_enso_v12a", $"notclear_{side}"),
            "banner.clear" => cue("se_enso_v12a", $"clear_{side}"),
            // Variant 1: every note Great (donderful). The left drum's voice is Don's, the right one's Katsu's.
            "banner.fullCombo" => request.Variant == 1
                ? [.. cue("se_enso_v12a", $"dondafullcombo_{side}"), .. cue("voice_enso_v12a", $"dondafullcombo_{side}", SoundBus.Voice)]
                : [.. cue("se_enso_v12a", $"fullcombo_{side}"), .. cue("voice_enso_v12a", $"fullcombo_{side}", SoundBus.Voice)],
            // The lane's doors at each course song (dani_enso_between): they close as its "start" plays, and part on
            // frame 205, 200 frames later.
            "dan.songDoors" => [.. cue("se_daniplay_v12e", "fusuma_close"), .. later(cue("se_daniplay_v12e", "fusuma_open"), TimeSpan.FromSeconds(200 / 60d))],
            // AI battle's own banks, by tone.
            ['a', 'i', '.', 's', 'e', '.', .. var tone] => cue("se_aienso_v12g", tone),
            "ai.voice.fullcombo_c" or "ai.voice.dondafullcombo_c" => cue("voice_enso_v12a", request.Name["ai.voice.".Length..], SoundBus.Voice),
            ['a', 'i', '.', 'v', 'o', 'i', 'c', 'e', '.', .. var line] => take("voice_aienso_v12g", line),
            // The results screen (Nijiiro's Lua) has its own sounds.
            "song.finished" or "music.result" => [],
            "player.refused" => cue("se_common_v12a", "card_error"),
            "coin.insert" or "coin.service" => cue("se_system", "credits_add", SoundBus.Coin),
            _ => [.. fallback.Describe(request)],
        };
        return cues;
    }

    // A line with several takes (ready_1..3): any of them.
    // ponytail: at random; how the game picks is untraced.
    private SoundCue[] take(string bank, string line)
    {
        string[] takes = [.. new[] { line, line + "_1", line + "_2", line + "_3" }.Where(name => Tone(bank, name) is not null)];
        return takes.Length == 0 ? [] : cue(bank, takes[Random.Shared.Next(takes.Length)], SoundBus.Voice);
    }

    private static SoundCue[] later(SoundCue[] cues, TimeSpan delay) => [.. cues.Select(cue => cue with
    {
        Source = new SoundSource(cue.Source.Path, cue.Source.Stream, cue.Source.Label)
        {
            Variant = "later",
            Settings = () =>
            {
                var settings = cue.Source.Settings?.Invoke() ?? new();
                return settings with { Delay = settings.Delay + delay };
            },
        },
    })];

    private SoundCue[] cue(string bank, string tone, SoundBus bus = SoundBus.Menu) =>
        Tone(bank, tone) is { } source ? [new(source, bus)] : [];
}
