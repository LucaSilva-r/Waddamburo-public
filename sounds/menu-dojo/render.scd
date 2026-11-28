// Dan Dojo entry candidates for the glass set: drumskin's two booms in the glass room (dojo-a), and the booms under a
// glass chord with a rising shimmer (dojo-b). Render: flatpak run --command=sclang online.supercollider.SuperCollider render.scd
(
var dir = thisProcess.nowExecutingPath.dirname;
var skin = SynthDef(\skin, { |freq=110, len=0.3, amp=0.4, pan=0, bend=1.8|
    var env = EnvGen.ar(Env.perc(0.001, len, curve: -6), doneAction: 2);
    var hit = EnvGen.ar(Env.perc(0.0005, 0.018));
    var pitch = freq * (1 + ((bend - 1) * EnvGen.ar(Env.perc(0, 0.045, curve: -4))));
    var body = SinOsc.ar(pitch) + (SinOsc.ar(pitch * 1.59) * 0.22 * EnvGen.ar(Env.perc(0, len * 0.4)));
    var stick = BPF.ar(PinkNoise.ar, freq * 6, 0.9) * hit * 1.4;
    Out.ar(0, Pan2.ar((body + stick).tanh, pan) * env * amp);
});
// Codex's glass voice (menu-glass/render.scd).
var glass = SynthDef(\glass, { |freq=620, len=0.13, amp=0.32, pan=0, snap=0.3|
    var env = EnvGen.ar(Env.perc(0.002, len, curve: -5), doneAction: 2);
    var strike = EnvGen.ar(Env.perc(0.001, 0.026));
    var pitch = freq * (1 + (strike * 0.25));
    var bell = SinOsc.ar(pitch, SinOsc.ar(freq * 2.02) * strike * 2.6);
    var air = BPF.ar(WhiteNoise.ar, freq * 4, 0.65) * strike * snap;
    var shine = SinOsc.ar(pitch * [2.005, 1.995]) * 0.21;
    Out.ar(0, Balance2.ar(bell + air + shine[0], bell + air + shine[1], pan) * env * amp);
});
// A rising airy sweep: filtered noise and a faint sine glide, for the shimmer before the second boom.
var rise = SynthDef(\rise, { |freq=600, to=2400, len=0.6, amp=0.12, pan=0|
    var env = EnvGen.ar(Env([0, 1, 0], [len * 0.85, len * 0.15], [3, -4]), doneAction: 2);
    var f = XLine.ar(freq, to, len);
    var air = BPF.ar(WhiteNoise.ar, f, 0.25) * 1.6;
    var tone = SinOsc.ar(f * [1, 1.003]) * 0.25;
    Out.ar(0, Balance2.ar(air + tone[0], air + tone[1], pan) * env * amp);
});
var room = SynthDef(\glassRoom, { |wet=0.38|
    var dry = In.ar(0, 2);
    var early = DelayC.ar(dry.reverse, 0.1, [0.028, 0.044]);
    var tail = FreeVerb2.ar(early[0], early[1], 1, 0.67, 0.38);
    ReplaceOut.ar(0, dry + ((early * 0.42 + HPF.ar(tail, 360)) * wet));
});
// [time, synth, freq, len, amp, pan]
var a = [[0, \skin, 55, 1.1, 0.62, 0], [0.001, \glass, 440, 0.05, 0.12, 0],
    [0.36, \glass, 1760, 0.05, 0.16, -0.35], [0.47, \glass, 1760, 0.05, 0.16, 0.35],
    [0.6, \skin, 49, 1.3, 0.68, 0], [0.602, \glass, 293.7, 0.9, 0.16, -0.2],
    [0.604, \glass, 440, 0.8, 0.12, 0.2], [0.606, \glass, 587.3, 0.7, 0.08, 0]];
var b = [[0, \skin, 55, 1.1, 0.6, 0], [0.002, \glass, 370, 0.07, 0.2, -0.12],
    [0.2, \rise, 500, 0.42, 0.13, -0.3], [0.36, \glass, 1109, 0.06, 0.17, -0.35], [0.47, \glass, 1109, 0.06, 0.17, 0.35],
    [0.6, \skin, 46, 1.4, 0.66, 0], [0.602, \glass, 185, 0.6, 0.22, 0],
    [0.61, \glass, 554, 0.55, 0.2, -0.25], [0.62, \glass, 831, 0.6, 0.18, 0.2],
    [0.635, \glass, 1109, 0.55, 0.12, -0.1], [0.66, \glass, 1661, 0.45, 0.07, 0.45]];
var jobs = [["dojo-a", a, 2.3, 0.7], ["dojo-b", b, 2.5, 0.8]];
var remaining = jobs.size;
jobs.do { |job|
    var events = [[0, [\d_recv, skin.asBytes]], [0, [\d_recv, glass.asBytes]], [0, [\d_recv, rise.asBytes]],
        [0, [\d_recv, room.asBytes]], [0.001, [\s_new, \glassRoom, 1000, 1, 1, \wet, job[3]]]];
    job[1].do { |hit|
        events = events.add([0.003 + hit[0], [\s_new, hit[1], -1, 0, 1,
            \freq, hit[2], \len, hit[3], \amp, hit[4], \pan, hit[5]]]);
    };
    Score(events.add([job[2], [0]])).recordNRT(outputFilePath: dir +/+ (job[0] ++ ".wav"),
        sampleRate: 48000, headerFormat: "WAV", sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(2),
        action: { |status| if(status != 0) { 1.exit }; remaining = remaining - 1; if(remaining == 0) { 0.exit } });
};
)
