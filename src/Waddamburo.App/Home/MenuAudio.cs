using Waddamburo.Game.Flow;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Home;

/// <summary>Where the game is, for the volumes on top of the master one: the attract (with its demo plays), the menus, or a song.</summary>
internal enum MenuVolumeScope { Song, Menus, Attract }

/// <summary>
/// The home menu's sound: the player's volume settings on the mixer, the menus' music held while the menu is open,
/// and the attract muted under it.
/// </summary>
internal sealed class MenuAudio(AudioEngine? audio, GameSounds? sounds, Action<bool> muteSkinAttract)
{
    private bool _menuMusicHeld;
    private ArcadeSettings? _settings;
    private MenuVolumeScope _scope;

    /// <summary>Which of the menus' own volumes applies now (re-applied on a change).</summary>
    public void Scope(MenuVolumeScope scope)
    {
        if (_scope == scope) return;
        _scope = scope;
        if (_settings is { } settings)
            Apply(settings);
    }

    /// <summary>Volumes (percent) on a curve that sounds even: half way is about a quarter of the level.</summary>
    public void Apply(ArcadeSettings settings)
    {
        _settings = settings;
        if (audio?.Mixer is not { } mixer) return;
        mixer.MasterVolume = Environment.GetCommandLineArgs().Contains("--skin-muted") ? 0 : level(settings.MasterVolume);
        foreach (var bus in (AudioBus[])[AudioBus.Bgm, AudioBus.Preview, AudioBus.DrumHit, AudioBus.MenuSound, AudioBus.Coin, AudioBus.Voice])
            mixer.SetBusGain(bus, Gain(settings, _scope, bus));
        if (sounds is not null)
        {
            sounds.Gameplay.Panning = settings.StereoPanning;
            // The demo play's drums share the players' bus, so they carry the attract volume themselves.
            sounds.Gameplay.DrumVolume = _scope == MenuVolumeScope.Attract ? level(settings.AttractVolume) : 1;
        }
    }

    private static float level(int percent) => percent * percent / 10000f;

    /// <summary>
    /// A bus's level under the master volume. The menu and attract volumes leave the drums alone: the player's own hits
    /// (and the tone board's previews) keep the drum volume. The attract volume leaves the coins alone too.
    /// </summary>
    internal static float Gain(ArcadeSettings settings, MenuVolumeScope scope, AudioBus bus)
    {
        var place = scope switch
        {
            MenuVolumeScope.Attract when bus != AudioBus.Coin => level(settings.AttractVolume),
            MenuVolumeScope.Menus => level(settings.MenuVolume),
            _ => 1,
        };
        return bus switch
        {
            AudioBus.DrumHit => level(settings.DrumVolume),
            AudioBus.Bgm or AudioBus.Preview => place * level(settings.MusicVolume),
            AudioBus.Voice => place * level(settings.VoiceVolume),
            _ => place * level(settings.EffectsVolume),
        };
    }

    /// <summary>The entry's and Song Select's music and preview hold while their menu is open.</summary>
    public void HoldMenuMusic(bool held)
    {
        if (audio is null || _menuMusicHeld == held) return;
        _menuMusicHeld = held;
        audio.Mixer.SetBusPaused(AudioBus.Bgm, held);
        audio.Mixer.SetBusPaused(AudioBus.Preview, held);
    }

    /// <summary>
    /// The attract (and its demo play) goes on silent under the menu: its music, voices and drums. The menu's own
    /// sounds (drum and effect buses) still sound.
    /// </summary>
    public void MuteAttract(bool muted)
    {
        if (sounds is not null)
            sounds.Gameplay.Muted = muted;
        muteSkinAttract(muted);
        if (audio is null) return;
        foreach (var bus in (AudioBus[])[AudioBus.Bgm, AudioBus.Preview, AudioBus.Voice])
            audio.Mixer.SetBusMuted(bus, muted);
    }
}
