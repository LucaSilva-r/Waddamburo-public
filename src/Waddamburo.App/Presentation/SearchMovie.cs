using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's song search movie (indicator/search): <see cref="Flow.SongSelect.SongSearch"/> keeps the field, the last
/// searches, the cursor and the typing; this publishes what shows (scope search) and the movie draws it, answering each
/// search.revision with search.drawn. Its pointer presses come back as search.press / search.close.
/// </summary>
internal sealed class SearchMovie : SkinOverlayMovie
{
    public sealed record Page(string Title, string FieldLabel, string Field, string CountLabel, string Count, string RecentLabel,
        IReadOnlyList<string> History, string? ClearLabel, int Selected, IReadOnlyList<string> Legend, string Close, string? Keyboard = null, float? KeyboardTop = null);

    public SearchMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
        : base(scene, compose, "search", "search.revision", "search.drawn", "search")
    {
        Requests.Handle("search.press", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } row])
                return "search.press takes a row (0 the field, 1 on the last searches, then clear)";
            Pressed?.Invoke((int)row.AsNumber());
            return null;
        });
        Requests.Handle("search.keyboardToggle", _ =>
        {
            KeyboardToggled?.Invoke();
            return null;
        });
        Requests.Handle("search.close", _ =>
        {
            Closed?.Invoke();
            return null;
        });
        Requests.Install([Player]);
    }

    /// <summary>search.press(row): taken at the search's next tick.</summary>
    public Action<int>? Pressed { get; set; }

    public Action? Closed { get; set; }

    public Action? KeyboardToggled { get; set; }

    public bool PointerOverButton => Scene.Player.PointerOverButton;

    public void SendPointer(IEnumerable<LumenPointerEvent> events)
    {
        foreach (var input in events)
            Scene.Player.SendPointer(input);
    }

    public void Show(Page page)
    {
        Changed($"{page.Field}|{page.Count}|{page.Selected}|{string.Join('|', page.History)}|{page.RecentLabel}|{page.Keyboard}|{page.KeyboardTop}");
        Player.Publish("search.keyboardTop", page.KeyboardTop is { } top ? LumenHostValue.FromNumber(Math.Round(top)) : LumenHostValue.Undefined);
        Player.Publish("search.keyboard", page.Keyboard is { } keyboard ? LumenHostValue.FromString(keyboard) : LumenHostValue.Undefined);
        Player.Publish("search.title", LumenHostValue.FromString(page.Title));
        Player.Publish("search.fieldLabel", LumenHostValue.FromString(page.FieldLabel));
        Player.Publish("search.field", LumenHostValue.FromString(page.Field));
        Player.Publish("search.countLabel", LumenHostValue.FromString(page.CountLabel));
        Player.Publish("search.count", LumenHostValue.FromString(page.Count));
        Player.Publish("search.recentLabel", LumenHostValue.FromString(page.RecentLabel));
        Player.Publish("search.clearLabel", page.ClearLabel is { } clear ? LumenHostValue.FromString(clear) : LumenHostValue.Undefined);
        Player.Publish("search.selected", LumenHostValue.FromNumber(page.Selected));
        Player.Publish("search.closeLabel", LumenHostValue.FromString(page.Close));
        Player.Publish("search.historyCount", LumenHostValue.FromNumber(page.History.Count));
        for (var index = 0; index < page.History.Count; index++)
            Player.PublishItem("search.history", index, LumenHostValue.FromString(page.History[index]));
        Player.Publish("search.legendCount", LumenHostValue.FromNumber(page.Legend.Count));
        for (var index = 0; index < page.Legend.Count; index++)
            Player.PublishItem("search.legend", index, LumenHostValue.FromString(page.Legend[index]));
    }
}
