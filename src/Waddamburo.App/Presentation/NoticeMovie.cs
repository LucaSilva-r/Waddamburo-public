using Waddamburo.Game.Flow;
using Waddamburo.Game.Scenes;
using Waddamburo.Lumen.Provider;
using Waddamburo.Lumen.Rendering;
using Waddamburo.Lumen.Runtime;
using Waddamburo.Platform.Sdl.Rendering;

namespace Waddamburo.App.Presentation;

/// <summary>
/// The skin's notices movie (indicator/notices): <see cref="NoticeOverlay"/> decides what shows, this publishes it
/// (scope notices) and the movie draws it, answering each inbox.revision with inbox.drawn.
/// </summary>
internal sealed class NoticeMovie(LumenGameSceneInstance scene, Func<LumenRenderSnapshot, IEnumerable<RenderQuad>> compose)
    : SkinOverlayMovie(scene, compose, "notices", "inbox.revision", "inbox.drawn", "notices")
{
    private LumenPlayer player => Player;

    public sealed record Card(string Text, string From, string Severity, double Shown = 1);

    public sealed record Task(string Title, double? Progress, string State);

    /// <summary>What shows now; a change of anything but the toasts' fades is a new revision.</summary>
    public void Show(bool open, string title, string hint, string empty, IReadOnlyList<Card> listed, IReadOnlyList<Card> toasts, IReadOnlyList<Task> tasks,
        int selected, string clearAll)
    {
        Changed($"{open}|{selected}|{string.Join('|', listed.Select(static card => card.Text))}|{string.Join('|', toasts.Select(static card => card.Text))}|"
            + string.Join('|', tasks.Select(static task => task.Title + task.State)));
        player.Publish("inbox.open", LumenHostValue.FromBoolean(open));
        player.Publish("inbox.title", LumenHostValue.FromString(title));
        player.Publish("inbox.hint", LumenHostValue.FromString(hint));
        player.Publish("inbox.empty", LumenHostValue.FromString(empty));
        player.Publish("inbox.selected", LumenHostValue.FromNumber(selected));
        player.Publish("inbox.clearAll", LumenHostValue.FromString(clearAll));
        cards("inbox", listed);
        cards("toast", toasts);
        for (var index = 0; index < toasts.Count; index++)
            player.PublishItem("toast.shown", index, LumenHostValue.FromNumber(toasts[index].Shown));
        player.Publish("task.count", LumenHostValue.FromNumber(tasks.Count));
        for (var index = 0; index < tasks.Count; index++)
        {
            player.PublishItem("task.title", index, LumenHostValue.FromString(tasks[index].Title));
            player.PublishItem("task.progress", index, tasks[index].Progress is { } progress ? LumenHostValue.FromNumber(progress) : LumenHostValue.Undefined);
            player.PublishItem("task.state", index, LumenHostValue.FromString(tasks[index].State));
        }
    }

    private void cards(string list, IReadOnlyList<Card> shown)
    {
        player.Publish(list + ".count", LumenHostValue.FromNumber(shown.Count));
        for (var index = 0; index < shown.Count; index++)
        {
            player.PublishItem(list + ".text", index, LumenHostValue.FromString(shown[index].Text));
            player.PublishItem(list + ".from", index, LumenHostValue.FromString(shown[index].From));
            player.PublishItem(list + ".severity", index, LumenHostValue.FromString(shown[index].Severity));
        }
    }

}
