// Render beside this file. Each strike combines a gliding body and a short rim partial.
(
var dir = thisProcess.nowExecutingPath.dirname;
var def = SynthDef(\peg, { |hz=410, length=0.09, gain=0.4, rim=2.72|
    var env = EnvGen.ar(Env.perc(0.0015, length, curve: -6), doneAction: 2);
    var pitch = hz * (1 + (0.18 * EnvGen.ar(Env.perc(0.0005, 0.014))));
    var body = SinOsc.ar(pitch);
    var edge = SinOsc.ar(pitch * rim) * EnvGen.ar(Env.perc(0.0008, 0.019));
    Out.ar(0, (body + (0.48 * edge)) * env * gain);
});
var render = { |name, hits, end|
    var events = [[0, [\d_recv, def.asBytes]]];
    hits.do { |h|
        events = events.add([h[0], [\s_new, \peg, -1, 0, 0,
            \hz, h[1], \length, h[2], \gain, h[3], \rim, h[4]]]);
    };
    events = events.add([end, [0]]);
    Score(events).recordNRT(outputFilePath: dir +/+ (name ++ ".wav"),
        sampleRate: 48000, headerFormat: "WAV", sampleFormat: "int16",
        options: ServerOptions.new.numOutputBusChannels_(1),
        action: { |status| if(status != 0) { 1.exit }; renders = renders - 1; if(renders == 0) { 0.exit } });
};
var renders = 3;
render.("menu-move", [[0.001, 405, 0.086, 0.39, 2.68]], 0.092);
render.("wheel-step", [[0.001, 720, 0.031, 0.22, 3.43]], 0.036);
render.("song-start", [[0.001, 320, 0.09, 0.37, 2.68], [0.077, 480, 0.08, 0.32, 2.68],
    [0.17, 640, 0.22, 0.36, 2.68], [0.17, 320, 0.15, 0.17, 2.01]], 0.40);
)
