using Waddamburo.App.Presentation;
using Waddamburo.Services.Online;

namespace Waddamburo.App.Tests;

public sealed class NoticeOverlayTests
{
    // With the notifications off a library left out, or a song that can't start, still says so.
    [Theory]
    [InlineData(NoticeSource.Local, NoticeSeverity.Critical, true)]
    [InlineData(NoticeSource.Local, NoticeSeverity.Warning, false)]
    [InlineData(NoticeSource.System, NoticeSeverity.Critical, false)]
    public void OnlyThisGamesOwnProblemsShowWithTheNotificationsOff(NoticeSource source, NoticeSeverity severity, bool shows)
    {
        var notice = new Notice("one", source, severity, "text", DateTimeOffset.UnixEpoch);
        Assert.Equal(shows, NoticeOverlay.Urgent(notice));
        Assert.Equal(shows ? 15 : 6, NoticeOverlay.TimeOf(notice).TotalSeconds);
    }
}
