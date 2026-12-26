using Waddamburo.Catalog;
using Waddamburo.Game.Sound;

namespace Waddamburo.App.Audio;

/// <summary>
/// A song's sounds, asked of the skin by name: the drums' hit sounds in each player's tone and the event sounds
/// (combo voices, banners, balloons, kusudama, Waiwai's cut-ins and rare note, the song's end). The rules of when a
/// sound plays (muted demo, AI-don's silent lane, roll voices off) are here; which sound it is, the skin's.
/// </summary>
internal sealed class GameplaySounds(SoundBank bank, ISoundSet set)
{
    private static readonly string[] NoteVoices = ["roll.voice", "balloon.popped", "kusudama.popped"];

    private readonly Dictionary<SoundRequest, IReadOnlyList<SoundCue>> _described = [];

    /// <summary>Waiwai gameplay plays its own drum tone.</summary>
    // ponytail: Waiwai song select's tone choice (AssignTone / RequestToneSE) is not offered yet.
    public bool Waiwai { get; set; }

    // A replay or AI opponent leaves only the live drum audible.
    private int? _silentLane;

    /// <summary>
    /// Per player (lane 0/1; one player is 0): Don-chan's roll and balloon shout is off, as on normal
    /// and up (the game's rule; only easy keeps it). Every other voice plays on every course.
    /// </summary>
    public bool[] RollVoicesOff { get; set; } = [];

    /// <summary>False: two players' sounds are centred and shared (one of each at a time).</summary>
    public bool Panning { get; set; } = true;

    /// <summary>Each lane's drum sound (an index of the skin's tones); one player is lane 0.</summary>
    public int[] Tones { get; set; } = [];

    /// <summary>Silent (the attract's demo play under the menu).</summary>
    public bool Muted { get; set; }

    /// <summary>The song's own drum hits, on top of the drum volume (the attract's demo play: the attract volume).</summary>
    public float DrumVolume { get; set; } = 1;

    // A lane's request: its side when two players' sounds are kept apart, its player's tone.
    private SoundRequest request(string name, int? lane, int variant = 0) =>
        new(name, Panning && _silentLane is null ? lane : null, Tones.ElementAtOrDefault(lane ?? 0), variant, Waiwai ? "waiwai" : null);

    private IReadOnlyList<SoundCue> describe(SoundRequest request)
    {
        if (!_described.TryGetValue(request, out var cues))
            _described[request] = cues = set.Describe(request);
        return cues;
    }

    public bool[] MuteVoices { get; set; } = [];

    private void play(SoundRequest request, int? lane = null)
    {
        foreach (var cue in describe(request))
            if (cue.Bus != SoundBus.Voice || !MuteVoices.ElementAtOrDefault(lane ?? 0))
                bank.Play(cue, cue.Bus == SoundBus.Drum ? DrumVolume : 1);
    }

    public void PrepareDrums(bool twoPlayers = false, int? silentLane = null)
    {
        _silentLane = silentLane;
        // Preload the centred cue in the live drum's tone, even when the player is on the right.
        // Local multiplayer can switch panning in the pause menu.
        int?[] lanes = silentLane is { } other ? [1 - other] : twoPlayers ? [0, 1, null] : [null];
        foreach (var lane in lanes)
            foreach (var name in new[] { "drum.don", "drum.ka" })
            {
                var tone = Tones.ElementAtOrDefault(lane ?? 0);
                foreach (var cue in describe(new(name, silentLane is null ? lane : null, tone, 0, Waiwai ? "waiwai" : null)))
                    bank.Preload(cue.Source);
            }
    }

    /// <summary>
    /// Decodes what else each lane's song can ask for, the voices of the combos it can reach included: decoded at its
    /// first play, a voice came late (a program started per sound for Nijiiro's).
    /// </summary>
    public void PrepareSong(IReadOnlyList<(TaikoCourse Course, int Notes)> lanes, Func<TaikoCourse, int, bool> callsCombo)
    {
        var sources = new List<SoundSource>();
        for (var index = 0; index < lanes.Count; index++)
        {
            int? lane = lanes.Count == 2 ? index : null;
            if (silent(lane))
                continue;
            var requests = NoteVoices.Select(name => request(name, lane))
                .Concat(Enumerable.Range(1, Math.Min(lanes[index].Notes, 5000) / 10).Select(static ten => ten * 10)
                    .Where(combo => callsCombo(lanes[index].Course, combo)).Select(combo => request("combo.voice", lane, combo)))
                .Concat([request("kusudama.failed", lane), request("banner.fail", lane), request("banner.clear", lane),
                    request("banner.fullCombo", lane), request("banner.fullCombo", lane, 1)]);
            sources.AddRange(requests.SelectMany(describe).Select(static cue => cue.Source));
        }
        if (sources.Count > 0)
            bank.PreloadInTurn(sources);
    }

    private bool silent(int? lane) => Muted || _silentLane is { } other && lane == other;

    public void PlayDrum(int? lane, bool don)
    {
        if (!silent(lane))
            play(request(don ? "drum.don" : "drum.ka", lane));
    }

    /// <summary><paramref name="lane"/> is null for one player; two players: 0 left, 1 right.</summary>
    public void Play(int? lane, GameplaySoundEvent sound, int combo = 0)
    {
        if (silent(lane)) return;
        var name = sound switch
        {
            GameplaySoundEvent.LongNoteStarted => RollVoicesOff.ElementAtOrDefault(lane ?? 0) ? null : "roll.voice",
            GameplaySoundEvent.BalloonPopped => "balloon.popped",
            GameplaySoundEvent.KusudamaPopped => "kusudama.popped",
            GameplaySoundEvent.KusudamaFailed => "kusudama.failed",
            GameplaySoundEvent.Combo => "combo.voice",
            GameplaySoundEvent.FailBanner => "banner.fail",
            GameplaySoundEvent.ClearBanner => "banner.clear",
            GameplaySoundEvent.FullComboBanner => "banner.fullCombo",
            GameplaySoundEvent.RareHit => "waiwai.rare",
            GameplaySoundEvent.WaiwaiStart => "waiwai.start",
            GameplaySoundEvent.SynchroCutIn => "waiwai.synchro",
            GameplaySoundEvent.SoloCutIn => "waiwai.solo",
            GameplaySoundEvent.SongFinished => "song.finished",
            // The controllers' rumble (GameShell), not a sound.
            GameplaySoundEvent.BigHit or GameplaySoundEvent.DonHit or GameplaySoundEvent.KaHit or GameplaySoundEvent.LongDonHit
                or GameplaySoundEvent.LongKaHit or GameplaySoundEvent.BigLongHit => null,
            _ => throw new ArgumentOutOfRangeException(nameof(sound)),
        };
        if (name is null)
            return;
        // The rare note's sound is the player who hit it, panned or not.
        play(sound == GameplaySoundEvent.RareHit ? new(name, null, 0, lane ?? 0) : request(name, lane, combo), lane);
    }
}
