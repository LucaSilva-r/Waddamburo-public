using Waddamburo.Catalog;
using Waddamburo.App.Audio;
using Waddamburo.App.Gameplay;
using Waddamburo.Game.Sound;

namespace Waddamburo.App.Tests;

public sealed class GameplaySoundsTests
{
    private sealed class RecordingSet : ISoundSet
    {
        public IReadOnlyList<string> Tones => [];
        public List<SoundRequest> Requests { get; } = [];

        public IReadOnlyList<SoundCue> Describe(SoundRequest request)
        {
            Requests.Add(request);
            return []; // No audio device or sound bank needed.
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void OnlyTheLiveDrumSoundsAndItUsesItsOwnToneInTheCentre(int local)
    {
        var set = new RecordingSet();
        var sounds = new GameplaySounds(null!, set) { Tones = [4, 7], Panning = true };
        var other = 1 - local;
        sounds.PrepareDrums(true, other);
        sounds.PlayDrum(other, true);
        sounds.Play(other, GameplaySoundEvent.Combo, 50);
        sounds.PlayDrum(local, true);
        sounds.Play(local, GameplaySoundEvent.Combo, 100);
        sounds.Play(null, GameplaySoundEvent.SongFinished);
        var tone = sounds.Tones[local];
        Assert.Equal([new SoundRequest("drum.don", null, tone), new SoundRequest("drum.ka", null, tone),
            new SoundRequest("combo.voice", null, tone, 100), new SoundRequest("song.finished", null, 4)], set.Requests);

        sounds.PrepareDrums(true);
        sounds.Play(other, GameplaySoundEvent.Combo, 50);
        Assert.Contains(new SoundRequest("combo.voice", other, sounds.Tones[other], 50), set.Requests);
    }

    [Fact]
    public void ASongsVoicesAreAskedForAheadUpToTheComboItCanReach()
    {
        var set = new RecordingSet();
        var sounds = new GameplaySounds(null!, set) { Tones = [0, 0], Panning = true };
        sounds.PrepareSong([(TaikoCourse.Oni, 250), (TaikoCourse.Easy, 45)], static (course, combo) =>
            combo is 50 || combo % 100 == 0 || combo is 10 or 30 && course == TaikoCourse.Easy);
        Assert.Equal([(0, 50), (0, 100), (0, 200), (1, 10), (1, 30)], set.Requests.Where(static request => request.Name == "combo.voice")
            .Select(static request => (request.Side!.Value, request.Variant)));
        Assert.Contains(set.Requests, static request => request is { Name: "banner.fullCombo", Side: 1, Variant: 1 });
    }
}
