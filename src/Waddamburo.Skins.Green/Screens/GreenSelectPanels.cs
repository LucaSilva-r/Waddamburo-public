using Waddamburo.Game.Scenes;
using Waddamburo.Game.SongSelect;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Game.Don;

namespace Waddamburo.Skins.Green;

// The installed movie needs native surfaces for its selectors. Choices and previews go through
// the song-select provider. Only the presentation of the two panels belongs here, following what the script reports
// of its screen (select.state).
internal sealed class GreenSelectPanels(LumenPlayer movie, SongSelectSession session, IndicatorParts? parts, IDonPresentationController? don, bool two, int side, Func<int?>? partner = null)
{
    private bool _partnerDecided;
    private string? _mode;
    private readonly bool[] _raised = new bool[2];
    private readonly string?[] _open = new string?[2];
    private readonly bool[] _drawer = new bool[2];
    private readonly int[] _current = [-1, -1];
    private LumenNativeSurfacePlacement? _speedBox;

    public void Poll()
    {
        // Online: the partner's Don-chan jumps out when their course is locked in (ours does on our pick), lands on undo.
        if (partner?.Invoke() is { } p && don is not null
            && session.Report("decided", p + 1) is bool decided && decided != _partnerDecided)
        {
            _partnerDecided = !_partnerDecided;
            don.SetMotion(_partnerDecided ? new(p, p == 0 ? "don_select1P_out" : "don_select2P_out", null) : new(p, null, "don_select_loop"));
        }
        // A pick taken back (online, waiting for the partner): our Don-chan lands again.
        var mode = session.Report("mode") as string;
        if (_mode == "starting" && mode == "course" && don is not null)
            for (var drum = 0; drum < 2; drum++)
                if (two || drum == side) don.SetMotion(new(drum, null, "don_select_loop"));
        _mode = mode;
        for (var drum = 0; drum < 2; drum++)
        {
            if (!two && drum != side) continue;
            if (don is not null && session.Report("raised", drum + 1) is bool raised
                && raised != _raised[drum])
            {
                _raised[drum] = raised;
                don.SetMotion(new(drum, raised ? "don_select_panelup" : "don_select_paneldown", "don_select_loop"));
            }
            var panel = session.Report("panel", drum + 1) is string open && open is "session" or "tone" ? open : null;
            // AI battle's support drawer fades the name board too (ghost_song_select's SetOptionMode(p, true, 0)).
            var drawer = session.Report("drawer", drum + 1) is true;
            if (panel != _open[drum] || drawer != _drawer[drum])
            {
                parts?.FadeSongSelectName(two ? drum : 0, visible: panel is null && !drawer);
                _drawer[drum] = drawer;
                _open[drum] = panel;
                _current[drum] = -1;
            }
            if (panel is null) continue;
            var tone = panel == "tone";
            if (session.Report("value", drum + 1) is not double value || value == _current[drum]) continue;
            var index = (int)value;
            var previous = _current[drum] < 0 ? index : _current[drum];
            _current[drum] = index;
            if (tone)
            {
                movie.SetNativeFill($"tone_name_out_{drum}", ToneSurfaces.Name(previous));
                movie.SetNativeFill($"tone_name_in_{drum}", ToneSurfaces.Name(index));
            }
            else
            {
                var selector = $"option_{drum + 1}p_/frame_/item1_";
                var box = _speedBox ??= SpeedText.LabelBox(movie, $"{selector}/in_");
                movie.SetInstanceOverlay($"{selector}/out_", SpeedText.Key(previous, box), box, replace: true);
                movie.SetInstanceOverlay($"{selector}/in_", SpeedText.Key(index, box), box, replace: true);
            }
        }
    }
}
