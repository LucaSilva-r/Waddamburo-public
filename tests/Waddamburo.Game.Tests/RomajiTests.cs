using Waddamburo.Game.SongSelect;

namespace Waddamburo.Game.Tests;

public sealed class RomajiTests
{
    [Theory]
    [InlineData("きたさいたま２０００", "kitasaitama2000")]
    [InlineData("きたさいたま２０００", "kita saitama")]
    [InlineData("ゴーストルール", "gosutoruru")]
    [InlineData("ちっちゃな", "chitchana")]
    [InlineData("しゃんぷー", "shanpu")]
    [InlineData("じゃんけん", "janken")]
    [InlineData("ファミリー", "famiri")]
    [InlineData("つけまつける", "tsukematsukeru")]
    [InlineData("つけまつける", "tukematukeru")]
    public void TypedRomajiFindsKana(string title, string query) =>
        Assert.All(query.Split(' '), word => Assert.Contains(Romaji.Fold(word), Romaji.Fold(Romaji.FromKana(title))));

    [Theory]
    [InlineData("しゃんぷー", "shanpu")]
    [InlineData("チルノのパーフェクトさんすう教室", "chirunonopafekutosansuu教室")]
    [InlineData("ファミリー ツアー", "famiri tsua")]
    [InlineData("【Té】 Trust・Last!", "te trustlast")]
    [InlineData("ＡＢＣ じゃんけん time", "abc janken time")]
    [InlineData("!?", "!?")]
    public void TitlesAreFiledByTheirRomaji(string title, string key) => Assert.Equal(key, Romaji.SortKey(title));

    [Fact]
    public void KanjiAndLatinStayAsWritten() => Assert.Equal("千本桜 senbonzakura", Romaji.FromKana("千本桜 Senbonzakura"));
}
