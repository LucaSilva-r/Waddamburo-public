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
}
