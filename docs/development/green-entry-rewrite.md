# Green home entry

Set `WADDAMBURO_GREEN_ENTRY=1` to try the new entry in home mode. It is off by default. Arcade mode always runs the installed entry code. With `--skin-dev=skins/green`, the next load reads `skins/green/entry/main.as` from the working tree. Otherwise Green uses the installed skin script. A missing script leaves the old entry in place.

## How it runs

GreenSkin uses MovieRescript to replace the first-frame program of the player's installed entry movie in memory. The timelines and their callbacks stay. Green reuses the Online text artwork from EntryOnlinePatch, skipping its extra board and script hooks. A copied placement gives the row its fifth board.

PlayerSetupFlow owns profile choices, readiness and pairing. Both home frontends publish the same per-drum `seat.*` values and accept `seat.press`. Green keeps its name boards, animated arrows and native overlay for arbitrary account names, codes and status text. The script runs the stands and costume smoke. The host publishes `seat.model` at the look swap and emits `seat.change` when the smoke starts. Previewing a profile never joins a player.

Confirmation joins the chosen drums in EntrySession. The script reads `player.joined`, `entry.battle`, `entry.shop` and `lobby.available`. It handles the board animation, the decision callback and the exit to `session.start`. Play follows the existing session rule for two players and opens Waiwai. The other routes are AI battle, the reward shop and Online. Availability depends on installed support, profiles and services. A guest sees a locked shop when the service is available.

The entry takes the pointer directly. Tap beside a stand to change its profile, or on its character or name to confirm. Tap another board to move and the highlighted board to decide. A hit on an unjoined drum reopens setup. Tab and Back from modes reopen the current choices. Back from setup returns to attract, or restores the previous players and song list when cancelling a join from there. Escape opens pause.

## Dress-up

The dress-up board follows AI battle and precedes the shop. Every joined drum gets a panel on its own side. Rims browse and Don accepts. Tap a neighbouring icon to move or the centre to accept. Choose a preset, remove the costume, take the surprise outfit, choose a whole costume, or pick a body followed by a head. The stand previews changes under smoke.

Each confirmation closes one panel. After the last one the players depart for ordinary play, including Waiwai for two. Back while a panel is open cancels both choices and restores the looks from entry. The movie uses `entry.consumeBack` during `entry.back` to keep setup closed.

Green publishes the same choices it supplies to the installed entry. The per-drum `costume.whole`, `costume.body` and `costume.head` lists include the worn and preset items alongside the guest or account selection. The `costume.outfit` list supplies the starting look, presets and surprise. Entry changes the active Don for play. Persistent account editing remains in the Don room.

## Remaining work

Cue timing has not been checked by ear. Coins, countdowns and cards remain on the existing arcade path.

For verification, run the shipped skin tests in Waddamburo.App.Tests and compare muted captures with the switch off and on. Use the same profile configuration, server availability and drum inputs. Compare the board and stand animations from the deciding hit. The final scene switch also waits for real-time voice playback, so its tick can vary with rendering speed.
