# flow.as: a skin says which screen comes next

Status: **design for review, nothing built** (2026-12-28).

## In short

- A skin may bring one script, `flow.as`. When a screen is over, the engine asks it what to show next.
- The engine keeps every rule (credits, songs left, revival, who plays, saving). The script only chooses among screens.
- A skin without `flow.as` gets today's order. Nothing changes for existing skins; `contract` stays 2 (names are added only).
- **It will not make Green or Nijiiro free of C#.** See "What it cannot do".

## What the script looks like

It uses what skins already have: events, `Wd.get` and `Wd.request`. Green's end of an arcade song, complete:

```actionscript
Wd.on("flow.ended", function(screen) {
    if (screen == "result") {
        if (Wd.get("ai.rankUp"))              Wd.request("flow.show", "aiRankUp");
        else if (Wd.get("ai.reward"))         Wd.request("flow.show", "aiReward");
        else                                  afterSong();
    } else if (screen == "aiRankUp" && Wd.get("ai.reward")) {
        Wd.request("flow.show", "aiReward");
    } else if (screen == "aiRankUp" || screen == "aiReward") {
        afterSong();
    } else if (screen == "retry") {
        Wd.request("flow.show", Wd.get("revival.result") == "success" ? "select" : "gameover");
    } else if (screen == "aiRemind") {
        Wd.request("flow.show", "gameover");
    } else if (screen == "gameover") {
        Wd.request("flow.show", "logo");
    }
});

function afterSong() {
    var next = Wd.get("credit.next");         // the engine's rule: song, revival or end
    if (next == "revival")                    Wd.request("flow.show", "retry");
    else if (next == "song")                  Wd.request("flow.show", Wd.get("credit.online") ? "online" : "select");
    else if (Wd.get("ai.battle"))             Wd.request("flow.show", "aiRemind");
    else                                      Wd.request("flow.show", "gameover");
}
```

New names: the event `flow.ended`, the request `flow.show` (screen, optional cover), and the states `credit.next`,
`credit.online`, `ai.battle`, `ai.rankUp`, `ai.reward`. Screens keep the names `screen.name` already uses, plus the few it lacks.

## How it runs

- One hidden player with no pictures, created at boot, running `flow.as`. It is asked at a screen's end, never every tick.
- The engine finishes its own work first (saves the play, pays the medals), then asks, then fades. The script cannot skip that work.
- `flow.show` is refused, with the reason in the log, for a screen the frontend does not have, or one the rules forbid now
  (`retry` when no revival was earned, `select` when the credit is over).
- No answer, an error, or a refused answer: the engine's default order goes on, and the player sees a notice. A broken
  script never leaves the game stuck. The existing script instruction limit covers endless loops.
- `--skin-dev` reloads it like any other script.

## What stays in the engine

| Kept | Why |
| --- | --- |
| Credits, coins, songs per credit, revival, saving, medals | decided 2026-12-02: a rule never comes from a skin |
| Song Select to the song and to the results | loading, the cover and the music are timed together, and online play hooks in there |
| Online, dan course, calibration, player setup, service menu reset, Escape menu | they interrupt any screen, whatever the skin's order |
| Preloading (`ScreenGraph`) | keeps its table; a screen missing there only costs a load |

## What it cannot do

The idea was that Green and Nijiiro become skins with no C#. The order of screens is a very small part of them:

| C# today | Lines | Can `flow.as` replace it? |
| --- | --- | --- |
| Green: attract and end-of-credit flows | 627 | partly: the order, perhaps 100 lines. Music timing, the demo song, medals and the revival stay |
| Green: the rest (`Skins.Green` and its module) | about 9,150 | no: it answers what the game's own movies call, reads their art and sounds |
| Nijiiro: `Skins.Nijiiro` and its module | about 7,400 | no: it runs the game's Lua screens, reads its files and sounds |

What removes that code is replacing a game's screen with a script of ours on its art, as already done for both games' entry and
Song Select. Each replaced screen lets its host code go. That works without `flow.as`.

So `flow.as` is worth building **for skins** (their own attract loop, order and end screens), not to shrink the modules.

## Trial

1. Green's end of a credit only (the script above), since it has the most branches: revival, AI battle, game over.
2. `eng/flow-smoke.sh` before and after: same scenes and results. Plus one test per branch, and one each for a script with an
   error, with no answer and with a forbidden screen.
3. **Keep it** if the order leaves `CreditEndFlow` and the engine side stays under about 200 lines. **Else revert**: it is one commit.
4. Then Waddamburo's boot and results, and Green's attract loop. New screens a skin invents come after that, if a skin wants one.

## To decide

1. Is it wanted for skins, given it does little for the modules? The alternative for step 3 is to replace the next game screen
   with our own script (Nijiiro's normal results, as agreed earlier for a trial).
2. Does "a rule never comes from a skin" still hold? The design assumes yes.
