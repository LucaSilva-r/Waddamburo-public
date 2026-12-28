using Waddamburo.Game.Sound;

namespace Waddamburo.Skins.Green.Sound;

/// <summary>
/// The game's sounds as its movies and screens ask for them (bank cues, bgm/nub tracks), played by the engine's
/// <see cref="ISoundPlayer"/>.
/// </summary>
public sealed class GreenSounds(GreenSoundSet set, ISoundPlayer player)
{
    public GreenSoundSet Set { get; } = set;

    public ISoundPlayer Player { get; } = player;

    /// <summary>Plays a bank cue: VO_ banks on the voice bus (replacing the current voice), others as menu sounds.</summary>
    public void Play(string bank, int cue, SoundBus? bus = null, bool loop = false, bool trace = true) =>
        Player.Play(new(Set.Cue(bank, cue), bus ?? GreenSoundSet.BusOf(bank)), loop, trace);

    /// <summary>Starts a bgm/nub track; null when it is unavailable.</summary>
    public SoundHandle? PlayMusic(string name, bool loop) => Player.PlayMusic(Set.Music(name), loop);

    /// <summary>Every cue of <paramref name="bank"/> still sounding stops.</summary>
    public void StopBank(string bank) => Player.StopFile(Set.Cue(bank, 0).Path);

    public void StopVoice() => Player.StopVoice();

    public bool IsPlaying(SoundHandle? handle) => Player.IsPlaying(handle);

    public void Stop(SoundHandle? handle, TimeSpan? fade = null) => Player.Stop(handle, fade);
}
