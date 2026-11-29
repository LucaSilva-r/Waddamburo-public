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
var phrase = { |beat, notes|
    notes.collect { |n| [n[0]*beat, n[1].midicps, n[2]*beat, n[3], n[4]] }
};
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
// The fill tightens around one resonance. Outcome strikes use the menu's
// 277/554/831 Hz glass family and leave space for the room to decay.
queue.("results", "result-gauge-fill", [[0, (0..12).collect { |i|
    var x = i / 12;
    [0.55 * (1 - ((1-x).squared)), 812 + (48*x.squared), 0.042 + (0.025*x),
        0.12 + (0.065*x), sin(i * 2.2) * 0.25]
}]], 1.04, 0.38);
// Score rows are [beat, MIDI note, ring length in beats, level, pan].
// Bass and upper voices share the same struck-glass instrument as the menu.
queue.("outcomes", "result-clear", [[0, phrase.(0.32, [
    [0,66,1.4,0.24,-0.13], [0,54,1.7,0.25,0.06], [0.75,70,1.0,0.23,0.12],
    [1.5,73,1.8,0.25,-0.06], [1.5,61,1.4,0.17,0.21],
    [3,70,1.2,0.21,0.1], [4,66,2.5,0.26,0], [4,54,2.3,0.23,-0.22],
    [4,61,1.9,0.16,0.23]])]], 2.65, 0.60);
queue.("outcomes", "result-full-gauge", [[0, phrase.(0.30, [
    [0,66,1.6,0.28,-0.12], [0,54,2,0.27,0], [0.5,70,1,0.21,0.12],
    [1,73,1.6,0.26,0], [2,75,1.6,0.25,0.14], [2,59,2,0.25,-0.2],
    [3,78,2,0.28,-0.08], [4.5,77,1,0.22,0.17], [4.5,61,1.4,0.23,-0.18],
    [5.5,78,3,0.28,0], [5.5,54,3,0.27,-0.18], [5.55,70,2.5,0.19,0.24]
])]], 3.2, 0.70);
queue.("outcomes", "result-perfect", [[0, phrase.(0.29, [
    [0,73,1.8,0.27,0], [0,54,2.6,0.27,-0.16], [1,78,1,0.23,-0.22],
    [1.5,82,1,0.22,0.22], [2,85,2.4,0.26,0], [2,58,2,0.22,0.12],
    [3.5,82,1,0.2,-0.16], [4,83,2.1,0.25,0.06], [4,59,2.6,0.26,-0.2],
    [5.5,80,1.2,0.22,0.18], [6,85,1.5,0.24,0], [6,61,2,0.25,-0.18],
    [7,89,1.2,0.20,0.22], [8,90,3.6,0.24,0.05], [8,54,3.6,0.29,0],
    [8.06,73,3,0.19,-0.27], [8.15,82,3,0.18,0.29]
])]], 4.05, 0.78);
queue.("outcomes", "result-fail", [[0, phrase.(0.40, [
    [0,69,1.8,0.24,0.08], [0,54,2,0.25,-0.18], [1,68,1.4,0.21,-0.09],
    [2,64,2.4,0.24,0.02], [2,49,2.3,0.24,0.15], [3.75,61,1.1,0.18,-0.14],
    [4.75,54,2.8,0.25,0], [4.75,42,3,0.30,-0.05], [4.8,57,1.9,0.13,0.2]
])]], 3.6, 0.47);
remaining = jobs.size;
if(remaining == 0) { "Unknown render group".postln; 1.exit };
jobs.do { |job| render.valueArray(job) };
)
