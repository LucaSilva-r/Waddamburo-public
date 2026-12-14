using Waddamburo.Game;

namespace Waddamburo.Skins.Green.Patching;

/// <summary>
/// Lets the host fill the ranking panels late. RankingView asks for a song's rankings once, in SetMusicInfo (GetMusic_Ranking:
/// the answers are taken only during that call); the online boards may arrive after it. A script appended to its class
/// record keeps each view and the info it was given, and <c>RankingView.wdRefresh()</c> asks again for every view
/// (SetMusicInfo returns early on a hidden one).
/// </summary>
public static class SongSelectRankingPatch
{
    private const string Script = """
        var rv = _global.RankingView;
        if (rv != undefined && rv.prototype.wdBaseSetMusicInfo == undefined)
        {
            rv.wdViews = [];
            var p = rv.prototype;
            p.wdBaseSetMusicInfo = p.SetMusicInfo;
            p.SetMusicInfo = function(info)
            {
                var views = _global.RankingView.wdViews;
                var known = false;
                for (var i = 0; i < views.length; i++)
                    if (views[i] == this)
                        known = true;
                if (!known)
                    views.push(this);
                this.wdInfo = info;
                return this.wdBaseSetMusicInfo(info);
            };
            rv.wdRefresh = function()
            {
                var views = _global.RankingView.wdViews;
                for (var i = 0; i < views.length; i++)
                    if (views[i].wdInfo != undefined)
                        views[i].wdBaseSetMusicInfo(views[i].wdInfo);
            };
        }
        """;

    /// <summary>Patches a song select movie <paramref name="content"/> that has Green's ranking panels.</summary>
    public static void Apply(LumenMovieContent content)
    {
        ArgumentNullException.ThrowIfNull(content);
        // RankingView's class record: the one defining SetRankDispTypeFromCourse.
        if (!ClassScript.Append(content, new LumenMovieEditor(content), ["SetRankDispTypeFromCourse", "RankingView"], Script, "song-select-ranking.as"))
            Console.Error.WriteLine($"Warning LUMEN_PATCH: {content.Name} has no RankingView class; rankings fetched late show on the next visit.");
    }
}
