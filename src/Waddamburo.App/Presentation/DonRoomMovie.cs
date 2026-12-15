using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's Don-chan room movie (indicator/don): <see cref="Flow.DonRoomOverlay"/> keeps the editor, its cursor and
/// the input; this publishes what shows (scope don) and the movie draws it, answering each don.revision with
/// don.drawn. The pointer comes back as don.press; don.window says which items the movie's cards show, so their
/// pictures go into the cards' art slots (card clips c0, c1, ...).
/// </summary>
internal sealed class DonRoomMovie : SkinOverlayMovie
{
    public sealed record Item(string Name, string State);

    public sealed record Page(string Title, string? Message, IReadOnlyList<string> Parts, int Part, bool OnTabs, int Cursor,
        IReadOnlyList<Item> Items, string PlayerName, string PlayerTitle, IReadOnlyList<(string Key, string Text)> Hints);

    public DonRoomMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
        : base(scene, compose, "don", "don.revision", "don.drawn", "Don-chan room")
    {
        Requests.Handle("don.press", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Text } part, ..] || part.AsString() is not ("close" or "tab" or "item"))
                return "don.press takes close, tab or item (and an index)";
            Pressed?.Invoke(part.AsString(), arguments is [_, { Kind: LumenHostValueKind.Number } index] ? (int)index.AsNumber() : 0);
            return null;
        });
        Requests.Handle("don.window", arguments =>
        {
            if (arguments is not [{ Kind: LumenHostValueKind.Number } first, { Kind: LumenHostValueKind.Number } count] || count.AsNumber() is < 0 or > 64)
                return "don.window takes the first item shown and how many cards show (up to 64)";
            Window = ((int)first.AsNumber(), (int)count.AsNumber());
            return null;
        });
        Requests.Install([Player]);
    }

    /// <summary>don.press(part, index): the room takes it at its next tick.</summary>
    public Action<string, int>? Pressed { get; set; }

    /// <summary>The items the cards show: card i shows item First + i.</summary>
    public (int First, int Count) Window { get; private set; }

    public bool PointerOverButton => Scene.Player.PointerOverButton;

    public void SendPointer(IEnumerable<LumenPointerEvent> events)
    {
        foreach (var input in events)
            Scene.Player.SendPointer(input);
    }

    /// <summary>Card <paramref name="card"/>'s picture (null: none, the card shows its name only).</summary>
    public void Art(int card, LumenNativeSurfaceKey? art)
    {
        if (art is { } surface)
            Player.SetNativeFill($"c{card}/art", surface);
        else
            Player.RemoveNativeFill($"c{card}/art");
    }

    public void Show(Page page)
    {
        Changed($"{page.Message}|{page.Part}|{page.OnTabs}|{page.Cursor}|{page.Items.Count}|{page.PlayerTitle}|"
            + string.Join('|', page.Items.Select(static item => item.State)) + string.Join('|', page.Hints));
        Player.Publish("don.title", LumenHostValue.FromString(page.Title));
        Player.Publish("don.message", page.Message is { } message ? LumenHostValue.FromString(message) : LumenHostValue.Undefined);
        Player.Publish("don.playerName", LumenHostValue.FromString(page.PlayerName));
        Player.Publish("don.playerTitle", LumenHostValue.FromString(page.PlayerTitle));
        Player.Publish("don.partCount", LumenHostValue.FromNumber(page.Parts.Count));
        for (var index = 0; index < page.Parts.Count; index++)
            Player.PublishItem("don.partName", index, LumenHostValue.FromString(page.Parts[index]));
        Player.Publish("don.part", LumenHostValue.FromNumber(page.Part));
        Player.Publish("don.onTabs", LumenHostValue.FromBoolean(page.OnTabs));
        Player.Publish("don.cursor", LumenHostValue.FromNumber(page.Cursor));
        Player.Publish("don.itemCount", LumenHostValue.FromNumber(page.Items.Count));
        for (var index = 0; index < page.Items.Count; index++)
        {
            Player.PublishItem("don.itemName", index, LumenHostValue.FromString(page.Items[index].Name));
            Player.PublishItem("don.itemState", index, LumenHostValue.FromString(page.Items[index].State));
        }
        Player.Publish("don.hintCount", LumenHostValue.FromNumber(page.Hints.Count));
        for (var index = 0; index < page.Hints.Count; index++)
        {
            Player.PublishItem("don.hintKey", index, LumenHostValue.FromString(page.Hints[index].Key));
            Player.PublishItem("don.hintText", index, LumenHostValue.FromString(page.Hints[index].Text));
        }
    }
}
