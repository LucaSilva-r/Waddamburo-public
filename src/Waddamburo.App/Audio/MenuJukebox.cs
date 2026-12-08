using Waddamburo.Game.SongSelect;

namespace Waddamburo.App.Audio;

/// <summary>
/// The main menu's music player (osu!'s): random songs of the libraries from their preview points, one after another;
/// the media keys pause, skip and go back. Play takes the song along to Song Select (the cursor on it, still playing).
/// </summary>
internal sealed class MenuJukebox(SongPreviewController previews, Func<IEnumerable<SongSelectCategory>> categories)
{
    private readonly object _gate = new();
    // ponytail: the songs played this menu visit, for Previous; never trimmed (a visit plays a handful).
    private readonly List<(SongSelectSong Song, string Category)> _history = [];
    private int _at = -1;

    /// <summary>The menu is up: its music plays (the song playing already plays on).</summary>
    public bool Active { get; private set; }

    /// <summary>The song playing now; null when none.</summary>
    public SongSelectSong? Song
    {
        get
        {
            lock (_gate)
                return _at >= 0 ? _history[_at].Song : null;
        }
    }

    /// <summary>The folder the song playing now is listed in (a genre, an osu! group); null when none plays.</summary>
    public string? Category
    {
        get
        {
            lock (_gate)
                return _at >= 0 ? _history[_at].Category : null;
        }
    }

    // Every song Song Select can list with audio, once, with the first folder listing it.
    private List<(SongSelectSong Song, string Category)> songs() => [.. categories()
        .SelectMany(static category => category.Songs.Select(song => (Song: song, Category: category.Name)))
        .Where(static entry => entry.Song.Descriptor.AudioAsset is not null)
        .DistinctBy(static entry => entry.Song.Descriptor.Key)];

    public bool Paused => previews.Paused;

    public void Start()
    {
        Active = true;
        previews.Next = next;
        lock (_gate)
        {
            _history.Clear();
            _at = -1;
            // Back from Song Select with its preview on: that song is the first.
            if (previews.NowPlaying() is { } playing && songs().FirstOrDefault(entry => entry.Song.Descriptor.Key == playing.Song) is { Song: not null } song)
            {
                _history.Add(song);
                _at = 0;
                return;
            }
        }
        previews.SetPreview(next());
    }

    /// <summary>The menu closes: the song plays to its end no further (null: silence; else it plays on).</summary>
    public void Stop(bool keepPlaying)
    {
        Active = false;
        previews.Next = null;
        if (!keepPlaying)
            previews.Silence();
    }

    public void Press(Platform.Sdl.SdlMediaKey key)
    {
        if (!Active)
            return;
        switch (key)
        {
            case Platform.Sdl.SdlMediaKey.PlayPause:
                if (Song is null)
                    previews.SetPreview(next());
                else
                    previews.TogglePause();
                break;
            case Platform.Sdl.SdlMediaKey.Next:
                previews.SetPreview(next());
                break;
            case Platform.Sdl.SdlMediaKey.Previous:
                previews.SetPreview(previous());
                break;
        }
    }

    // The next song: forward in the history after a Previous, else a random one (not the one just played).
    private SongPreviewRequest? next()
    {
        lock (_gate)
        {
            if (_at + 1 < _history.Count)
                return request(_history[++_at]);
            var playable = songs();
            if (_at >= 0 && playable.Count > 1)
                playable.RemoveAll(entry => entry.Song.Descriptor.Key == _history[_at].Song.Descriptor.Key);
            if (playable.Count == 0)
                return null;
            _history.Add(playable[Random.Shared.Next(playable.Count)]);
            _at = _history.Count - 1;
            return request(_history[_at]);
        }
    }

    private SongPreviewRequest? previous()
    {
        lock (_gate)
            return _at > 0 ? request(_history[--_at]) : _at == 0 ? request(_history[0]) : null;
    }

    private static SongPreviewRequest request((SongSelectSong Song, string Category) entry) =>
        new(entry.Song.Descriptor.Key, entry.Song.Descriptor.AudioAsset!, entry.Song.Descriptor.PreviewStart ?? TimeSpan.Zero);
}
