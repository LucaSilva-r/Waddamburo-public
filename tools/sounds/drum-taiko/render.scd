// drum-taiko: Coupled double-head nagado-daiko (don) & solid hardwood rim (ka) physical model.
// Render: flatpak run --command=sclang online.supercollider.SuperCollider render.scd
(
var dir = thisProcess.nowExecutingPath.dirname;

var defs = [
    // 1. Nagado-daiko Don: coupled front + back cowhide membranes with barrel delay, nonlinear skin tension, and bachi slap.
    SynthDef(\taikoDon, {
        |out=0, amp=0.95|
        var stickHit, skinSlap, exc, headA, headB, barrel, raw, warm, early, room, sig;

        // Crisp bachi-on-cowhide mallet impact (short broadband noise burst, zero sine chirp)
        stickHit = LPF.ar(PinkNoise.ar, 1400) * EnvGen.ar(Env.perc(0.0002, 0.006, 1, -4));
        skinSlap = (
            BPF.ar(WhiteNoise.ar, 2650, 0.7) * 1.4
            + BPF.ar(WhiteNoise.ar, 4800, 0.8) * 0.9
            + BPF.ar(PinkNoise.ar, 720, 0.65) * 1.2
        ) * EnvGen.ar(Env.perc(0.0001, 0.012, 1, -5.5)) * 0.45;
        exc = stickHit * 0.85 + (BPF.ar(WhiteNoise.ar, 2800, 0.9) * EnvGen.ar(Env.perc(0.0001, 0.003, 1, -6)) * 0.35);

        // Front struck cowhide membrane (dense circular modes peaking in 150-450 Hz chest)
        headA = Klank.ar(
            `[[72, 108, 152, 198, 256, 308, 368, 432, 520, 640, 810],
              [0.36, 0.52, 0.58, 0.62, 0.82, 0.76, 0.64, 0.46, 0.30, 0.18, 0.10],
              [0.42, 0.48, 0.44, 0.38, 0.34, 0.28, 0.22, 0.16, 0.11, 0.07, 0.04]],
            exc * 0.16
        );

        // Coupled back resonant cowhide head (1.8ms acoustic transit across barrel, slightly detuned for natural beating!)
        headB = Klank.ar(
            `[[68, 101, 144, 189, 244, 294, 352, 415, 495],
              [0.32, 0.48, 0.54, 0.56, 0.72, 0.66, 0.52, 0.36, 0.22],
              [0.52, 0.56, 0.50, 0.44, 0.38, 0.32, 0.25, 0.18, 0.12]],
            DelayN.ar(LPF.ar(exc, 900), 0.005, 0.0018) * 0.14
        );

        // Short wooden barrel air resonance (220-380 Hz body)
        barrel = BPF.ar(PinkNoise.ar, 290, 0.55) * EnvGen.ar(Env.perc(0.0015, 0.095, 1, -4.5)) * 0.95;

        // Subtle asymmetric cowhide nonlinearity (gives real thick-leather grit, kills synthetic purity)
        raw = headA + headB + barrel;
        warm = ((raw * 1.65) + (raw.squared * 0.28)).tanh * 0.85;
        warm = warm + skinSlap;

        // Spectral match to real nagado-daiko: strongest 200-450 Hz, deep 80-200 Hz, dip 1.2-1.6 kHz, crisp 2.5-5 kHz
        warm = HPF.ar(warm, 38);
        warm = BPeakEQ.ar(warm, 310, 1.0, 2.5);
        warm = BPeakEQ.ar(warm, 1350, 1.0, -5.5);
        warm = BPeakEQ.ar(warm, 3100, 0.9, 2.0);

        // Subtle natural wooden room air
        early = DelayC.ar(warm, 0.03, [0.0062, 0.0104]) * 0.18
              + DelayC.ar(HPF.ar(warm, 220), 0.04, [0.0155, 0.0221]) * 0.11;
        room = FreeVerb2.ar(warm + early[0], warm + early[1], 0.14, 0.42, 0.62);
        sig = Limiter.ar(room * 1.15, 0.96, 0.002);
        DetectSilence.ar(sig, 0.0002, 0.08, doneAction: 2);
        Out.ar(out, sig * amp);
    }),

    // 2. Solid Hardwood Fuchi Rim (Ka): crisp dry bachi-on-oak clack peaking at 2-4 kHz, zero sub mud, zero static hiss.
    SynthDef(\taikoKa, {
        |out=0, amp=0.95|
        var hit, exc, rimWood, stickWood, snap, body, disp, early, room, sig;

        // Ultra-crisp bachi wood-on-wood impact (1.8ms shaped impulse + double micro-contact)
        hit = (WhiteNoise.ar * EnvGen.ar(Env.perc(0.00006, 0.0022, 1, -6)))
            + (DelayN.ar(WhiteNoise.ar * EnvGen.ar(Env.perc(0.00008, 0.0035, 1, -6)), 0.005, 0.0007) * 0.55);
        exc = HPF.ar(hit, 500);

        // Solid hardwood rim modes: warm solid-oak body (620-2600 Hz) + controlled crispness (less clicky!)
        rimWood = Klank.ar(
            `[[580, 780, 1040, 1380, 1760, 2140, 2520, 2940, 3450, 4150],
              [0.42, 0.56, 0.68, 0.78, 0.92, 0.88, 0.76, 0.58, 0.36, 0.16],
              [0.056, 0.060, 0.064, 0.062, 0.056, 0.048, 0.040, 0.030, 0.020, 0.012]],
            exc * 0.30
        );

        // Second slightly detuned wood-grain mode cluster (dense solid-oak body, zero plastic ping)
        stickWood = Klank.ar(
            `[[660, 910, 1210, 1580, 1950, 2340, 2740, 3200, 3820],
              [0.36, 0.48, 0.62, 0.74, 0.82, 0.76, 0.62, 0.42, 0.22],
              [0.044, 0.050, 0.054, 0.052, 0.046, 0.038, 0.030, 0.022, 0.014]],
            DelayN.ar(exc, 0.005, 0.00045) * 0.26
        );

        // Warm wood-on-wood contact transient (softened above 4 kHz so it's woody "KAK!", not a sharp click)
        snap = (
            BPF.ar(hit, 1950, 0.60) * 1.8
            + BPF.ar(hit, 3100, 0.65) * 1.1
            + BPF.ar(hit, 950, 0.65) * 1.2
        ) * 0.46;

        body = rimWood + stickWood + snap;
        // Solid-wood micro-dispersion (allpass smearing at 1.1ms & 2.3ms removes metallic/tubular feel)
        disp = AllpassC.ar(body, 0.01, 0.0011, 0.012);
        disp = AllpassC.ar(disp, 0.01, 0.0023, 0.016);
        body = (body * 0.52) + (disp * 0.48);

        // Clean high-pass above 300 Hz, warm woody 1.6-2.4 kHz presence, roll off harsh clicky 5 kHz+
        body = HPF.ar(body, 300);
        body = BPeakEQ.ar(body, 1850, 0.9, 2.4);
        body = BHiShelf.ar(body, 4500, 0.85, -4.5);
        body = (body * 1.48).tanh * 0.92;

        // Dry natural room
        early = DelayC.ar(body, 0.03, [0.0048, 0.0082]) * 0.16;
        room = FreeVerb2.ar(body + early[0], body + early[1], 0.12, 0.36, 0.60);
        sig = Limiter.ar(room * 1.18, 0.96, 0.002);
        DetectSilence.ar(sig, 0.0002, 0.06, doneAction: 2);
        Out.ar(out, sig * amp);
    })
];

var jobs = List.new;
var remaining;

var render = { |name, eventsList, end|
    var events = defs.collect { |d| [0, [\d_recv, d.asBytes]] };
    eventsList.do { |ev|
        events = events.add([ev[0], [\s_new, ev[1], -1, 0, 1] ++ ev[2]]);
    };
    Score(events.add([end, [0]])).recordNRT(
        outputFilePath: dir +/+ (name ++ ".wav"),
        sampleRate: 48000,
        headerFormat: "WAV",
        sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(2),
        action: { |status|
            if(status != 0) { ("FAILED: " ++ name).postln; 1.exit };
            ("Rendered: " ++ name ++ ".wav").postln;
            remaining = remaining - 1;
            if(remaining == 0) { 0.exit };
        }
    );
};

jobs.add(["don", [[0.0, \taikoDon, []]], 0.72]);
jobs.add(["ka",  [[0.0, \taikoKa,  []]], 0.36]);

jobs.add(["pattern-preview", [
    [0.10, \taikoDon, []],
    [0.55, \taikoKa,  []],
    [1.05, \taikoDon, []], [1.217, \taikoKa, []], [1.383, \taikoDon, []], [1.55, \taikoKa, []],
    [1.717, \taikoDon, []], [1.883, \taikoDon, []], [2.05, \taikoKa, []], [2.217, \taikoDon, []],
    [2.55,  \taikoDon, []], [2.633, \taikoDon, []], [2.717, \taikoDon, []],
    [2.800, \taikoKa,  []], [2.883, \taikoKa,  []], [2.967, \taikoKa,  []],
    [3.050, \taikoDon, []], [3.133, \taikoKa,  []], [3.217, \taikoDon, []], [3.300, \taikoKa, []],
    [3.383, \taikoDon, []]
], 4.0]);

remaining = jobs.size;
jobs.do { |job| render.valueArray(job) };
)
