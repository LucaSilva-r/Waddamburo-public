namespace Waddamburo.Skins.Nijiiro.Lua;

/// <summary>
/// Audio playback sink for Nijiiro's Lua <c>Sound</c> host API.
/// </summary>
public interface INijiiroSoundSink
{
    // Sinks that resolve cues on demand have no pending bank loads.
    void LoadBank(string bank) { }
    void UnloadBank(string bank) { }
    bool LoadedBankAll() => true;
    void PlaySound(string bank, string tone, int slot);
    void StopSlot(int slot);
    void StopBank(string bank);
    bool IsPlayingSlot(int slot);
    bool IsPlayingBank(string bank);
    void SetVolumeSlot(int slot, float db, int fadeMs);
    void PlayBgm(string bank, string? tone);
    void PlayBgmSongSelect(string bank);
    void StopBgm(int fadeMs);
    bool IsPlayingBgm();
    void StopAll();
}
