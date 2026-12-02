// menu-glass-v2: Multi-layered modern translucent UI sound pack for Waddamburo.
// Render: flatpak run --command=sclang online.supercollider.SuperCollider render.scd
(
var dir = thisProcess.nowExecutingPath.dirname;

// Bus layout: 10..11 = dry stereo mix, 12..13 = reverb send, 0..1 = master output.
var defs = [
    // 1. Tactile glass/acrylic pop & micro-click (for move, wheel-step, back, error, latches).
    SynthDef(\tactilePop, {
        |out=10, sendBus=12, freq=520, drop=0.45, len=0.065, clickFreq=3600, clickAmp=0.35,
         ringAmp=0.14, amp=0.4, pan=0, send=0.08|
        var env = EnvGen.ar(Env.perc(0.001, len, 1, -6), doneAction: 2);
        var pEnv = EnvGen.ar(Env.perc(0.0005, (len * 0.35).clip(0.006, 0.028), 1, -6));
        var body = SinOsc.ar(freq * (1 + (drop * pEnv))) * env;
        var clickEnv = EnvGen.ar(Env.perc(0.0004, 0.006, 1, -5));
        var click = BPF.ar(WhiteNoise.ar, clickFreq.clip(400, 14000), 0.55) * clickEnv * clickAmp * 2.4;
        var ring = Ringz.ar(Impulse.ar(0), (freq * 2.01).clip(200, 12000), (len * 0.55).clip(0.012, 0.05)) * ringAmp * 0.18;
        var sig = Pan2.ar((body + click + ring) * amp, pan);
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 2. Modal translucent crystal/glass voice (multi-partial additive + soft mallet transient).
    SynthDef(\crystalVoice, {
        |out=10, sendBus=12, freq=740, len=0.45, amp=0.25, pan=0, bright=0.6, atk=0.002, send=0.35|
        var env = EnvGen.ar(Env.perc(atk, len, 1, -4.5), doneAction: 2);
        var ratios = [1.0, 2.0, 2.996, 4.04, 5.42];
        var amps   = [1.0, 0.34 * bright, 0.16 * bright, 0.09 * bright, 0.045 * bright];
        var decays = [1.0, 0.62, 0.38, 0.24, 0.14];
        var partials = Mix.fill(ratios.size, { |i|
            var pEnv = EnvGen.ar(Env.perc(atk, (len * decays[i]).max(0.015), 1, -5));
            var det = [1 - (0.0018 * (i + 1)), 1 + (0.0018 * (i + 1))];
            SinOsc.ar((freq * ratios[i] * det).clip(40, 18000)) * amps[i] * pEnv;
        });
        var tapEnv = EnvGen.ar(Env.perc(0.0005, 0.011, 1, -6));
        var tap = BPF.ar(WhiteNoise.ar, (freq * 4.5).clip(1500, 13000), 0.45) * tapEnv * 0.28 * bright;
        var sig = partials + [tap, tap];
        sig = LPF.ar(sig, XLine.kr((freq * 12).clip(3000, 16000), (freq * 4.5).clip(1800, 9000), len.max(0.05)));
        sig = Balance2.ar(sig[0], sig[1], pan) * amp * (env > 0);
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 3. Punchy sub-bass & tactile impact (for confirm, lock-in, song-start, results).
    SynthDef(\subImpact, {
        |out=10, sendBus=12, startFreq=135, endFreq=48, pitchTime=0.045, len=0.38,
         punch=0.3, amp=0.5, send=0.05|
        var env = EnvGen.ar(Env.perc(0.002, len, 1, -4.5), doneAction: 2);
        var fEnv = XLine.ar(startFreq, endFreq, pitchTime);
        var sub = SinOsc.ar(fEnv) * env;
        var warm = ((sub * (1.2 + punch)).tanh) * 0.9;
        var thump = LPF.ar(warm, 260);
        var snapEnv = EnvGen.ar(Env.perc(0.0005, 0.014, 1, -6));
        var snap = BPF.ar(PinkNoise.ar, 1400, 0.7) * snapEnv * punch * 0.7;
        var sig = Pan2.ar((thump + snap) * amp, 0);
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 4. Stereo filtered air/whoosh & riser (for back, transitions, song-start swell).
    SynthDef(\airWhoosh, {
        |out=10, sendBus=12, startCut=600, endCut=4800, rq=0.45, atk=0.04, rel=0.22,
         amp=0.22, panStart=0, panEnd=0, send=0.28|
        var env = EnvGen.ar(Env([0, 1, 0], [atk, rel], [2.5, -4]), doneAction: 2);
        var cut = XLine.ar(startCut.clip(80, 16000), endCut.clip(80, 16000), atk + rel);
        var noise = [PinkNoise.ar * 0.65 + (WhiteNoise.ar * 0.35),
                     PinkNoise.ar * 0.65 + (WhiteNoise.ar * 0.35)];
        var filt = BPF.ar(noise, cut, rq) * 2.2;
        var panPos = Line.kr(panStart, panEnd, atk + rel);
        var sig = Balance2.ar(filt[0], filt[1], panPos) * env * amp;
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 5. Lush wide stereo glass-pad voice (for chord blooms on confirm, song-start, results).
    SynthDef(\glassPad, {
        |out=10, sendBus=12, freq=370, atk=0.02, rel=1.1, cutStart=4600, cutEnd=1200,
         amp=0.14, pan=0, detune=0.0055, send=0.48|
        var env = EnvGen.ar(Env([0, 1, 0], [atk, rel], [1.5, -4]), doneAction: 2);
        var fCut = XLine.kr(cutStart.clip(300, 14000), cutEnd.clip(250, 10000), atk + (rel * 0.85));
        var osc = Mix.fill(4, { |i|
            var d = (i - 1.5) * detune;
            var mod = SinOsc.kr(2.4 + (i * 0.6), i * 1.2, 0.001, 1);
            var s = (Saw.ar(freq * (1 + d) * mod) * 0.22)
                  + (LFTri.ar(freq * (1 + d) * mod) * 0.28)
                  + (SinOsc.ar(freq * (1 + d) * 2) * 0.18)
                  + (SinOsc.ar(freq * (1 + d)) * 0.45);
            Pan2.ar(s, ((i - 1.5) * 0.45 + pan).clip(-0.95, 0.95));
        }) * 0.42;
        var sig = RLPF.ar(osc, fCut, 0.85) * env * amp;
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 6. High crystalline air sparkle (delicate shimmering overtones).
    SynthDef(\sparkle, {
        |out=10, sendBus=12, freq=2960, atk=0.008, rel=0.45, amp=0.07, pan=0, send=0.6|
        var env = EnvGen.ar(Env([0, 1, 0], [atk, rel], [1, -4.5]), doneAction: 2);
        var vibr = SinOsc.kr(6.2, 0, 0.0025, 1);
        var sig = SinOsc.ar(freq * vibr) + (SinOsc.ar(freq * 1.5 * vibr) * 0.25);
        sig = Pan2.ar(sig * env * amp, pan);
        Out.ar(out, sig);
        Out.ar(sendBus, sig * send);
    }),

    // 7. Master bus: diffused stereo shimmer reverb + EQ + subtle glue + limiter.
    SynthDef(\masterBus, {
        |dryBus=10, sendBus=12, room=0.72, damp=0.32, shimmer=0.14, wetLevel=0.85|
        var dry = In.ar(dryBus, 2);
        var sendIn = In.ar(sendBus, 2);
        var pre = DelayC.ar(sendIn, 0.05, [0.016, 0.022]);
        var diff, shim, wet, mix;
        // Diffused stereo allpass network for silky, non-metallic tail.
        diff = pre;
        diff = AllpassC.ar(diff, 0.05, [0.013, 0.019] + SinOsc.kr([0.37, 0.43], 0, 0.0008), 0.18);
        diff = AllpassC.ar(diff, 0.05, [0.027, 0.023] + SinOsc.kr([0.29, 0.51], 1, 0.0011), 0.24);
        diff = FreeVerb2.ar(diff[0], diff[1], 1.0, room, damp);
        // Tasteful high-octave crystalline shimmer (smooth window, zero graininess).
        shim = PitchShift.ar(HPF.ar(diff, 750), 0.22, 2.0, 0.004, 0.05);
        shim = LPF.ar(shim, 6800);
        wet = (HPF.ar(diff, 220) + (shim * shimmer)) * wetLevel;
        mix = dry + wet;
        // Mastering polish: clean sub rumble, carve boxy 360 Hz, add silky air, soft-clip & limit.
        mix = HPF.ar(mix, 32);
        mix = BPeakEQ.ar(mix, 360, 1.2, -1.8);
        mix = BHiShelf.ar(mix, 7800, 0.9, 2.2);
        mix = (mix * 1.15).tanh * 0.88;
        mix = Limiter.ar(mix, 0.93, 0.005);
        Out.ar(0, mix);
    })
];

// Helper to build synth events cleanly: [offsetSec, \synthName, [argPairs...]]
var chordPad = { |t, midis, atk, rel, amp, cutStart=5000, cutEnd=1300, send=0.45|
    midis.collect { |m, i|
        var pan = ((i / (midis.size - 1).max(1)) * 1.2) - 0.6;
        [t, \glassPad, [\freq, m.midicps, \atk, atk, \rel, rel, \amp, amp,
            \cutStart, cutStart, \cutEnd, cutEnd, \pan, pan, \send, send]]
    };
};

// === CUE DEFINITIONS (F# major 9 / D# minor 9 palette) ===

// 1. menu-move: Warm, snappy tactile glass-acrylic pop + tiny high lift (clean & dry-ish).
var move = [
    [0.0,   \tactilePop, [\freq, 500, \drop, 0.48, \len, 0.052, \clickFreq, 4400, \clickAmp, 0.34, \ringAmp, 0.16, \amp, 0.42, \pan, -0.08, \send, 0.07]],
    [0.013, \crystalVoice, [\freq, 81.midicps, \len, 0.075, \amp, 0.085, \pan, 0.14, \bright, 0.50, \send, 0.12]]
];

// 2. wheel-step: Feather-light ceramic/glass micro-tick for fast scrolling.
var step = [
    [0.0, \tactilePop, [\freq, 760, \drop, 0.22, \len, 0.024, \clickFreq, 6200, \clickAmp, 0.46, \ringAmp, 0.10, \amp, 0.32, \pan, 0.04, \send, 0.03]]
];

// 3. menu-confirm: Crisp tactile click + warm sub thump + wide F#maj9 glassy bloom + air lift.
var confirm = [
    [0.0,   \tactilePop, [\freq, 620, \drop, 0.6, \len, 0.045, \clickFreq, 5200, \clickAmp, 0.42, \ringAmp, 0.2, \amp, 0.38, \pan, 0, \send, 0.12]],
    [0.0,   \subImpact,  [\startFreq, 118, \endFreq, 58, \pitchTime, 0.035, \len, 0.22, \punch, 0.22, \amp, 0.32, \send, 0.04]],
    [0.0,   \airWhoosh,  [\startCut, 1200, \endCut, 6800, \rq, 0.5, \atk, 0.02, \rel, 0.18, \amp, 0.16, \panStart, -0.2, \panEnd, 0.2, \send, 0.28]],
    [0.008, \crystalVoice, [\freq, 73.midicps, \len, 0.42, \amp, 0.20, \pan, -0.22, \bright, 0.72, \send, 0.40]],
    [0.024, \crystalVoice, [\freq, 78.midicps, \len, 0.52, \amp, 0.22, \pan, 0.24, \bright, 0.78, \send, 0.46]],
    [0.042, \sparkle,    [\freq, 90.midicps, \atk, 0.015, \rel, 0.50, \amp, 0.065, \pan, 0.35, \send, 0.55]]
] ++ chordPad.(0.006, [66, 70, 73, 77, 80], 0.022, 0.85, 0.11, 5600, 1400, 0.48);

// 4. menu-back: Smooth downward air whoosh + damped low pop (effortless, unobtrusive).
var back = [
    [0.0,   \airWhoosh,  [\startCut, 4400, \endCut, 550, \rq, 0.5, \atk, 0.015, \rel, 0.24, \amp, 0.22, \panStart, 0.22, \panEnd, -0.22, \send, 0.22]],
    [0.0,   \tactilePop, [\freq, 460, \drop, 0.65, \len, 0.065, \clickFreq, 2800, \clickAmp, 0.25, \ringAmp, 0.1, \amp, 0.34, \pan, 0.1, \send, 0.08]],
    [0.055, \tactilePop, [\freq, 295, \drop, 0.55, \len, 0.09, \clickFreq, 1800, \clickAmp, 0.18, \ringAmp, 0.08, \amp, 0.36, \pan, -0.12, \send, 0.12]]
];

// 5. menu-error: Ultra-tight, dry, muted double low knock (zero cheesy buzzer).
var errorCue = [
    [0.0,   \tactilePop, [\freq, 190, \drop, 0.45, \len, 0.048, \clickFreq, 1400, \clickAmp, 0.28, \ringAmp, 0.02, \amp, 0.46, \pan, -0.1, \send, 0.02]],
    [0.058, \tactilePop, [\freq, 145, \drop, 0.50, \len, 0.062, \clickFreq, 1100, \clickAmp, 0.22, \ringAmp, 0.02, \amp, 0.42, \pan, 0.1, \send, 0.03]]
];

// 6. difficulty-lock-in: Mechanical double-latch (L -> R) -> deep sub impact + crystal lock chord.
var lock = [
    [0.0,   \tactilePop, [\freq, 780, \drop, 0.5, \len, 0.032, \clickFreq, 5400, \clickAmp, 0.45, \ringAmp, 0.14, \amp, 0.36, \pan, -0.35, \send, 0.06]],
    [0.055, \tactilePop, [\freq, 920, \drop, 0.5, \len, 0.032, \clickFreq, 6000, \clickAmp, 0.45, \ringAmp, 0.14, \amp, 0.38, \pan, 0.35, \send, 0.08]],
    [0.115, \subImpact,  [\startFreq, 145, \endFreq, 52, \pitchTime, 0.05, \len, 0.42, \punch, 0.38, \amp, 0.54, \send, 0.06]],
    [0.115, \airWhoosh,  [\startCut, 1800, \endCut, 7600, \rq, 0.48, \atk, 0.01, \rel, 0.28, \amp, 0.19, \panStart, 0, \panEnd, 0, \send, 0.34]],
    [0.115, \crystalVoice, [\freq, 73.midicps, \len, 0.55, \amp, 0.22, \pan, -0.28, \bright, 0.78, \send, 0.45]],
    [0.125, \crystalVoice, [\freq, 78.midicps, \len, 0.65, \amp, 0.24, \pan, 0.28, \bright, 0.82, \send, 0.50]],
    [0.140, \sparkle,    [\freq, 90.midicps, \atk, 0.01, \rel, 0.60, \amp, 0.07, \pan, -0.3, \send, 0.60]]
] ++ chordPad.(0.118, [61, 66, 73, 78], 0.018, 0.90, 0.12, 6200, 1500, 0.46);

// 7. song-start: Quick airy riser -> cinematic sub impact + wide stereo F#maj9 bloom + crystal shimmer.
var start = [
    // 110ms pre-impact air lift
    [0.0,   \airWhoosh,  [\startCut, 500, \endCut, 7200, \rq, 0.42, \atk, 0.105, \rel, 0.06, \amp, 0.24, \panStart, -0.3, \panEnd, 0.3, \send, 0.30]],
    [0.02,  \crystalVoice, [\freq, 66.midicps, \len, 0.18, \amp, 0.14, \pan, -0.35, \bright, 0.65, \send, 0.28]],
    [0.065, \crystalVoice, [\freq, 73.midicps, \len, 0.20, \amp, 0.16, \pan, 0.35, \bright, 0.72, \send, 0.32]],
    // Main impact at t = 0.115s
    [0.115, \subImpact,  [\startFreq, 160, \endFreq, 46, \pitchTime, 0.06, \len, 0.68, \punch, 0.45, \amp, 0.62, \send, 0.08]],
    [0.115, \tactilePop, [\freq, 740, \drop, 0.6, \len, 0.04, \clickFreq, 6400, \clickAmp, 0.5, \ringAmp, 0.22, \amp, 0.36, \pan, 0, \send, 0.18]],
    [0.115, \airWhoosh,  [\startCut, 6800, \endCut, 1400, \rq, 0.55, \atk, 0.012, \rel, 0.65, \amp, 0.20, \panStart, 0.1, \panEnd, -0.1, \send, 0.45]],
    [0.118, \crystalVoice, [\freq, 78.midicps, \len, 0.85, \amp, 0.24, \pan, -0.25, \bright, 0.85, \send, 0.55]],
    [0.132, \crystalVoice, [\freq, 82.midicps, \len, 0.80, \amp, 0.19, \pan, 0.32, \bright, 0.82, \send, 0.55]],
    [0.155, \crystalVoice, [\freq, 85.midicps, \len, 0.90, \amp, 0.21, \pan, -0.12, \bright, 0.88, \send, 0.60]],
    [0.190, \sparkle,    [\freq, 90.midicps, \atk, 0.015, \rel, 0.85, \amp, 0.085, \pan, 0.42, \send, 0.68]],
    [0.235, \sparkle,    [\freq, 94.midicps, \atk, 0.02, \rel, 0.75, \amp, 0.065, \pan, -0.45, \send, 0.68]]
] ++ chordPad.(0.118, [54, 61, 66, 70, 73, 77, 80], 0.032, 1.35, 0.115, 5200, 1200, 0.56);

// 8. enter-song-list: Inviting air lift -> warm sub hit + wide F#maj9 bloom + rising crystal flourish.
var listEntry = [
    [0.0,   \airWhoosh,  [\startCut, 700, \endCut, 6200, \rq, 0.46, \atk, 0.075, \rel, 0.28, \amp, 0.20, \panStart, -0.3, \panEnd, 0.3, \send, 0.36]],
    [0.0,   \tactilePop, [\freq, 580, \drop, 0.5, \len, 0.04, \clickFreq, 4800, \clickAmp, 0.38, \ringAmp, 0.16, \amp, 0.36, \pan, -0.15, \send, 0.10]],
    [0.07,  \subImpact,  [\startFreq, 138, \endFreq, 48, \pitchTime, 0.055, \len, 0.62, \punch, 0.36, \amp, 0.56, \send, 0.07]],
    [0.07,  \crystalVoice, [\freq, 73.midicps, \len, 0.55, \amp, 0.21, \pan, -0.26, \bright, 0.76, \send, 0.48]],
    [0.145, \crystalVoice, [\freq, 78.midicps, \len, 0.65, \amp, 0.22, \pan, 0.24, \bright, 0.80, \send, 0.52]],
    [0.23,  \crystalVoice, [\freq, 80.midicps, \len, 0.85, \amp, 0.20, \pan, -0.08, \bright, 0.84, \send, 0.56]],
    [0.25,  \sparkle,    [\freq, 90.midicps, \atk, 0.015, \rel, 0.72, \amp, 0.07, \pan, 0.36, \send, 0.64]]
] ++ chordPad.(0.072, [54, 61, 66, 70, 73, 77], 0.032, 1.15, 0.105, 5200, 1200, 0.52);

// 9. enter-dan-i-dojo: Ceremonial deep sub hit -> double latch -> massive second sub drop + dark D#m9 shimmer.
var dojoEntry = [
    [0.0,   \subImpact,  [\startFreq, 125, \endFreq, 42, \pitchTime, 0.07, \len, 0.85, \punch, 0.42, \amp, 0.62, \send, 0.10]],
    [0.0,   \airWhoosh,  [\startCut, 450, \endCut, 3200, \rq, 0.45, \atk, 0.04, \rel, 0.38, \amp, 0.20, \panStart, 0, \panEnd, 0, \send, 0.40]],
    [0.006, \crystalVoice, [\freq, 63.midicps, \len, 0.55, \amp, 0.18, \pan, -0.22, \bright, 0.62, \send, 0.46]],
    // Ceremonial double latch
    [0.22,  \tactilePop, [\freq, 740, \drop, 0.45, \len, 0.035, \clickFreq, 5400, \clickAmp, 0.46, \ringAmp, 0.15, \amp, 0.36, \pan, -0.36, \send, 0.10]],
    [0.32,  \tactilePop, [\freq, 880, \drop, 0.45, \len, 0.035, \clickFreq, 6000, \clickAmp, 0.48, \ringAmp, 0.15, \amp, 0.38, \pan, 0.36, \send, 0.12]],
    // Massive second sub drop at t = 0.44s
    [0.44,  \subImpact,  [\startFreq, 158, \endFreq, 40, \pitchTime, 0.08, \len, 1.30, \punch, 0.50, \amp, 0.68, \send, 0.12]],
    [0.44,  \airWhoosh,  [\startCut, 5400, \endCut, 900, \rq, 0.52, \atk, 0.015, \rel, 0.85, \amp, 0.22, \panStart, 0.2, \panEnd, -0.2, \send, 0.50]],
    [0.445, \crystalVoice, [\freq, 70.midicps, \len, 1.25, \amp, 0.22, \pan, -0.25, \bright, 0.78, \send, 0.58]],
    [0.46,  \crystalVoice, [\freq, 78.midicps, \len, 1.35, \amp, 0.23, \pan, 0.25, \bright, 0.82, \send, 0.62]],
    [0.49,  \sparkle,    [\freq, 87.midicps, \atk, 0.02, \rel, 1.15, \amp, 0.075, \pan, -0.38, \send, 0.68]]
] ++ chordPad.(0.008, [51, 58, 63, 66], 0.04, 0.65, 0.09, 3400, 900, 0.48)
  ++ chordPad.(0.445, [46, 51, 58, 63, 66, 70, 73], 0.045, 1.65, 0.11, 4800, 950, 0.58);

// 10. result-gauge-fill: Accelerating tactile glass ticks + rising air swell building into the outcome hit.
var gaugeFill = [
    [0.0, \airWhoosh, [\startCut, 650, \endCut, 5600, \rq, 0.42, \atk, 0.52, \rel, 0.14, \amp, 0.18, \panStart, -0.25, \panEnd, 0.25, \send, 0.26]]
] ++ (0..12).collect { |i|
    var x = i / 12;
    var t = 0.54 * (1 - ((1 - x).squared));
    [t, \tactilePop, [\freq, 640 + (460 * x.squared), \drop, 0.28, \len, 0.026 + (0.018 * x),
        \clickFreq, 4800 + (2200 * x), \clickAmp, 0.34 + (0.14 * x), \ringAmp, 0.14 + (0.12 * x),
        \amp, 0.24 + (0.16 * x), \pan, sin(i * 2.1) * 0.28, \send, 0.08 + (0.14 * x)]]
} ++ [
    [0.54, \crystalVoice, [\freq, 78.midicps, \len, 0.32, \amp, 0.16, \pan, 0, \bright, 0.75, \send, 0.35]]
];

// 11. result-clear: Warm heavy sub impact + lush F#maj9 pad bloom + clean rising crystal motif.
var resultClear = [
    [0.0,   \subImpact,  [\startFreq, 130, \endFreq, 46, \pitchTime, 0.065, \len, 0.85, \punch, 0.35, \amp, 0.56, \send, 0.08]],
    [0.0,   \airWhoosh,  [\startCut, 1400, \endCut, 6400, \rq, 0.5, \atk, 0.02, \rel, 0.45, \amp, 0.17, \panStart, -0.25, \panEnd, 0.25, \send, 0.40]],
    [0.0,   \crystalVoice, [\freq, 66.midicps, \len, 0.75, \amp, 0.21, \pan, -0.25, \bright, 0.72, \send, 0.48]],
    [0.14,  \crystalVoice, [\freq, 70.midicps, \len, 0.65, \amp, 0.19, \pan, 0.22, \bright, 0.75, \send, 0.48]],
    [0.28,  \crystalVoice, [\freq, 73.midicps, \len, 0.90, \amp, 0.22, \pan, -0.10, \bright, 0.80, \send, 0.52]],
    [0.44,  \crystalVoice, [\freq, 78.midicps, \len, 1.25, \amp, 0.24, \pan, 0.14, \bright, 0.85, \send, 0.58]],
    [0.46,  \sparkle,    [\freq, 90.midicps, \atk, 0.02, \rel, 1.0, \amp, 0.075, \pan, 0.38, \send, 0.65]]
] ++ chordPad.(0.008, [54, 61, 66, 70, 73, 77], 0.045, 1.95, 0.105, 5800, 1200, 0.56);

// 12. result-full-gauge: Heavy double-impact celebration (Bmaj9 -> F#maj9) with radiant crystal lift.
var resultFullGauge = [
    [0.0,   \subImpact,  [\startFreq, 145, \endFreq, 44, \pitchTime, 0.068, \len, 0.90, \punch, 0.40, \amp, 0.60, \send, 0.09]],
    [0.0,   \airWhoosh,  [\startCut, 1300, \endCut, 7400, \rq, 0.48, \atk, 0.02, \rel, 0.55, \amp, 0.19, \panStart, -0.3, \panEnd, 0.3, \send, 0.45]],
    [0.0,   \crystalVoice, [\freq, 66.midicps, \len, 0.70, \amp, 0.21, \pan, -0.28, \bright, 0.76, \send, 0.48]],
    [0.12,  \crystalVoice, [\freq, 70.midicps, \len, 0.68, \amp, 0.20, \pan, 0.24, \bright, 0.78, \send, 0.50]],
    [0.24,  \crystalVoice, [\freq, 73.midicps, \len, 0.75, \amp, 0.21, \pan, -0.18, \bright, 0.82, \send, 0.52]],
    [0.36,  \crystalVoice, [\freq, 75.midicps, \len, 0.80, \amp, 0.22, \pan, 0.20, \bright, 0.84, \send, 0.55]],
    // Second heavy impact at t = 0.48s
    [0.48,  \subImpact,  [\startFreq, 132, \endFreq, 44, \pitchTime, 0.065, \len, 1.15, \punch, 0.38, \amp, 0.58, \send, 0.10]],
    [0.48,  \crystalVoice, [\freq, 78.midicps, \len, 1.35, \amp, 0.24, \pan, 0.0, \bright, 0.88, \send, 0.62]],
    [0.51,  \sparkle,    [\freq, 90.midicps, \atk, 0.02, \rel, 1.25, \amp, 0.08, \pan, -0.38, \send, 0.68]],
    [0.56,  \sparkle,    [\freq, 94.midicps, \atk, 0.025, \rel, 1.20, \amp, 0.07, \pan, 0.40, \send, 0.70]]
] ++ chordPad.(0.008, [59, 63, 66, 70, 73], 0.04, 1.0, 0.095, 4800, 1400, 0.52)
  ++ chordPad.(0.48,  [54, 61, 66, 70, 73, 77, 80], 0.055, 2.1, 0.11, 5600, 1250, 0.58);

// 13. result-perfect: Grand impact + 2-stage harmonic lift (D#m9 -> F#maj9) + angelic crystal shimmer.
var resultPerfect = [
    [0.0,   \subImpact,  [\startFreq, 150, \endFreq, 46, \pitchTime, 0.07, \len, 0.95, \punch, 0.42, \amp, 0.60, \send, 0.10]],
    [0.0,   \airWhoosh,  [\startCut, 1200, \endCut, 8200, \rq, 0.48, \atk, 0.025, \rel, 0.65, \amp, 0.20, \panStart, -0.35, \panEnd, 0.35, \send, 0.50]],
    [0.0,   \crystalVoice, [\freq, 73.midicps, \len, 0.75, \amp, 0.22, \pan, -0.30, \bright, 0.80, \send, 0.52]],
    [0.13,  \crystalVoice, [\freq, 78.midicps, \len, 0.75, \amp, 0.21, \pan, 0.28, \bright, 0.82, \send, 0.55]],
    [0.26,  \crystalVoice, [\freq, 82.midicps, \len, 0.80, \amp, 0.22, \pan, -0.20, \bright, 0.85, \send, 0.58]],
    [0.39,  \crystalVoice, [\freq, 85.midicps, \len, 0.95, \amp, 0.23, \pan, 0.22, \bright, 0.88, \send, 0.60]],
    // Second bloom at t = 0.54s
    [0.54,  \subImpact,  [\startFreq, 110, \endFreq, 46, \pitchTime, 0.06, \len, 1.15, \punch, 0.28, \amp, 0.48, \send, 0.10]],
    [0.54,  \crystalVoice, [\freq, 90.midicps, \len, 1.45, \amp, 0.24, \pan, 0.0, \bright, 0.92, \send, 0.65]],
    [0.57,  \sparkle,    [\freq, 94.midicps, \atk, 0.02, \rel, 1.35, \amp, 0.085, \pan, -0.45, \send, 0.72]],
    [0.62,  \sparkle,    [\freq, 97.midicps, \atk, 0.025, \rel, 1.45, \amp, 0.08, \pan, 0.45, \send, 0.75]],
    [0.72,  \sparkle,    [\freq, 102.midicps, \atk, 0.04, \rel, 1.50, \amp, 0.065, \pan, 0.0, \send, 0.78]]
] ++ chordPad.(0.008, [51, 58, 63, 66, 70, 73], 0.045, 1.1, 0.095, 4800, 1400, 0.52)
  ++ chordPad.(0.54,  [54, 61, 66, 70, 73, 77, 80], 0.065, 2.35, 0.11, 5600, 1200, 0.60);

// 14. result-fail: Heavy, somber sub drop + downward filtered air + muted minor glass descent.
var resultFail = [
    [0.0,   \subImpact,  [\startFreq, 118, \endFreq, 38, \pitchTime, 0.085, \len, 1.15, \punch, 0.36, \amp, 0.60, \send, 0.08]],
    [0.0,   \airWhoosh,  [\startCut, 3400, \endCut, 420, \rq, 0.55, \atk, 0.02, \rel, 0.75, \amp, 0.20, \panStart, 0.25, \panEnd, -0.25, \send, 0.38]],
    [0.0,   \crystalVoice, [\freq, 70.midicps, \len, 0.85, \amp, 0.19, \pan, 0.18, \bright, 0.46, \send, 0.42]],
    [0.28,  \crystalVoice, [\freq, 68.midicps, \len, 0.80, \amp, 0.17, \pan, -0.16, \bright, 0.42, \send, 0.42]],
    [0.56,  \subImpact,  [\startFreq, 92, \endFreq, 36, \pitchTime, 0.09, \len, 1.25, \punch, 0.22, \amp, 0.48, \send, 0.08]],
    [0.56,  \crystalVoice, [\freq, 63.midicps, \len, 1.30, \amp, 0.20, \pan, 0.0, \bright, 0.38, \send, 0.46]]
] ++ chordPad.(0.01,  [51, 58, 63, 66], 0.05, 1.0, 0.09, 2600, 620, 0.42)
  ++ chordPad.(0.56,  [47, 54, 58, 63], 0.06, 1.85, 0.095, 2200, 480, 0.45);

var jobs = List.new;
var group = thisProcess.argv.first;
var remaining;

var render = { |name, timeline, end, room=0.72, damp=0.32, shimmer=0.14, wetLevel=0.85|
    var events = defs.collect { |d| [0, [\d_recv, d.asBytes]] };
    events = events.add([0.001, [\s_new, \masterBus, 1000, 1, 1,
        \room, room, \damp, damp, \shimmer, shimmer, \wetLevel, wetLevel]]);
    timeline.do { |cue|
        cue[1].do { |hit|
            events = events.add([0.005 + cue[0] + hit[0], [\s_new, hit[1], -1, 0, 1] ++ hit[2]]);
        };
    };
    Score(events.add([end, [0]])).recordNRT(
        outputFilePath: dir +/+ (name ++ ".wav"),
        sampleRate: 48000,
        headerFormat: "WAV",
        sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(2).numAudioBusChannels_(32),
        action: { |status|
            if(status != 0) { ("FAILED: " ++ name).postln; 1.exit };
            ("Rendered: " ++ name ++ ".wav").postln;
            remaining = remaining - 1;
            if(remaining == 0) { 0.exit };
        }
    );
};

var queue = { |category, name, timeline, end, room=0.72, damp=0.32, shimmer=0.14, wetLevel=0.85|
    if(group.isNil or: { group == category }) {
        jobs.add([name, timeline, end, room, damp, shimmer, wetLevel]);
    };
};

queue.("core", "menu-move", [[0, move]], 0.35, 0.55, 0.45, 0.05, 0.65);
queue.("core", "wheel-step", [[0, step]], 0.22, 0.45, 0.55, 0.0, 0.50);
queue.("core", "song-start", [[0, start]], 2.1, 0.78, 0.30, 0.12, 0.88);
queue.("core", "preview",
    [[0.12, move], [0.52, move], [0.92, move]] ++
    [1.62, 1.85, 2.02, 2.15, 2.25, 2.33, 2.41, 2.49].collect { |t| [t, step] } ++
    [[3.05, start]],
    5.2, 0.75, 0.32, 0.11, 0.85);

queue.("actions", "menu-confirm", [[0, confirm]], 1.35, 0.72, 0.32, 0.14, 0.85);
queue.("actions", "menu-back", [[0, back]], 0.55, 0.55, 0.45, 0.05, 0.65);
queue.("actions", "menu-error", [[0, errorCue]], 0.30, 0.40, 0.60, 0.0, 0.40);
queue.("actions", "difficulty-lock-in", [[0, lock]], 1.55, 0.74, 0.30, 0.15, 0.85);
queue.("actions", "actions-preview",
    [[0.12, confirm], [1.45, back], [2.25, lock], [3.85, errorCue]],
    4.35, 0.72, 0.32, 0.14, 0.85);

queue.("entries", "enter-song-list", [[0, listEntry]], 1.75, 0.74, 0.30, 0.12, 0.86);
queue.("entries", "enter-dan-i-dojo", [[0, dojoEntry]], 2.55, 0.82, 0.32, 0.10, 0.90);

queue.("results", "result-gauge-fill", [[0, gaugeFill]], 1.05, 0.58, 0.42, 0.06, 0.70);

queue.("outcomes", "result-clear", [[0, resultClear]], 2.9, 0.80, 0.30, 0.12, 0.90);
queue.("outcomes", "result-full-gauge", [[0, resultFullGauge]], 3.35, 0.82, 0.28, 0.13, 0.92);
queue.("outcomes", "result-perfect", [[0, resultPerfect]], 3.8, 0.84, 0.28, 0.14, 0.92);
queue.("outcomes", "result-fail", [[0, resultFail]], 2.95, 0.76, 0.48, 0.02, 0.80);

remaining = jobs.size;
if(remaining == 0) { "Unknown render group".postln; 1.exit };
jobs.do { |job| render.valueArray(job) };
)
