using Waddamburo.App.Home;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>One to three commands. The menu owns navigation and callbacks even when a movie draws the dialog.</summary>
internal sealed class ModalDialog(SdlApplication application, string fontPath, Action<bool> sound, TimeProvider? clock = null) : IInputOverlay, IDisposable
{
    private readonly OverlayMenu _menu = new(application, fontPath) { Sound = sound };
    private int _opening;
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private long _start;
    private int _duration, _remaining;
    private bool _builtIn;
    public bool Timed => IsOpen && _duration > 0;
    public ModalMovie? Override { get; set; }
    public SettingsMovie? Settings { get; set; }
    public SkinOverlayMovie? Movie => _builtIn ? null : Override is { Failed: false } custom ? custom : Settings is { Failed: false } settings ? settings : null;
    public bool IsOpen => _menu.IsOpen;
    public bool Skinned => IsOpen && Movie is { Failed: false };

    public void Open(string title, string message, params (string Label, Action Choose)[] choices)
    {
        open(title, () => message, 0, false, choices);
    }

    public void OpenTimed(string title, int seconds, Func<int, string> message,
        (string Label, Action Choose) cancel, (string Label, Action Choose) accept, bool builtIn = false)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(seconds);
        open(title, () => message(_remaining), seconds, builtIn, [cancel, accept]);
    }

    private void open(string title, Func<string> message, int seconds, bool builtIn, (string Label, Action Choose)[] choices)
    {
        _builtIn = builtIn;
        _start = _clock.GetTimestamp();
        _duration = _remaining = seconds;
        if (choices.Length is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(choices));
        var rows = choices.Select(choice => new OverlayRow(choice.Label, Enter: () =>
        {
            _menu.Close();
            choice.Choose();
        })).ToArray();
        _menu.Open(new OverlayPage(() => title, () => rows, Centred: true, Back: seconds > 0 ? rows[0].Enter : _menu.Close,
            Message: message), home: true);
        _opening++;
        draw();
    }

    private void draw()
    {
        if (Movie is not { Failed: false } movie || _menu.Page is not { } page) return;
        if (movie is ModalMovie custom)
            custom.Show(_opening, page.Title(), page.Message!()!, page.Rows(), _menu.Selection, _remaining);
        else if (movie is SettingsMovie settings)
            settings.Show(_menu, _remaining);
        movie.Advance();
        if (movie.Failed && Movie is not null) draw();
    }

    public bool Tick(SdlKeyboardSnapshot keys, bool escape)
    {
        if (!IsOpen) return false;
        if (Timed)
        {
            _remaining = _duration - (int)_clock.GetElapsedTime(_start).TotalSeconds;
            if (_remaining <= 0 || escape)
            {
                _menu.Page!.Back!();
                return true;
            }
        }
        if (Movie is ModalMovie custom)
            custom.Pointer(application.PointerEvents, index => _menu.QueuePress(index));
        else if (Movie is SettingsMovie settings)
            foreach (var input in application.PointerEvents)
                settings.Scene.Player.SendPointer(input);
        _menu.Tick(keys, keys, escape, readPointer: !Skinned);
        draw();
        return true;
    }

    public IEnumerable<RenderQuad> Quads() => IsOpen && !Skinned ? _menu.Quads() : [];
    public void Dispose() => _menu.Dispose();
}

internal sealed class ModalMovie : SkinOverlayMovie
{
    private Action<int>? _press;
    private int _count;

    public ModalMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
        : base(scene, compose, "modal", "modal.revision", "modal.drawn", "modal")
    {
        Requests.Handle("modal.press", args =>
        {
            if (_press is not { } press || args is not [{ Kind: LumenHostValueKind.Number } value]
                || !double.IsInteger(value.AsNumber()) || value.AsNumber() < 0 || value.AsNumber() >= _count)
                return "modal.press requires a button release on a listed choice";
            _press = null;
            press((int)value.AsNumber());
            return null;
        });
    }

    public void Pointer(IEnumerable<LumenPointerEvent> events, Action<int> press)
    {
        foreach (var input in events)
        {
            if (input.Kind == LumenPointerKind.Up) _press = press;
            try { Scene.Player.SendPointer(input); }
            finally { _press = null; }
        }
    }

    public void Show(int opening, string title, string message, OverlayRow[] rows, int selected, int seconds = 0)
    {
        Changed($"{opening}/{selected}/{seconds}");
        Player.Publish("modal.seconds", seconds > 0 ? LumenHostValue.FromNumber(seconds) : LumenHostValue.Undefined);
        Player.Publish("modal.title", LumenHostValue.FromString(title));
        Player.Publish("modal.message", LumenHostValue.FromString(message));
        Player.Publish("modal.selected", LumenHostValue.FromNumber(selected));
        Player.Publish("modal.count", LumenHostValue.FromNumber(rows.Length));
        for (var i = 0; i < Math.Max(_count, rows.Length); i++)
            Player.PublishItem("modal.label", i, i < rows.Length ? LumenHostValue.FromString(rows[i].Label) : LumenHostValue.Undefined);
        _count = rows.Length;
    }
}
