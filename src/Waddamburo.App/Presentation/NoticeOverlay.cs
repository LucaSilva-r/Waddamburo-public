using System.Collections.Concurrent;
using System.Globalization;
using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl.Rendering;
using static Waddamburo.App.Strings;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The notices, after osu!'s notification overlay: new ones pop up as toasts at the top right (held
/// back while a lane is on screen, so a song is never covered), and F8 opens a sidebar listing them
/// with the background jobs on top. The <c>shown</c> callback hears of each notice once the player could
/// have read it (personal ones are then marked read on the server).
/// </summary>
internal sealed class NoticeOverlay : IInputOverlay, IDisposable
{
    private const float Stage = OverlayPainter.StageWidth, StageHeight = OverlayPainter.StageHeight;
    private const float PanelWidth = 420, CardWidth = 388, Gap = 10, Margin = 16;
    private const float ToastTop = 12;
    private const int MaxToasts = 3, MaxLines = 6, FontSize = 20, LineHeight = 24;
    private static readonly TimeSpan ToastTime = TimeSpan.FromSeconds(6), UrgentTime = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Fade = TimeSpan.FromMilliseconds(400);

    private readonly OverlayPainter _painter;
    private readonly NoticeBoard _notices;
    private readonly JobBoard _jobs;
    private readonly Func<long, string?> _playerName;
    private readonly Action<IReadOnlyList<Notice>> _shown;
    private readonly ConcurrentQueue<Notice> _arrived = new();
    private readonly List<(Notice Notice, DateTimeOffset Since)> _toasts = [];
    private readonly HashSet<string> _reported = [];

    public NoticeOverlay(OverlayPainter painter, NoticeBoard notices, JobBoard jobs,
        Func<long, string?> playerName, Action<IReadOnlyList<Notice>> shown)
    {
        _painter = painter;
        _notices = notices;
        _jobs = jobs;
        _playerName = playerName;
        _shown = shown;
        notices.Added += _arrived.Enqueue;
        // Notices that arrived before the overlay existed (the backlog loads while the game starts).
        foreach (var notice in notices.Current.Reverse())
            _arrived.Enqueue(notice);
    }

    public bool Open { get; private set; }

    /// <summary>
    /// Toasts and job cards show (the Notifications setting); off, new notices only go to the inbox, but the
    /// <see cref="Urgent"/> ones.
    /// </summary>
    public bool Toasts { get; set; } = true;

    bool IInputOverlay.IsOpen => Open;

    /// <summary>What a press sounds (true don); the keys' steps are the shell's (GameShell.overlaysTake).</summary>
    public Action<bool>? Sound { get; set; }

    // The panel's cursor: -1 the "clear all" row, else a listed notice.
    private int _selected = -1;

    /// <summary>
    /// The open panel takes the drum and keys: rims or arrows move, the centre (Enter) clears the notice under the
    /// cursor (or all, on the row above them), Escape closes. F8 toggles it from anywhere (GameShell).
    /// </summary>
    // Closed (every tick of a song): no closure; the open panel's lambda captures keys, which allocates on entry.
    public bool Tick(Waddamburo.Platform.Sdl.SdlKeyboardSnapshot keys, bool escape) => Open && tickOpen(keys, escape);

    private bool tickOpen(Waddamburo.Platform.Sdl.SdlKeyboardSnapshot keys, bool escape)
    {
        if (escape)
        {
            Open = false;
            return true;
        }
        var count = Math.Min(_notices.Current.Count, Listed);
        // One column: every step is to the row before or after.
        if (Home.MenuFocus.Read(keys) is not Home.FocusMove.None and var move)
            _selected = Math.Clamp(_selected + (move is Home.FocusMove.Left or Home.FocusMove.Up or Home.FocusMove.Previous ? -1 : 1), -1, count - 1);
        if (Home.MenuFocus.Picks(keys) || keys.IsDown(Waddamburo.Platform.Sdl.SdlKeyboardKey.Space))
        {
            Sound?.Invoke(true);
            if (_selected < 0)
                foreach (var notice in _notices.Current.ToList())
                    _notices.Dismiss(notice.Id);
            else if (_selected < count)
                _notices.Dismiss(_notices.Current[_selected].Id);
            _selected = Math.Min(_selected, Math.Min(_notices.Current.Count, Listed) - 1);
        }
        return true;
    }

    // Where the built-in panel last drew its rows (1280-stage y): -1 "clear all", else a notice's index.
    private readonly List<(int Index, float Top, float Bottom)> _boxes = [];

    /// <summary>The built-in panel's pointer (the skin's movie takes it otherwise): a tap on a notice dismisses it, on
    /// "clear all" all of them, beside the panel closes it.</summary>
    public void Pointer(IReadOnlyList<Waddamburo.Lumen.Runtime.LumenPointerEvent> events)
    {
        if (!Open || movie is not null)
            return;
        foreach (var input in events)
        {
            if (input.Kind != Waddamburo.Lumen.Runtime.LumenPointerKind.Up)
                continue;
            // The panel keeps to the right edge of a wider stage.
            if (input.X < Stage - PanelWidth + Waddamburo.Lumen.Rendering.LumenStage.Extra)
            {
                press(Waddamburo.Lumen.Runtime.LumenHostValue.FromString("close"));
                return;
            }
            foreach (var (index, top, bottom) in _boxes)
                if (input.Y >= top && input.Y < bottom)
                {
                    press(index < 0 ? Waddamburo.Lumen.Runtime.LumenHostValue.FromString("clear") : Waddamburo.Lumen.Runtime.LumenHostValue.FromNumber(index));
                    return;
                }
        }
    }

    // The panel lists the newest notices up to this many.
    // ponytail: no scrolling; the movie and the built-in panel show what fits of these.
    private const int Listed = 20;

    IEnumerable<RenderQuad> IInputOverlay.Quads() => []; // drawn by Quads(onLane), over the indicators

    public void Toggle()
    {
        Open = !Open;
        _selected = -1;
        if (Open)
            lock (_toasts)
            {
                _toasts.Clear(); // the sidebar lists them
                // The running tasks were seen: their cards leave the screen (a pill opens the inbox, so pressing one and
                // closing hides it) until they end. The inbox still lists them.
                _seen.IntersectWith(_jobs.Visible);
                _seen.UnionWith(_jobs.Visible.Where(static job => job.EndedAt is null));
            }
    }

    private readonly HashSet<JobBoard.Job> _seen = [];

    // The tasks shown as cards over the screen: not routine work, nor a running one seen in the inbox.
    private IEnumerable<JobBoard.Job> onScreen => _jobs.Visible.Where(job => !job.Quiet && !(job.EndedAt is null && _seen.Contains(job)));

    /// <summary>The skin's notices movie, while it works: it draws them instead (the built-in look once it fails).</summary>
    public NoticeMovie? Movie
    {
        get => _movie;
        set
        {
            _movie = value;
            if (value is not null)
                value.Pressed = press;
        }
    }

    private NoticeMovie? _movie;

    // The pointer: a toast opens the inbox; in it a notice is dismissed, "clear" dismisses them all, "close" closes it.
    private string? press(Waddamburo.Lumen.Runtime.LumenHostValue what)
    {
        if (what.Kind == Waddamburo.Lumen.Runtime.LumenHostValueKind.Number)
        {
            var count = Math.Min(_notices.Current.Count, Listed);
            var index = (int)what.AsNumber();
            if (!Open || index < 0 || index >= count)
                return "no such notice";
            Sound?.Invoke(true);
            _notices.Dismiss(_notices.Current[index].Id);
            _selected = Math.Min(_selected, Math.Min(_notices.Current.Count, Listed) - 1);
            return null;
        }
        switch (what.AsString())
        {
            case "open" when !Open:
            case "close" when Open:
                Sound?.Invoke(true);
                Toggle();
                return null;
            case "clear" when Open:
                Sound?.Invoke(true);
                foreach (var notice in _notices.Current.ToList())
                    _notices.Dismiss(notice.Id);
                _selected = -1;
                return null;
            default:
                return "inbox.press takes open (closed), close or clear (open) or a notice's index";
        }
    }

    private NoticeMovie? movie => Movie is { Failed: false } working ? working : null;

    /// <summary><paramref name="onLane"/>: a song or the calibration is on screen; nothing is drawn and toasts wait.</summary>
    public IEnumerable<RenderQuad> Quads(bool onLane, string? closeKey = null)
    {
        closeKey ??= Waddamburo.App.Flow.GameActions.Name(Waddamburo.App.Flow.GameAction.Notices);
        if (Movie is not null)
            Movie.Hidden = onLane;
        if (onLane)
            return [];
        // Nothing up, nothing new and the empty state already shown (most frames): nothing to build.
        if (_idle && !Open && _arrived.IsEmpty && !_jobs.AnyVisible)
            return [];
        _idle = false;
        return build(closeKey);
    }

    // The lambdas below capture locals: in this method their closure is made only when there is something to build.
    private List<RenderQuad> build(string closeKey)
    {
        var now = DateTimeOffset.UtcNow;
        var quads = new List<RenderQuad>();
        if (Open)
        {
            while (_arrived.TryDequeue(out _))
            {
            }
            if (movie is { } panel)
            {
                var listed = _notices.Current.Take(Listed).ToList();
                panel.Show(true, T("notices.title"), Waddamburo.Platform.Sdl.PlatformInfo.IsMobile ? T("notices.close_hint_touch")
                    : T("notices.close_hint", closeKey),
                    T("notices.empty"), [.. listed.Select(card)], [], [.. _jobs.Visible.Select(task)], _selected, T("notices.clear_all"));
                report(listed);
                return [];
            }
            sidebar(quads, closeKey);
            return quads;
        }
        lock (_toasts)
        {
            var running = Toasts ? onScreen : [];
            _toasts.RemoveAll(toast => now - toast.Since > TimeOf(toast.Notice) || !Toasts && !Urgent(toast.Notice));
            while (_toasts.Count < MaxToasts && _arrived.TryDequeue(out var notice))
                if (Toasts || Urgent(notice))
                    _toasts.Add((notice, now));
            if (movie is { } toasts)
            {
                toasts.Show(false, T("notices.title"), "", T("notices.empty"), [],
                    [.. _toasts.Select(toast => card(toast.Notice) with { Shown = shownFor(now - toast.Since, TimeOf(toast.Notice)) })],
                    [.. running.Select(task)], -1, "");
                report(_toasts.Select(static toast => toast.Notice));
                _idle = _toasts.Count == 0 && !running.Any();
                return [];
            }
            var y = ToastTop;
            // Running jobs stay up as small cards above the toasts (a sync's progress, an upload).
            foreach (var job in running)
            {
                quads.Add(_painter.Rect(Stage - Margin - CardWidth, y, CardWidth, 44, new RenderColor(0.07f, 0.07f, 0.09f, 0.9f)));
                y = jobBar(quads, job, Stage - Margin - CardWidth + 10, y + 4, CardWidth - 20) + Gap;
            }
            foreach (var (notice, since) in _toasts)
            {
                var alpha = shownFor(now - since, TimeOf(notice));
                // Slides in from the right edge.
                var height = card(quads, notice, Stage - Margin - CardWidth + (1 - alpha) * 40, y, alpha);
                y += height + Gap;
            }
            report(_toasts.Select(static toast => toast.Notice));
            _idle = _toasts.Count == 0 && quads.Count == 0;
        }
        return quads;
    }

    // The empty state is on screen and nothing has changed since: frames skip building it again.
    private bool _idle;

    // How far a toast up for `left` is shown: fading in, then out at the end.
    private static float shownFor(TimeSpan left, TimeSpan time) => (float)Math.Clamp(Math.Min(left / Fade, (time - left) / Fade), 0, 1);

    /// <summary>Something of this game's own does not work until the player does something: it shows with the notifications
    /// off too, and for longer (songs that only threw the player back were reported as a bug).</summary>
    internal static bool Urgent(Notice notice) => notice is { Source: NoticeSource.Local, Severity: NoticeSeverity.Critical };

    internal static TimeSpan TimeOf(Notice notice) => Urgent(notice) ? UrgentTime : ToastTime;

    private NoticeMovie.Card card(Notice notice) => new(notice.Message, from(notice), notice.Severity.ToString().ToLowerInvariant());

    private static NoticeMovie.Task task(JobBoard.Job job) => new(job.Failure is { } failure ? T("job.failed", job.Title, failure) : job.Title,
        job.EndedAt is not null && job.Failure is null ? 1 : job.Fraction,
        job.Failure is not null ? "failed" : job.EndedAt is not null ? "done" : "running");

    // Who a notice is from and when.
    private string from(Notice notice)
    {
        var source = notice.Source switch
        {
            NoticeSource.Personal when notice.Baid is { } baid && _playerName(baid) is { } name => T("notices.source.player", name),
            NoticeSource.Local => T("notices.source.local"),
            _ => T("notices.source.server"),
        };
        // ICU puts a narrow no-break space before AM/PM, which the game font lacks.
        var at = notice.At.ToLocalTime().ToString("t", CultureInfo.CurrentCulture).Replace('\u202F', ' ');
        return $"{source} · {at}";
    }

    private void sidebar(List<RenderQuad> quads, string closeKey)
    {
        var x = Stage - PanelWidth;
        quads.Add(_painter.Rect(0, 0, Stage, StageHeight, new RenderColor(0, 0, 0, 0.35f)));
        quads.Add(_painter.Rect(x, 0, PanelWidth, StageHeight, new RenderColor(0.07f, 0.07f, 0.09f, 0.94f)));
        quads.Add(_painter.Text(T("notices.title"), x + Margin, 35, PanelWidth - 2 * Margin, 30, anchor: 0));
        quads.Add(_painter.Text(T("notices.close_hint", closeKey), Stage - Margin, 37, PanelWidth - 2 * Margin, 18, anchor: 1));
        var y = 70f;

        foreach (var job in _jobs.Visible)
            y = jobBar(quads, job, x + Margin, y, CardWidth) + Gap * 0.5f;

        var notices = _notices.Current;
        _boxes.Clear();
        if (notices.Count == 0)
        {
            quads.Add(_painter.Text(T("notices.empty"), x + Margin + CardWidth / 2, y + 20 + FontSize / 2f, CardWidth, FontSize, alpha: 0.6f));
            return;
        }
        // The cursor: a bright frame behind what it is on (the "clear all" row, or a card).
        var cursor = new RenderColor(0.95f, 0.76f, 0.31f, 1);
        if (_selected < 0)
            quads.Add(_painter.Rect(x + Margin - 2, y - 2, CardWidth + 4, 32, cursor));
        quads.Add(_painter.Rect(x + Margin, y, CardWidth, 28, new RenderColor(0.13f, 0.13f, 0.16f, 1)));
        _boxes.Add((-1, y, y + 28));
        quads.Add(_painter.Text(T("notices.clear_all"), x + Margin + CardWidth / 2, y + 14, CardWidth, 18));
        y += 28 + Gap;
        var shown = new List<Notice>();
        foreach (var (notice, index) in notices.Take(Listed).Select(static (notice, index) => (notice, index)))
        {
            if (y + cardHeight(notice) > StageHeight - Margin)
                break; // ponytail: no scrolling; the oldest that do not fit are not drawn
            if (index == _selected)
                quads.Add(_painter.Rect(x + Margin - 2, y - 2, CardWidth + 4, cardHeight(notice) + 4, cursor));
            var height = card(quads, notice, x + Margin, y);
            _boxes.Add((index, y, y + height));
            shown.Add(notice);
            y += height + Gap;
        }
        report(shown);
    }

    // A job's title and bar from y; returns where it ends.
    private float jobBar(List<RenderQuad> quads, JobBoard.Job job, float x, float y, float width)
    {
        var title = job.Failure is { } failure ? T("job.failed", job.Title, failure) : job.Title;
        quads.Add(_painter.Text(title, x, y + 9, width, 18, anchor: 0));
        y += 18 + 4;
        quads.Add(_painter.Rect(x, y, width, 6, new RenderColor(1, 1, 1, 0.15f)));
        var colour = job.Failure is not null ? new RenderColor(0.9f, 0.3f, 0.25f, 1) : new RenderColor(0.35f, 0.7f, 1, 1);
        // No count: a block sweeping across the bar.
        var (from, filled) = job.Fraction is { } fraction
            ? (0f, (float)fraction * width)
            : ((float)(DateTimeOffset.UtcNow - job.StartedAt).TotalSeconds % 1.5f / 1.5f * (width - 80), 80f);
        if (job.EndedAt is not null && job.Failure is null)
            (from, filled) = (0f, width); // done: the whole bar, not the sweep's offset plus a full width
        quads.Add(_painter.Rect(x + from, y, filled, 6, colour));
        return y + 6 + Gap;
    }

    // Tells the owner once per notice that it was on screen.
    private void report(IEnumerable<Notice> notices)
    {
        var fresh = notices.Where(notice => _reported.Add(notice.Id)).ToList();
        if (fresh.Count > 0)
            _shown(fresh);
    }

    private static List<string> lines(Notice notice) => TextWrap.Lines(notice.Message, (CardWidth - 36) / (FontSize * 0.5f), MaxLines);

    private static int cardHeight(Notice notice) => 16 + 20 + lines(notice).Count * LineHeight + 12;

    // One notice as a card: a severity stripe, where it came from, and the message wrapped. Returns its height.
    private float card(List<RenderQuad> quads, Notice notice, float x, float y, float alpha = 1)
    {
        var height = cardHeight(notice);
        quads.Add(_painter.Canvas(("notice", notice.Id), x, y, CardWidth, height, canvas =>
        {
            var text = lines(notice);
            canvas.RoundedRect(0, 0, CardWidth, height, 8, (32, 33, 40), outline: 1.5f, outlineColour: (70, 72, 84));
            canvas.RoundedRect(6, 8, 5, height - 16, 2.5f, notice.Severity switch
            {
                NoticeSeverity.Critical => (235, 72, 60),
                NoticeSeverity.Warning => (245, 180, 40),
                _ => (90, 170, 255),
            }, outline: 0);
            canvas.Text(from(notice), 22, 16 + 9, CardWidth - 36, 16, anchorX: 0, tint: (170, 175, 190));
            for (var line = 0; line < text.Count; line++)
                canvas.Text(text[line], 22, 16 + 20 + line * LineHeight + LineHeight / 2f, CardWidth - 36, FontSize, anchorX: 0);
        }, alpha));
        return height;
    }

    public void Dispose() => _notices.Added -= _arrived.Enqueue;
}
