using Waddamburo.App.Home;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's settings movie (indicator/settings): the home settings' <see cref="OverlayMenu"/> keeps its pages, its
/// cursor and the input; this publishes the page up (scope menu) and the movie draws it. The movie may ask for every
/// section at once (page.useLayout "sidebar", as osu!'s settings) instead of a page per section ("pages").
/// </summary>
internal sealed class SettingsMovie : SkinOverlayMovie
{
    public SettingsMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
        : base(scene, compose, "menu", "page.revision", "page.drawn", "settings")
    {
        Requests.Handle("page.useLayout", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } layout] || layout.AsString() is not ("pages" or "sidebar"))
                return "page.useLayout takes pages or sidebar";
            Sidebar = layout.AsString() == "sidebar";
            return null;
        });
        // The pointer: a row under it (item.point) is selected, a click on one (item.press) presses it.
        Requests.Handle("item.point", arguments => row(arguments, static (menu, index) => menu.PointAt(index)));
        Requests.Handle("item.press", arguments => arguments is [{ Kind: LumenHostValueKind.Number } index, { Kind: LumenHostValueKind.Number } step]
            ? row([index], (menu, at) => menu.QueuePress(at, Math.Sign((int)step.AsNumber())))
            : row(arguments, static (menu, index) => menu.QueuePress(index)));
        Requests.Install([Player]);
    }

    private OverlayMenu? _menu;
    private OverlayPage? _publishedPage;
    private int _pageRevision;

    private string? row(IReadOnlyList<LumenHostValue> arguments, Action<OverlayMenu, int> action)
    {
        if (arguments is not [{ Kind: LumenHostValueKind.Number } index])
            return "takes an item index";
        // Until the movie redraws, its row numbers belong to the previous page.
        if (Answered >= _pageRevision && _menu is { IsOpen: true } menu && ReferenceEquals(menu.Page, _publishedPage))
            action(menu, (int)index.AsNumber());
        return null;
    }

    /// <summary>The movie asked for every section at once (from the next opening).</summary>
    public bool Sidebar { get; private set; }

    /// <summary>The menu as it stands; closed, the movie shows nothing (page.depth 0).</summary>
    public void Show(OverlayMenu menu, int seconds = 0)
    {
        _menu = menu;
        Hidden = !menu.IsOpen;
        if (menu.Page is not { } page)
        {
            Changed("closed");
            Player.Publish("page.depth", LumenHostValue.FromNumber(0));
            return;
        }
        var rows = page.Rows();
        var values = rows.Select(static row => row.Value?.Invoke()?.Replace("{", "").Replace("}", "")).ToArray();
        var selected = menu.SelectedRow;
        var title = page.Title();
        var message = page.Body?.Invoke() is { } body ? string.Join('\n', body.Select(static line => line.Text)) : page.Message?.Invoke();
        Changed($"{seconds}|{menu.Depth}|{title}|{selected}|{menu.Editing}|{message}|{string.Join('|', rows.Select((row, index) => row.Label + "=" + values[index]))}");
        if (!ReferenceEquals(page, _publishedPage))
            (_publishedPage, _pageRevision) = (page, Revision);
        Player.Publish("page.depth", LumenHostValue.FromNumber(menu.Depth));
        Player.Publish("page.layout", LumenHostValue.FromString(rows.Any(static row => row.Header) ? "sidebar" : "pages"));
        Player.Publish("page.title", LumenHostValue.FromString(title));
        Player.Publish("page.seconds", seconds > 0 ? LumenHostValue.FromNumber(seconds) : LumenHostValue.Undefined);
        Player.Publish("page.message", message is null ? LumenHostValue.Undefined : LumenHostValue.FromString(message));
        Player.Publish("page.centred", LumenHostValue.FromBoolean(page.Centred));
        Player.Publish("item.count", LumenHostValue.FromNumber(rows.Length));
        Player.Publish("item.selected", LumenHostValue.FromNumber(selected));
        Player.Publish("item.editing", LumenHostValue.FromBoolean(menu.Editing));
        var groups = 0;
        for (var index = 0; index < rows.Length; index++)
        {
            var row = rows[index];
            Player.PublishItem("item.label", index, LumenHostValue.FromString(row.Label));
            Player.PublishItem("item.value", index, values[index] is { } value ? LumenHostValue.FromString(value) : LumenHostValue.Undefined);
            Player.PublishItem("item.kind", index, LumenHostValue.FromString(row.Header ? "header" : row.Step is not null ? "option"
                : row.Enter is not null ? "command" : "info"));
            Player.PublishItem("item.changed", index, LumenHostValue.FromBoolean(row.IsDefault is { } isDefault && !isDefault()));
            Player.PublishItem("item.alert", index, LumenHostValue.FromBoolean(row.Colour?.Invoke() == OverlayMenu.Red));
            Player.PublishItem("item.hint", index, LumenHostValue.FromString(row.Hint));
            if (!row.Header)
                continue;
            Player.PublishItem("group.label", groups, LumenHostValue.FromString(row.Label));
            Player.PublishItem("group.item", groups, LumenHostValue.FromNumber(index));
            groups++;
        }
        Player.Publish("group.count", LumenHostValue.FromNumber(groups));
    }
}
