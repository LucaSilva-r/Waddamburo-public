using Waddamburo.Formats.Audio;
using Waddamburo.Platform.Sdl.Media;

namespace Waddamburo.App.Audio;

/// <summary>A .nus3bank's tone as a clip: its header says where it loops, its pitch, pan, delay and gain; the decoder reports none.</summary>
internal static class BankTones
{
    public static AudioClip Decode(string path, Nus3BankTone tone, SdlAudioFormat format)
    {
        var clip = AudioClip.Load(path, format, TimeSpan.FromMinutes(2), sourceStreamIndex: tone.Subsong);
        if (tone.Loop && clip.LoopRegion is null && tone.LoopEndSample > tone.LoopStartSample && tone.SampleRate > 0)
        {
            var scale = (double)format.SampleRate / tone.SampleRate;
            var start = (int)Math.Round(tone.LoopStartSample * scale);
            var end = Math.Min(clip.FrameCount, (int)Math.Round(tone.LoopEndSample * scale));
            if (start >= 0 && end > start)
                clip = clip.WithLoopRegion(new AudioLoopRegion(start, end));
        }
        // A loop starts late once: only the sound itself comes round again, not the silence before it.
        if (tone.Loop && tone.Delay > TimeSpan.Zero && clip.LoopRegion is null)
            clip = clip.WithLoopRegion(new AudioLoopRegion(0, clip.FrameCount));
        return clip
            .WithPitch((int)MathF.Round(tone.PitchCents))
            .WithPan(tone.PanDegrees)
            .WithLeadingSilence(tone.Delay)
            .WithGain(tone.Gain);
    }
}
