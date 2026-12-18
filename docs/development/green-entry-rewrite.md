# Green entry

Green's player entry, in home and arcade mode. On by default since 2026-12-18; `WADDAMBURO_GREEN_ENTRY=0` runs the movie's own code instead, until that host is removed. With `--skin-dev=skins/green`, the next load reads `skins/green/entry/main.as` from the working tree. Otherwise Green uses the installed skin script. A missing script leaves the old entry in place.

## How it runs

GreenSkin uses MovieRescript to replace the first-frame program of the player's installed entry movie in memory. The timelines and their callbacks stay: labels lay out the card countdown, and the costume panel reports each step of its opening. The script places only what the original script placed (the board row, which parts show). Green reuses the Online text artwork from EntryOnlinePatch, skipping its extra board and script hooks. A copied placement gives the row its fifth board.

PlayerSetupFlow owns profile choices, readiness and pairing. Both home frontends publish the same per-drum `seat.*` values and accept `seat.press`. Green keeps its name boards, animated arrows and native overlay for arbitrary account names, codes and status text. The script runs the stands and costume smoke. The host publishes `seat.model` at the look swap and emits `seat.change` when the smoke starts. Previewing a profile never joins a player.

Confirmation joins the chosen drums in EntrySession. The script reads `player.joined`, `entry.battle`, `entry.shop` and `lobby.available`. It handles the board animation, the decision callback and the exit to `session.start`. Play follows the existing session rule for two players and opens Waiwai. The other routes are AI battle, the reward shop and Online. Availability depends on installed support, profiles and services. A guest sees a locked shop when the service is available.

At home the entry takes the pointer directly. Tap beside a stand to change its profile, or on its character or name to confirm. Tap another board to move and the highlighted board to decide. A face hit on an unjoined drum reopens setup; a rim hit does nothing. Tab and Back from modes reopen the current choices. Back from setup returns to attract, or restores the previous players and song list when cancelling a join from there. Escape opens pause.

## Dress-up

The dress-up board follows AI battle and precedes the shop. Every joined drum gets a panel on its own side. Rims browse and Don accepts. Tap a neighbouring icon to move or the centre to accept. Choose a preset, remove the costume, take the surprise outfit, choose a whole costume, or pick a body followed by a head. The stand previews changes under smoke, and a panel takes no confirmation until the smoke clears. Separate parts and whole costumes go on a bare Don, without the worn accessory.

Each confirmation closes one panel. After the last one the players depart for ordinary play, including Waiwai for two. At home, Back while a panel is open cancels both choices and restores the looks from entry. The movie uses `entry.consumeBack` during `entry.back` to keep setup closed.

Green publishes the same choices it supplies to the installed entry. The per-drum `costume.whole`, `costume.body` and `costume.head` lists include the worn and preset items alongside the guest or account selection. The `costume.outfit` list supplies the starting look, presets and surprise. Entry changes the active Don for play. Persistent account editing remains in the Don room.

## Arcade

The same script reads `app.arcade`. The cabinet keeps its touch drum, coin and card overlays. The script ignores direct pointer and Back actions. Coin and service inputs still go through the engine. A coin can open entry without raising either stand. The script checks `credits.toJoin` before requesting `player.join`. Free play needs no credit. Only a paid or free join raises a stand, and only a face hit joins. The second player can join while the boards are open.

The first join starts the 50 second session clock. The indicator layer owns the visible counter and the host plays the countdown warnings. Entry uses `entry.timeLeft` for the decision. In accelerated runs the artwork can reach zero well before the real deadline. Opening dress-up holds the clock until the panels appear and gives at least 15 seconds to choose. At zero the script leaves for ordinary play. A join from song select keeps the original drum, gives it the wait legend and starts a 30 second clock. The new player joins through the usual payment path. Returning from Online restores paid drums before the boards open.

The pairing service and the host handle acceptance, rejected reads, duplicate cards, bands and names. Green exposes `card.dialog` while a read occupies the entry. A negative value blocks input during the read or refusal. The choice has its own 20 second clock while the main clock pauses. Rims select a side and Don assigns the card. Don in the middle opens confirmation. Declining or timing out clears the pending card and restores the prompts. A player can claim a side before it can pay. The profile supplies the look and costume choices, and the boards use the same battle, shop and lobby availability checks as home.

## Remaining work

Remove the old path: the home setup on the movie's own code, the Online board patch's script hooks and the `WADDAMBURO_GREEN_ENTRY=0` way back. Still to check: cue timing by ear, real cabinet pairing and removal, live shop and Online transitions. Name registration, mobile registration, campaign panels and stored-value payment are outside the current entry flow.

For verification, run the shipped skin tests in Waddamburo.App.Tests and compare muted captures with the switch off and on. Use the same profile configuration, server availability and drum inputs. Compare the board and stand animations from the deciding hit. The final scene switch also waits for real-time voice playback, so its tick can vary with rendering speed.
