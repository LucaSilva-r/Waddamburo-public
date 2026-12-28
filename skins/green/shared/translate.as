// What several of Green's movies ask alike, for their translators: runs before each of them.
_global.Green = {
    // The game's one numbering of Don-chan's motions.
    MOTIONS: {
        m5: "don_swing01",
        m30: "don_result_in", m31: "don_result_loop",
        m32: "don_result_clear", m33: "don_result_clear_loop", m34: "don_result_clear_koshibai",
        m35: "don_result_failure", m36: "don_result_failure_loop", m37: "don_result_failure_koshibai",
        m38: "don_result_full", m39: "don_result_full_loop", m40: "don_result_full_koshibai",
        m41: "don_result_percious", m42: "don_result_percious_loop", m43: "don_result_percious_koshibai",
        m48: "don_entry1P_cosch_out", m53: "don_entry2P_cosch_out",
        m56: "don_fukkatu_face01", m57: "don_fukkatu_face02", m58: "don_fukkatu_face03",
        m59: "don_fukkatu1P_success", m60: "don_fukkatu2P_success",
        m61: "don_general_loop",
        m74: "don_select1P_out", m76: "don_select2P_out",
        m78: "don_result2P_failure", m79: "don_result2P_failure_loop"
    },

    // A player's (0 or 1) motion, then the one it loops. A negative number is none.
    motion: function(player, once, loop) {
        if (player == 0 || player == 1)
            Wd.request("don.motion", Green.MOTIONS["m" + once], Green.MOTIONS["m" + loop], player + 1);
    },

    // The movies that ask through ExternalInterface.
    externalMotion: function(name, player, once, loop) {
        if (name == "DonMot") Green.motion(player, once, loop);
    },

    // AI battle's movies: PlaySound(type, cue), by their own SoundConstants.
    AI_BANKS: { b0: "VO_COM", b1: "SE_COM", b415: "VO_AIBTL_INFO", b416: "SE_AIBTL_INFO", b420: "VO_AIBTL_RSLT", b421: "SE_AIBTL_RSLT" },
    aiSound: function(type, cue) {
        var bank = Green.AI_BANKS["b" + type];
        if (bank != undefined) Wd.request("sound.play", bank + "#" + cue);
    },

    // What a battle's movies ask in a song: their sounds (traced cue for cue), and that the last section's effect ended.
    battleSounds: {
        PlayGhostSound: function(kind, cue) { Wd.request("sound.play", (kind == 1 ? "VO_AIBTL_ENSO#" : "SE_AIBTL_ENSO#") + cue); },
        FinishLastSectionEffect: function() {}
    },

    // What the mode tutorials ask, through any of three objects: their music and their two minutes.
    tutorial: function() {
        var track, playing = false, left = -1;
        var asked = {
            PlaySound: Green.aiSound,
            SetBGM: function(music) {
                var name = music.jingle != undefined ? music.jingle : music;
                if (name == track) return;
                track = name;
                playing = false;
            },
            IsReadyStream: function() { return track != undefined; },
            PlayStream: function() {
                if (playing || track == undefined) return;
                playing = true;
                Wd.request("screen.music", track, track == "JINGLE_SILENCE");
            },
            Pause: function() { return false; },
            // Asked on every page; the time only runs on.
            StartTimer: function() {
                if (left < 0) left = 120 * 60;
                Wd.request("timer.resume");
            },
            IsTimeup: function() { return left == 0; }
        };
        asked.SetBGMTutorial = asked.SetBGM;
        asked.IsReadyStreamTutorial = asked.IsReadyStream;
        asked.PlayStreamTutorial = asked.PlayStream;
        _root.createEmptyMovieClip("translatorTimer", 99999).onEnterFrame = function() { if (left > 0) left--; };
        return _global.Lumen = _global.LumenMethod = _global.LumenTutorial = asked;
    },

    // A results movie's name board. These calls end with the board (the first for a lone player), not the player.
    nameBoard: function(d, board, clip) {
        var plate = Wd.get("player.titlePlate", d);
        Wd.call("SetPlayerForPlayerName", d - 1, board);
        Wd.call("SetTitleForPlayerName", Wd.has("player.title", d) ? Wd.get("player.title", d) : "", board);
        Wd.call("SetTitlePanelForPlayerName", plate <= 3 ? plate : 0, board); // Green has four plates
        Wd.call("SetDaniForPlayerName", Wd.has("player.dan", d) ? Wd.get("player.dan", d) : 0, Wd.get("player.danGold", d), board);
        Wd.call("SetNameSizeForPlayerName", 0, board);
        Wd.call("ApplyForPlayerName");
        Wd.request("name.show", clip, d);
    }
};
