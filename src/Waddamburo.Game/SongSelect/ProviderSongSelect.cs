using Waddamburo.Game.Flow;
using Waddamburo.Lumen.Runtime;

namespace Waddamburo.Game.SongSelect;

/// <summary>
/// Song Select over its session: a movie that walks the library tree through select requests (Waddamburo's skins,
/// Green's rewritten song select).
/// </summary>
public sealed class ProviderSongSelect(SongSelectSession session) : ISongSelectScreen, ILumenHostBinding, IDisposable
{
    private bool _attached;

    /// <summary>A movie with an entrance animation signals select.ready after its title appears.</summary>
    public bool WaitForTitle { get; set; }

    public SongSelectSession Session => session;

    public SongSelectCatalogView Catalog => session.Catalog;

    public long CatalogRevision => session.Catalog.Revision;

    public void Attach(LumenPlayer movie) => _attached = true;

    public void Install(LumenHostContext context)
    {
    }

    public bool OwnReady() => _attached;

    public ISongSelectScroll? Scroll => null;

    public SongSelectSong? SongUnderCursor => session.CourseSelectSong
        ?? (session.Catalog.TryGetSong(session.StartCategory, session.StartSong, out var song) ? song : null);

    public int SupportLevel => 0;

    public int[] ShownSupportCounts => [0, 0, 0, 0];

    public bool Reloading { get; set; }

    public void ShowPartner(int? side)
    {
    }

    // Our movie's options are the engine's already (TaikoGuest.Options).
    public void KeepOptions()
    {
    }

    /// <summary>The song currently highlighted in the list (for RememberCurrentSong outside course select).</summary>
    public (int Category, int Song)? ListSong { get; set; }

    public void RememberCurrentSong()
    {
        if ((session.CourseSelectSong is not null ? session.CourseSelect : ListSong) is { } at)
            session.Remember(at.Category, at.Song);
    }

    public (SongSelectSong Song, bool Added)? ToggleFavourite() => null;

    public void Dispose()
    {
        session.Timer.Stop();
        session.RecordPick();
        // A reload (library, grouping, order, search) keeps the music playing.
        if (!Reloading)
            session.StopMusic();
    }
}
