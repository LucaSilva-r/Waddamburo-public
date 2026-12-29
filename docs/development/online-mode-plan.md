# Online mode for skins (plan, 2026-12-06)

Provider names: `lobby.*` (not `online.*`: that is a translation-key prefix the language tests scan for).

Online play becomes a mode of its own on Waddamburo's frontend, entered from the main menu like the dan dojo, drawn by
the skin's own movie. Today it is Green-shaped: an engine-drawn `OverlayMenu` (`App/Online/RoomOverlay`) over Song
Select, opened by a hit on the Online spine; no skin can draw it. Starter and Drumhead have no online at all.

Green's frontend keeps its overlay as it is (frozen, like its other workarounds); both drive the same logic.
**Green adapts to the engine, not the reverse** (user, 2026-12-06): the lobby screen is the online system; Green's
Song Select dance (the chooser's song opening on Song Select for the course) is `SongSelectOnlineFrontend`'s
(`App/Online/OnlineFrontend.cs`), picked with the frontend in `GameShell`. Flows ask `Shell.OnlineMode`, never which
frontend runs. Green lobby movies later read the same names and drop the adapter.

Nijiiro (2026-12-26) uses the same adapter: its entry has an Online board (home, one player who may play online), the
lobby is Waddamburo's own movie with the entry's music, and its Song Select shows the other player as the second side.
Cursor boards travel in Green's numbering (0 back, 1 options, 2 drum sound, then the courses); `games/nijiiro/skin` has no
drum sound board and converts both ways. Its results return to the room by themselves after 20 seconds.

## Decisions (user, 2026-12-06)

- Online is a **mode**: `session.start("online")` → the **online lobby** screen. Not part of Song Select.
- While the partner picks, the waiting player sees a **live preview** of what the picker is browsing.
- The waiting player picks their **course in the lobby movie** (song card + course picker); they never see Song Select.
- After a song's results both players go **back to the lobby room**, not Song Select.
- Extras: **ready flags**, **quick chat / emotes** (fixed set, no free text), **session scoreboard** (the room's songs
  and wins), **partner profile card**.
- Two players only (the link is built for two). No spectators, no free-text chat.

## Shape

```
entry ──session.start("online")──► online lobby ──(my turn) lobby.chooseSong──► Song Select (online)
                                       ▲   │                                         │ song.start
                                       │   └──(their pick arrives) course in lobby ──┤
                                       │                                             ▼
                                       └──────────── results ◄──── song (2 lanes) ◄── rainbow (held until both ready)
```

- Screen `online` (`FlowScenes.Online`, `screen.name` `online`), scene key `online`, role `online-lobby`.
- Song Select in a room: `screen.name` stays `select`; it gets `match.*` names (`Wd.has("match.turn")`), and its back
  returns to the lobby, not the entry. Modes add names, never multiply screens (free-movies.md).
- Network: everything new is a peer message on `RoomMessages` (JSON, kinds unknown to an older game are ignored by
  its switch), so no server change. New kinds: `preview` (the picker's cursor, throttled), `ready`, `emote`,
  `profile`, `tally` (the scoreboard, host's copy authoritative).

## Provider names (scope `online`, unless said)

State:

| Name | Type | Says |
| --- | --- | --- |
| `lobby.page` | text | `warning` (first time: IP shown), `share` (may your song go to them), `home`, `rooms` (public list), `prompt` (typing), `searching` (quick play), `room` |
| `lobby.status` | text | the banner line, in the player's language (connecting, waiting for a guest, receiving 40%…) |
| `lobby.field` / `lobby.fieldHint` | text | the text prompt (room name, password, code) as typed, with its cursor; the engine types (as `search.field`) |
| `lobby.typed`, `lobby.prompt` | text | the prompt's text alone (a password as stars), for a skin's own field; which prompt: `name`, `password`, `code` |
| `lobby.name`, `lobby.title`, `lobby.dan` | | this player's card |
| `room.name`, `room.code` | text | the room; code only to its host |
| `room.isHost`, `room.isQuick`, `room.public`, `room.locked` | bool | |
| `room.choice` | text | `host`, `guest`, `turns` |
| `rooms.count`; lists `rooms.name`, `rooms.locked` | | the public rooms (refreshed while `lobby.page` is `rooms`) |
| `partner.joined` | bool | someone is in the room and linked |
| `partner.name`, `partner.title`, `partner.dan`, `partner.link` (`direct`/`relayed`), `partner.ping` (ms) | | the profile card; avatar in fill `partner/avatar` |
| `partner.ready`, `me.ready` | bool | ready flags |
| `match.turn` | text | `mine`, `theirs`; no value while not linked |
| `match.phase` | text | `choosing`, `transfer` (song going over), `course` (their pick came: choose yours), `waiting` (picked, waiting for them), `loading` |
| `preview.title`, `preview.subtitle`, `preview.levels`, `preview.kind`, `preview.path` | text | what the picker's cursor is on (live) |
| `pick.title`, `pick.subtitle`, `pick.levels`; list `chart.*` (as select's) | | the picked song, its charts for the course picker |
| `tally.count`; lists `tally.title`, `tally.myScore`, `tally.theirScore`, `tally.winner`; `tally.myWins`, `tally.theirWins` | | the room's songs so far |

Events: `partner.emote(id)`, `partner.arrived`, `partner.left`, `online.notice(text)`.

Requests:

| Request | Does |
| --- | --- |
| `online.consent(yes)` | answers `warning` / `share` |
| `lobby.quickPlay`, `room.host`, `room.joinCode`, `rooms.show`, `room.join(index)` | the lobby's home rows; `room.host` / `room.joinCode` / a locked room open the prompt |
| `lobby.submit`, `lobby.cancel` | the prompt (Enter/Escape also do it) |
| `room.set(key, value)` | host: `choice`, `public`, `password` (opens the prompt) |
| `room.leave`, `lobby.back` | leave the room / step back a page / to the entry from `home` |
| `me.ready(yes)` | ready flag |
| `online.emote(id)` | sends one of the skin's emotes (ids 0-15; the skin names them) |
| `lobby.chooseSong` | my turn: Song Select (online) |
| `select.course(course)`, `course.start` | the waiting player's course for the pick (as select's names) |

Song Select in a room adds `match.turn`, `partner.*`, `lobby.status`; its cursor goes to the partner as `preview`.

## Testing without a server (dev workflow)

`eng/online-local.sh <game-root> [out] [game args]` starts two games (Host, Guest) on this machine with
`WADDAMBURO_ONLINE_LOCAL=1`: no server, no account, Waddamburo's frontend, scratch settings. The first to Host (or
Quick play) opens a local room on loopback TCP 47613; the other joins it with Join (or Quick play). They swap their
link offer and profile there, then the usual `PeerLink` runs over loopback, so everything above the link (messages,
song transfer, hits) is the real thing. One guest per local room. Test: `LocalRoomTests`.

## Phases

1. **Split** `RoomOverlay` into `OnlineLobby` (state, actions, prompts, room watching; no drawing) and the overlay
   (Green's look over it). Green unchanged, checked by hand (quick play between two local games).
2. **Lobby screen**: `FlowScenes.Online`, `WaddamburoScreens` scene `online`, `session.start("online")`, the names and
   requests above minus the extras; minimal `song_select`-free lobby movies in both skins (Starter plain, Drumhead on
   its dial look). The entry's mode list gets Online (greyed with two drums or without an account / server).
3. **Turns as a mode**: picker → Song Select (online) → back to lobby on back; partner's pick arrives in the lobby
   (`match.phase` course, `chart.*`, `course.start` → the usual cover); results → lobby room. `preview` messages.
4. **Extras**: ready flags (song cover waits for both when either uses ready), emotes, profile card, tally.
5. **Docs**: WdNames entries (the reference), free-movies.md "Online" section; delete this plan.

## Open

- Green's frontend could later use the lobby screen too (with `free_movies`); not planned.
- Rematch (same song again) — a ready-flag variant; add if asked.
