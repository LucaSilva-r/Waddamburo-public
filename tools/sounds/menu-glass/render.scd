// Render each cue and a continuous audition with a shared stereo room.
(
var dir = thisProcess.nowExecutingPath.dirname;
var voice = SynthDef(\glass, { |freq=620, len=0.13, amp=0.32, pan=0, snap=0.3|
    var env = EnvGen.ar(Env.perc(0.002, len, curve: -5), doneAction: 2);
    var strike = EnvGen.ar(Env.perc(0.001, 0.026));
    var pitch = freq * (1 + (strike * 0.25));
    var bell = SinOsc.ar(pitch, SinOsc.ar(freq * 2.02) * strike * 2.6);
    var air = BPF.ar(WhiteNoise.ar, freq * 4, 0.65) * strike * snap;
    var shine = SinOsc.ar(pitch * [2.005, 1.995]) * 0.21;
    Out.ar(0, Balance2.ar(bell + air + shine[0], bell + air + shine[1], pan) * env * amp);
});
var room = SynthDef(\glassRoom, { |wet=0.38|
    var dry = In.ar(0, 2);
    var early = DelayC.ar(dry.reverse, 0.1, [0.028, 0.044]);
    var tail = FreeVerb2.ar(early[0], early[1], 1, 0.67, 0.38);
    ReplaceOut.ar(0, dry + ((early * 0.42 + HPF.ar(tail, 360)) * wet));
});
var move = [[0, 554, 0.115, 0.33, -0.19], [0.027, 831, 0.15, 0.19, 0.22]];
var step = [[0, 1175, 0.049, 0.22, 0], [0.009, 1760, 0.041, 0.085, 0.21]];
var start = [[0, 277, 0.18, 0.32, 0], [0.023, 554, 0.16, 0.23, -0.38],
    [0.086, 740, 0.16, 0.24, 0.28], [0.144, 988, 0.17, 0.22, -0.24],
    [0.219, 1109, 0.33, 0.26, 0.22], [0.219, 370, 0.31, 0.25, 0],
    [0.234, 831, 0.28, 0.15, -0.36], [0.315, 1661, 0.18, 0.08, 0.48]];
var listEntry = [[0, 740, 0.09, 0.26, -0.26], [0.056, 1109, 0.12, 0.19, 0.28],
    [0.155, 831, 0.25, 0.28, 0.08], [0.159, 554, 0.19, 0.17, -0.15]];
var dojoEntry = [[0, 123, 0.25, 0.42, 0], [0.003, 370, 0.06, 0.2, -0.12],
    [0.19, 554, 0.065, 0.21, -0.32], [0.25, 554, 0.07, 0.25, 0.30],
    [0.39, 92.5, 0.42, 0.43, 0], [0.393, 185, 0.24, 0.19, 0],
    [0.409, 831, 0.48, 0.21, 0.17], [0.424, 1109, 0.36, 0.11, -0.23]];
var errorCue = [[0, 622, 0.09, 0.27, -0.12], [0.002, 659, 0.08, 0.16, 0.15],
    [0.092, 440, 0.16, 0.31, 0.08], [0.097, 220, 0.12, 0.15, -0.08]];
var confirm = [[0, 435, 0.052, 0.28, -0.12], [0.014, 1109, 0.15, 0.22, 0.16]];
var back = [[0, 740, 0.11, 0.22, 0.18], [0.066, 554, 0.16, 0.25, -0.12]];
var lock = [[0, 610, 0.057, 0.25, -0.4], [0.054, 695, 0.06, 0.28, 0.4],
    [0.132, 139, 0.21, 0.4, 0], [0.135, 554, 0.135, 0.21, 0.03]];
var jobs = List.new;
var group = thisProcess.argv.first;
var remaining;
var render = { |name, timeline, end, wet|
    var events = [[0, [\d_recv, voice.asBytes]], [0, [\d_recv, room.asBytes]],
        [0.001, [\s_new, \glassRoom, 1000, 1, 1, \wet, wet]]];
    timeline.do { |cue| cue[1].do { |hit|
        events = events.add([0.003 + cue[0] + hit[0], [\s_new, \glass, -1, 0, 1,
            \freq, hit[1], \len, hit[2], \amp, hit[3], \pan, hit[4]]]);
    }};
    Score(events.add([end, [0]])).recordNRT(outputFilePath: dir +/+ (name ++ ".wav"),
        sampleRate: 48000, headerFormat: "WAV", sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(2),
        action: { |status| if(status != 0) { 1.exit }; remaining = remaining - 1; if(remaining == 0) { 0.exit } });
};
var queue = { |category, name, timeline, end, wet|
    if(group.isNil or: { group == category }) { jobs.add([name, timeline, end, wet]) };
};
queue.("error", "menu-error", [[0, errorCue]], 1.05, 0.53);
queue.("entries", "enter-song-list", [[0, listEntry]], 1.25, 0.61);
queue.("entries", "enter-dan-i-dojo", [[0, dojoEntry]], 1.85, 0.85);
queue.("core", "menu-move", [[0, move]], 0.86, 0.61);
queue.("core", "wheel-step", [[0, step]], 0.46, 0.35);
queue.("core", "song-start", [[0, start]], 1.5, 0.78);
queue.("core", "preview", [[0.12, move], [0.52, move], [0.92, move]] ++
    [1.62, 1.85, 2.02, 2.15, 2.25, 2.33, 2.41, 2.49].collect { |t| [t, step] } ++
    [[3.05, start]], 4.55, 0.61);
queue.("actions", "menu-confirm", [[0, confirm]], 0.95, 0.54);
queue.("actions", "menu-back", [[0, back]], 1.0, 0.54);
queue.("actions", "difficulty-lock-in", [[0, lock]], 1.15, 0.54);
queue.("actions", "actions-preview", [[0.12, confirm], [1.13, back], [2.22, lock]], 3.37, 0.54);
remaining = jobs.size;
if(remaining == 0) { "Unknown render group".postln; 1.exit };
jobs.do { |job| render.valueArray(job) };
)
