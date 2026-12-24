using Waddamburo.Game.Gameplay;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Skins.Nijiiro;

/// <summary>
/// AI battle's own movies, told from <see cref="AiBattleProgress"/>: the panel where the Dons push each other
/// (ai_enso_panel), the section timer, the score board, the section icons and the battle's result.
/// </summary>
// ponytail: labels and their places are the movies' own, the lengths between them untraced.
internal sealed class NijiiroAiBattleMovies
{
    // The Dons' walk-in (don_ready .. don_0) and a section's win or lose show (mc_win_section's length).
    private const int ReadyFrames = 60, SectionFrames = 184;
    // The result's entrance (win_mc from "start" to "end", lose_mc to "loop"), and the staying "lose", which hides at its end.
    private const int WinInFrames = 150, LoseInFrames = 120, LoseFrames = 400;
    private readonly LumenPlayer? _panel, _icons, _timer, _result, _board;
    private readonly IReadOnlyDictionary<string, string>? _words;
    private readonly AiBattleProgress _battle;
    private readonly bool _english;
    private readonly int[,] _digits = new int[2, 4];
    private int _shownNeedle = -1, _section = 1;
    private TimeSpan _busyUntil = TimeSpan.MinValue, _bannerAt = TimeSpan.MaxValue;
    private string _banner = "";

    public NijiiroAiBattleMovies(AiBattleProgress battle, LumenGameSceneInstance scene, IReadOnlyDictionary<string, string>? words, bool english, Action<string> play)
    {
        LumenPlayer? movie(string role)
        {
            for (var index = 0; index < scene.Layers.Length; index++)
                if (GameplaySceneComposition.Role(scene.Layers[index].Definition.MovieId) == role)
                    return scene.Player.Layers[index].Player;
            return null;
        }
        (_battle, _words) = (battle, words);
        (_panel, _icons, _timer, _result, _board) = (movie("ai_hit_effect"), movie("section_win_icon"), movie("time"), movie("battle_result"), movie("score_board"));
        if (_result is not null) _result.Hidden = true;
        _icons?.SetInstanceHidden("Main_collabo", true);
        _english = english;
        NijiiroGameplaySkin.Localize(_board, english);
        attacking(null);
        battle.Initialized += sections =>
        {
            _icons?.TryGotoLabel("mc_main/result_mc", $"section_num_{sections}", play: false);
            _icons?.Advance(LumenInputSnapshot.Empty);
            icon(1, "now_in");
            showSection();
            for (var side = 0; side < 2; side++)
                counts(side, (0, 0, 0, 0));
        };
        battle.Started += () =>
        {
            both("don_ready", "don_ready", play: true);
            _panel?.TryGotoLabel("mc_main/mc_enso_effect", "ready_effect", play: true);
            _busyUntil = after(ReadyFrames);
            play("ai.se.ready");
            play("ai.voice.ready");
        };
        battle.Ticked += tick;
        battle.ProgressChanged += percent => _timer?.TryGotoLabel("progressbar_mc", $"num_{percent / 2}", play: false);
        battle.CountsChanged += counts;
        battle.SectionEnded += (won, last) =>
        {
            var needle = Math.Clamp(battle.Needle + AiBattleProgress.MaxNeedle, won ? 9 : 0, won ? 18 : 8);
            scenery(won ? "win_section" : "lose_section", won ? "win_ku_bg" : "lose_ku_bg");
            _panel?.TryGotoLabel(won ? "mc_main/mc_win_section" : "mc_main/mc_lose_section", "start", play: true);
            _panel?.TryGotoLabel("mc_main/section_win_effect_mc", "start", play: true);
            both(won ? "win_section" : "finish_section", won ? "finish_section" : "win_section", play: true);
            attacking(won);
            _panel?.Advance(LumenInputSnapshot.Empty);
            _panel?.TryGotoLabel(won ? "mc_main/don_move_mc/mc_don_attack" : "mc_main/ai_don_move_mc/mc_aidon_attack", $"win_section_{needle}", play: true);
            icon(_section, won ? "win" : "lose");
            _icons?.TryGotoLabel(won ? "mc_main/win_mc" : "mc_main/lose_mc", won ? "win_effect_start" : "lose_effect_start", play: true);
            _busyUntil = last ? TimeSpan.MaxValue : after(SectionFrames);
            if (!last)
            {
                _section++;
                icon(_section, "now_in");
                showSection();
            }
            play(won ? "ai.se.section_win" : "ai.se.section_lose");
            if (SectionVoice(battle.SectionsWon, battle.Sections) is { } voice)
                play("ai.voice." + voice);
        };
        battle.EmotionChanged += emotion => _panel?.TryGotoLabel("mc_main/ai_eff_move_mc/mc_emotion_icon", emotion == 4 ? "angry" : "init", play: true);
        battle.ResultShown += (won, fullCombo) =>
        {
            scenery(won ? "win_total" : "lose_total", won ? "win_btl_bg" : "lose_btl_bg");
            _panel?.TryGotoLabel(won ? "mc_main/win_total_mc" : "mc_main/lose_total_mc", "start", play: true);
            _banner = !fullCombo ? won ? "win" : "lose" : battle.Outcome.Sections.All(static section => section.Player.Good == 0) ? "dondaful" : "fullcombo";
            play(_banner switch { "win" => "ai.se.song_win", "lose" => "ai.se.song_lose", "fullcombo" => "ai.se.fullcombo_c", _ => "ai.se.dondafullcombo_c" });
            play(_banner switch { "win" => "ai.voice.song_win", "lose" => "ai.voice.song_lose", "fullcombo" => "ai.voice.fullcombo_c", _ => "ai.voice.dondafullcombo_c" });
            if (_result is null) return;
            _result.Hidden = false;
            // A win or a loss has an entrance of its own (preprocess_mc); a full combo's is in its banner.
            if (_banner is "win" or "lose")
            {
                _result.TryGotoLabel("preprocess_mc", _banner, play: false);
                _result.Advance(LumenInputSnapshot.Empty);
                NijiiroGameplaySkin.Localize(_result, english);
                foreach (var clip in _banner == "win" ? new[] { "", $"/win_gloss_lang/win_gloss_lang_{NijiiroGameplaySkin.LanguageLabel(english)}" } : ["", "/lose_kairo_l_mc", "/lose_kairo_r_mc", "/lose_center_mc"])
                    _result.TryGotoLabel($"preprocess_mc/{_banner}_mc{clip}", "start", play: true);
                _bannerAt = after(_banner == "win" ? WinInFrames : LoseInFrames);
            }
            else
                showBanner();
        };
    }

    /// <summary>
    /// What Don-chan says at a section's end: that AI-Don, or both, need one more section, else how it went; nothing at
    /// the last. Green's traced cues; Nijiiro's bank has no line for the player alone needing one more.
    /// </summary>
    internal static string? SectionVoice(IReadOnlyList<bool> won, int sections)
    {
        if (won.Count >= sections) return null;
        var needed = sections / 2 + 1;
        var player = needed - won.Count(static section => section);
        var ai = needed - won.Count(static section => !section);
        return ai == 1 ? player == 1 ? "section_match" : "section_ai_reach" : won[^1] ? "section_win" : "section_lose";
    }

    // The song's time once a movie has played this many of its frames.
    private TimeSpan after(int frames) => _battle.Time + TimeSpan.FromSeconds(frames / 60d);

    // The banner that stays. Its "lose" is a switch between two frames: played, it runs back to its hidden one.
    private void showBanner()
    {
        if (_result is null) return;
        _result.TryGotoLabel("preprocess_mc", "init", play: false);
        _result.TryGotoLabel("postprocess_mc", _banner, play: false);
        _result.Advance(LumenInputSnapshot.Empty);
        NijiiroGameplaySkin.Localize(_result, _english);
        _result.TryGotoLabel($"postprocess_mc/{_banner}_loop_mc", _banner == "win" ? "loop" : "start", play: _banner != "lose");
        _result.Advance(LumenInputSnapshot.Empty);
        _bannerAt = _banner == "lose" ? after(LoseFrames) : TimeSpan.MaxValue;
        if (_banner == "lose")
            _result.TryGotoLabel("postprocess_mc/lose_loop_mc/lose_loop_center_mc", "start", play: true);
        else
            _result.TryGotoLabel(_banner switch { "win" => "kira_mc", "fullcombo" => "kira_fullcombo_mc", _ => "kira_dondafull_mc" }, "start", play: true);
    }

    private void tick()
    {
        if (_battle.Time >= _bannerAt) showBanner();
        if (_battle.Time < _busyUntil) return;
        var needle = _battle.Needle + AiBattleProgress.MaxNeedle;
        if (_shownNeedle < 0)
        {
            scenery("enso", "enso_bg");
            attacking(null);
        }
        if (needle == _shownNeedle) return;
        _shownNeedle = needle;
        // Each place is a label to stop at: played on, the clip only stops in the middle.
        both($"don_{needle}", $"don_{needle}", play: false);
        _panel?.TryGotoLabel("mc_main/mc_enso_effect", $"1p_{needle}", play: false);
    }

    private void scenery(string main, string background)
    {
        _shownNeedle = main == "enso" ? _shownNeedle : -1;
        _panel?.TryGotoLabel("mc_main", main, play: false);
        _panel?.Advance(LumenInputSnapshot.Empty);
        _panel?.TryGotoLabel("mc_main/mc_bg", background, play: false);
    }

    // Each Don stands twice in the panel: where the needle has him, and in the section winner's attack.
    private void attacking(bool? won)
    {
        _panel?.SetInstanceHidden("mc_main/don_move_mc/mc_don_position", won == true);
        _panel?.SetInstanceHidden("mc_main/don_move_mc/mc_don_attack", won != true);
        _panel?.SetInstanceHidden("mc_main/ai_don_move_mc/mc_aidon_position", won == false);
        _panel?.SetInstanceHidden("mc_main/ai_don_move_mc/mc_aidon_attack", won != false);
    }

    // Each Don and the effects that move with it.
    private void both(string don, string ai, bool play)
    {
        foreach (var clip in new[] { "don_move_mc", "don_eff_move_mc" })
            _panel?.TryGotoLabel("mc_main/" + clip, don, play);
        foreach (var clip in new[] { "ai_don_move_mc", "ai_eff_move_mc" })
            _panel?.TryGotoLabel("mc_main/" + clip, ai, play);
    }

    private void icon(int section, string label) => _icons?.TryGotoLabel($"mc_main/result_mc/section_{section}_icon_mc", label, play: true);

    private void showSection()
    {
        _timer?.TryGotoLabel("section_mc", _section == 3 && _battle.Sections == 3 ? "sec_3_end" : $"sec_{_section}", play: true);
        // This section at the bar's start and the next at its end, as in the game's own tutorial.
        name("section_tx_01_mc", _section);
        name("section_tx_02_mc", _section + 1);

        void name(string clip, int section) => _timer?.SetInstanceText($"section_mc/{clip}/section_text",
            section > _battle.Sections ? "" : _words?.GetValueOrDefault($"ai_section_{section}") ?? $"{section}");
    }

    private void counts(int side, (int Great, int Good, int Miss, int Rolls) counts)
    {
        var board = side == 0 ? "board_don_mc" : "board_ai_mc";
        show(0, "number_ryo_mc", counts.Great);
        show(1, "number_ka_mc", counts.Good);
        show(2, "number_huka_mc", counts.Miss);
        show(3, "number_renda_mc", counts.Rolls);

        void show(int row, string clip, int value)
        {
            // Kept one up, so that the first zero shows.
            if (_digits[side, row] == value + 1) return;
            _digits[side, row] = value + 1;
            var text = Math.Min(value, 9999).ToString(System.Globalization.CultureInfo.InvariantCulture);
            _board?.TryGotoLabel($"{board}/{clip}", $"fig_{text.Length}", play: false);
            _board?.Advance(LumenInputSnapshot.Empty);
            for (var digit = 0; digit < text.Length; digit++)
                _board?.TryGotoLabel($"{board}/{clip}/digit_{digit}", $"number_{text[^(digit + 1)]}", play: true);
        }
    }
}
