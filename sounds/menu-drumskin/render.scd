// "Drumskin" menu cues: taiko membranes, rim clicks and wooden bars in the yo pentatonic (D E G A B).
// Same cue names as menu-glass, for comparison. Render: flatpak run --command=sclang online.supercollider.SuperCollider render.scd
(
var dir = thisProcess.nowExecutingPath.dirname;
// A drumhead: a sine that falls onto its pitch, a second mode, and the stick's noise.
var skin = SynthDef(\skin, { |freq=110, len=0.3, amp=0.4, pan=0, bend=1.8|
    var env = EnvGen.ar(Env.perc(0.001, len, curve: -6), doneAction: 2);
    var hit = EnvGen.ar(Env.perc(0.0005, 0.018));
    var pitch = freq * (1 + ((bend - 1) * EnvGen.ar(Env.perc(0, 0.045, curve: -4))));
    var body = SinOsc.ar(pitch) + (SinOsc.ar(pitch * 1.59) * 0.22 * EnvGen.ar(Env.perc(0, len * 0.4)));
    var stick = BPF.ar(PinkNoise.ar, freq * 6, 0.9) * hit * 1.4;
    Out.ar(0, Pan2.ar((body + stick).tanh, pan) * env * amp);
});
// A wooden bar (marimba-ish modes 1, 3.93, 9.2) or, with bright, a rim/block click.
var wood = SynthDef(\wood, { |freq=587, len=0.18, amp=0.3, pan=0, bright=0.3|
    var env = EnvGen.ar(Env.perc(0.001, len, curve: -5), doneAction: 2);
    var hit = EnvGen.ar(Env.perc(0.0003, 0.008));
    var modes = (SinOsc.ar(freq) * EnvGen.ar(Env.perc(0.001, len)))
        + (SinOsc.ar(freq * 3.93) * 0.35 * EnvGen.ar(Env.perc(0.001, len * 0.3)))
        + (SinOsc.ar(freq * 9.2) * 0.15 * EnvGen.ar(Env.perc(0.001, len * 0.12)));
    var click = RHPF.ar(WhiteNoise.ar, freq * 2.5, 0.3) * hit * bright * 3;
    Out.ar(0, Pan2.ar(modes + click, pan) * env * amp);
});
// A small wooden room: short early reflections, a little tail, low end kept dry.
var room = SynthDef(\woodRoom, { |wet=0.25|
    var dry = In.ar(0, 2);
    var early = DelayC.ar(dry.reverse, 0.05, [0.013, 0.021]);
    var tail = FreeVerb2.ar(early[0], early[1], 1, 0.42, 0.6);
    ReplaceOut.ar(0, (dry + ((early * 0.3 + HPF.ar(tail, 250)) * wet)) * 0.9);
});
// [time, synth, freq, len, amp, pan, extra]  (extra: skin bend / wood bright)
var d4 = 293.7, e4 = 329.6, g4 = 392.0, a4 = 440.0, b4 = 493.9;
var d5 = 587.3, e5 = 659.3, g5 = 784.0, a5 = 880.0, b5 = 987.8, d6 = 1174.7;
var move = [[0, \wood, a5, 0.07, 0.24, -0.1, 0.5], [0.022, \wood, d6, 0.05, 0.1, 0.15, 0.2]];
var step = [[0, \wood, b5 * 2, 0.025, 0.13, 0, 0.8]];
var confirm = [[0, \skin, 196, 0.22, 0.42, 0, 1.6], [0.004, \wood, d5, 0.14, 0.2, 0.12, 0.4],
    [0.05, \wood, a5, 0.16, 0.16, -0.15, 0.2]];
var back = [[0, \wood, a5, 0.08, 0.2, 0.2, 0.5], [0.06, \wood, e5, 0.1, 0.2, -0.05, 0.4],
    [0.1, \skin, 150, 0.16, 0.24, 0, 1.4]];
var errorCue = [[0, \wood, 233, 0.05, 0.32, -0.1, 1.2], [0.002, \wood, 247, 0.05, 0.22, 0.1, 1.0],
    [0.11, \wood, 233, 0.05, 0.3, 0.1, 1.2], [0.112, \wood, 247, 0.05, 0.2, -0.1, 1.0],
    [0.11, \skin, 82, 0.2, 0.32, 0, 1.2]];
var lock = [[0, \wood, d6, 0.04, 0.24, -0.3, 1.2], [0.075, \wood, d6, 0.04, 0.24, 0.3, 1.2],
    [0.16, \skin, 98, 0.5, 0.55, 0, 2.0], [0.163, \wood, d5, 0.4, 0.2, -0.1, 0.3],
    [0.166, \wood, a5, 0.35, 0.14, 0.15, 0.2], [0.17, \wood, b4, 0.4, 0.13, 0, 0.1]];
var listEntry = [[0, \wood, d5, 0.15, 0.22, -0.25, 0.4], [0.06, \wood, e5, 0.15, 0.22, 0, 0.4],
    [0.12, \wood, a5, 0.15, 0.22, 0.25, 0.4], [0.18, \skin, 147, 0.35, 0.4, 0, 1.7],
    [0.18, \wood, d6, 0.4, 0.17, 0.1, 0.2]];
var dojoEntry = [[0, \skin, 55, 1.1, 0.62, 0, 2.2], [0.001, \wood, 440, 0.04, 0.12, 0, 1.5],
    [0.36, \wood, 880, 0.035, 0.2, -0.35, 1.6], [0.47, \wood, 880, 0.035, 0.2, 0.35, 1.6],
    [0.6, \skin, 49, 1.3, 0.68, 0, 2.4], [0.602, \wood, d4, 0.9, 0.16, -0.2, 0.2],
    [0.604, \wood, a4, 0.8, 0.12, 0.2, 0.2], [0.606, \wood, d5, 0.7, 0.08, 0, 0.1]];
var start = (0..9).collect { |i| var t = 0.36 * (1 - ((1 - (i / 10)) ** 1.6));
        [t, \skin, 175 + (i * 3), 0.1, 0.16 + (i * 0.02), (i.odd.if(0.2, -0.2)), 1.3] }
    ++ [[0.4, \skin, 73, 0.9, 0.7, 0, 2.3], [0.402, \wood, d5, 0.6, 0.2, -0.2, 0.3],
        [0.404, \wood, g5, 0.55, 0.15, 0.2, 0.2], [0.406, \wood, b5, 0.5, 0.1, 0, 0.2],
        [0.41, \wood, d6, 0.5, 0.08, 0.3, 0.1]];
var jobs = List.new;
var group = thisProcess.argv.first;
var remaining;
var render = { |name, timeline, end, wet|
    var events = [[0, [\d_recv, skin.asBytes]], [0, [\d_recv, wood.asBytes]], [0, [\d_recv, room.asBytes]],
        [0.001, [\s_new, \woodRoom, 1000, 1, 1, \wet, wet]]];
    timeline.do { |cue| cue[1].do { |hit|
        var extra = (hit[1] == \skin).if(\bend, \bright);
        events = events.add([0.003 + cue[0] + hit[0], [\s_new, hit[1], -1, 0, 1,
            \freq, hit[2], \len, hit[3], \amp, hit[4], \pan, hit[5], extra, hit[6]]]);
    }};
    Score(events.add([end, [0]])).recordNRT(outputFilePath: dir +/+ (name ++ ".wav"),
        sampleRate: 48000, headerFormat: "WAV", sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(2),
        action: { |status| if(status != 0) { 1.exit }; remaining = remaining - 1; if(remaining == 0) { 0.exit } });
};
var queue = { |category, name, timeline, end, wet|
    if(group.isNil or: { group == category }) { jobs.add([name, timeline, end, wet]) };
};
queue.("error", "menu-error", [[0, errorCue]], 0.7, 0.2);
queue.("entries", "enter-song-list", [[0, listEntry]], 1.0, 0.3);
queue.("entries", "enter-dan-i-dojo", [[0, dojoEntry]], 2.3, 0.45);
queue.("core", "menu-move", [[0, move]], 0.5, 0.25);
queue.("core", "wheel-step", [[0, step]], 0.3, 0.15);
queue.("core", "song-start", [[0, start]], 1.7, 0.35);
queue.("core", "preview", [[0.12, move], [0.52, move], [0.92, move]] ++
    [1.62, 1.85, 2.02, 2.15, 2.25, 2.33, 2.41, 2.49].collect { |t| [t, step] } ++
    [[3.05, start]], 4.8, 0.25);
queue.("actions", "menu-confirm", [[0, confirm]], 0.7, 0.25);
queue.("actions", "menu-back", [[0, back]], 0.7, 0.25);
queue.("actions", "difficulty-lock-in", [[0, lock]], 1.1, 0.3);
queue.("actions", "actions-preview", [[0.12, confirm], [1.13, back], [2.22, lock]], 3.4, 0.25);
remaining = jobs.size;
if(remaining == 0) { "Unknown render group".postln; 1.exit };
jobs.do { |job| render.valueArray(job) };
)
