using Waddamburo.App.Presentation;

namespace Waddamburo.App.Tests;

public sealed class FolderArtPainterTests
{
    [Theory]
    [InlineData("パズル＆ドラゴンズ×太鼓の達人 コラボキャンペーン", new[] { "パズル＆ドラゴンズ×太鼓の達人", "コラボキャンペーン" })]
    [InlineData("課題曲", new[] { "課題曲" })]
    [InlineData("My favourite songs", new[] { "My favourite songs" })]
    [InlineData("", new[] { "" })]
    public void ALongBannerNameTakesTwoLines(string name, string[] lines) => Assert.Equal(lines, FolderArtPainter.BannerLines(name));
}
