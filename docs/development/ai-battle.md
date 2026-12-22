# Online AI battles

Online battles use a server-issued setup and the same `AiBattleSimulation` in live
play and `--rescore`. The setup freezes the seed, model version, chart hash, course,
options, support level, and the player's previous verified timing statistics.
Client-reported sections, timing, wins, and points are provisional; TaikOnline
replaces them after running the replay through the shared simulator.

## Starting a battle

`POST api/wdb/ai/battles` uses the usual home or cabinet authentication. Its JSON
body contains `chart_sha256`, `base_sha256`, `course`, `options`, `support_level`,
and `version`; cabinets also supply `baid`. Standard play uses the same played and
base hash. Support play hashes the deterministic `ChartSimplifier` result and
names its unsimplified base separately.

The response is an `AiBattleSession`: `id`, `seed`, `version`, `chart_sha256`,
`course`, `options`, `support_level`, `ranked`, `points`, `wins`, `hit_median_ms`,
and `hit_variance`. The timing pair may be null. Repeating an unplayed setup
returns the same session and seed. A setup binds to one player's one play ID.

Without a connection, a signed-in player's battle still counts: it plays with a
local seed and the frozen online tuning, and uploads later with its seed, base chart
hash and AI-don's starting timing; the server creates the setup from them and
verifies it the same way. A local guest's battle never uploads (installation tuning).
An unapproved chart gets an unranked setup, which earns no online points or reward
wins. Development and nightly clients retain their existing upload restrictions.

## Replaying and awarding

AI uploads include the normal player replay, the setup ID as `ai_session_id`, and
the seed even when the options do not need randomness. Every AI play is retained,
including losses and failed gauge clears. Normal and Dan failures remain local.
AI plays' ordinary scores use the normal score boards and ordinary rescoring.

TaikOnline supplies the scorer with trusted `ai_battle` context: `version`,
`support_level`, `base_notes`, `base_source`, and the prior timing pair. The notes
use the existing base64 gzip canonical chart format. The scorer verifies support
charts against `ChartSimplifier`, then returns `ai_battle` with `version`,
`sections` (`W`/`L`), `level`, timing, and per-section `counts` for player and AI.
An unsupported or mismatched battle produces `ai_error` while preserving a valid
ordinary score result.

Only verified battles on approved bases count toward online progress. A battle
win can count without a gauge clear, including on a support chart. Rank points
require a win, a gauge clear, the standard chart, and the rank's star threshold.
The existing Green ladder supplies the base point and first-win/high-level
bonuses. The server recalculates points in play order after delayed uploads,
rescoring, and moderation. Synced server results replace provisional local awards.

## The model

This is a Waddamburo implementation choice, not an assertion about the original
game's random algorithm. Online tuning freezes the project's fallback ghost
parameters; local play can use installation tuning. The random stream is pinned
xorshift32. Both sides normalize notes to canonical chart bytes, and generated
offsets use whole microseconds. Decisions and section boundaries follow chart
events rather than rendering frames. The AI follows the player's branch. Copied
roll totals do not influence the section winner.

AI-don hits every note dead on (a 良) until the player's first 可 or 不可; from then
on the ghost model plays. Its random draw still happens for each note, so the stream
stays aligned. Decisions are made 200 ms ahead, so notes inside that lead after the
slip are still perfect.

Both sides compare the same chart notes in each section: a note belongs to the
section containing its scheduled time, including when it is hit early or late. Each
section waits until its notes' judgement windows finish. Ties go to the player, so a
Donderful Combo wins every section. The live counters and territory needle read the
simulator's section counts.

The model is version 2. Any change to the AI's presses or verdicts needs a new
version, keeping older versions so stored battles rescore the same; a test pins the
generated presses. A battle keeps the version it was played with (`ai_version`) and
the server judges it by that one.

- Version 1: songs whose last note comes before 60 s have 3 sections, others 5.
- Version 2: before 100 s, as the games do.

## Nijiiro's rewards

Nijiiro gives titles, costumes, puchi characters and songs at set win counts. The list comes from
the installation (`datatable/reward`, release type 42), and the wins are the same ones Green counts.
A won battle hands out the rewards since the last one the player got on this PC, three at most, so a
player with many Green wins catches up over a few battles. The results' script shows them and asks
whether to put a title or costume on.

A player has one profile on TaikOnline for both games. Titles and costumes put on go there
(`PUT api/wdb/rewards/nijiiro`), a costume into the set chosen at the entry, with the win count handed
out so another machine does not repeat it. The server owns the same reward table and gives an item once
the wins are verified, so it may refuse one for a while. `NijiiroRewards` (`nijiiro-rewards.json` beside
the settings) shows what was put on meanwhile and sends it again at each scene, for a day at most.

Nijiiro numbers its costumes and titles as Green does and adds to them. Green draws the default for a
costume part it lacks and the plain plate for a title plate it lacks; its costume editor keeps them.

A home guest without a profile gets no rewards. A declined costume is in the costume editor afterwards, a
declined title in the website's list of official titles. Reward songs are not locked before they are won.
Puchi characters are kept as worn but not drawn: the Nijiiro frontend draws none yet.

## Remaining progression work

The normal ladder reaches rank 10. The challenge folder required for higher ranks
is not implemented. Win milestones can be displayed, but titles, songs, and
costume unlocks are not granted on the Green frontend (Nijiiro has its own, above).

## Song metadata visibility

The normal `song_info` and battle `ai_song_info` movies expose the same title,
genre and stage slots (an asset-derived relationship checked on user-supplied
movies). The host binds the song title in either movie. HOME mode with the arcade
HUD disabled hides the stage slot through host visibility rather than alpha, so
its authored fade-in cannot reveal it later. Course stages and replay/practice
labels remain visible.

AI battle hides the complete metadata panel when the battle's victory/defeat
animation starts, using the same result-start state that schedules the later
results screen. Visibility is reapplied before rendering to cover clips recreated
by animation. This is an independently implemented presentation policy with
synthetic regression fixtures; no movie content or scripts are included.
