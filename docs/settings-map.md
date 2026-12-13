# Settings map

In Home mode, open **Escape → Settings**. In Taiko Green and the stock Waddamburo skin, choose **General → Settings layout** to switch between Sidebar and Pages. Reopen Settings to apply the layout. Shift+Escape opens the built-in menu.

In Sidebar, use left and right when you aren't editing a value to jump between sections. In Pages, choose a section from the main list. Both layouts open the same submenus. The arcade Service Menu uses pages.

## Main sections

| Section | Settings and actions | Submenus |
| --- | --- | --- |
| General | Language, Song Titles, Notifications, Texture language on Green, Settings layout when supplied by the skin | |
| Gameplay | Auto Play, Green's Timer Freeze, arcade Number of Stages | Song Select on Green, Background Video, Lyrics |
| Timing | Audio Offset, Input Offset, Timing Indicator, Calibrate Audio from Home song selection | |
| Controls | Mouse Controls, Drum Debounce, Retry Hold, Green's Mouse Buttons | Controller, Drum Pad Bindings, Button Bindings, Touch Drum on mobile, I/O Test |
| Sound | Master, music, drum, effects, voice, menu and attract volumes, stereo panning, mute in background, drum sound in songs | Advanced Audio |
| Display | Fullscreen, Resolution, Refresh Rate, VSync, Frame Queue, Frame Limit, Interface Size, Long Titles | Scaling & Borders, Performance |
| Skin · Waddamburo | Skin picker and the active skin's options. The stock skin includes screen shape, note animation, flying notes, Go-Go effects, combo announcements, points, gauge, judgement counts, drum animation and hit judgement. | |
| Gameplay visuals · Green | Arcade Timer & Song Number, Gameplay skin, Preset, Reset Visual Effects | Stage & Characters, Notes & Hit Effects, Score & HUD |
| Libraries · non-mobile | Custom TJA Songs, osu!lazer Songs, osu!stable Songs, Add a Release or Nijiiro, Cache Folder, Rehash Library | Arcade Releases, Wii / Wii U, Nijiiro |
| Network | Discord Status, Upload Custom Songs, Upload Disabled Banner | Devices in Home, Server Connection |
| Coins & Cards · arcade | Coin Value, 1P Game Cost, 2P Game Cost, Free Play | Cards & Pairing |
| Bookkeeping · arcade | Power and play times, play ratio, play, coin and power counts, initialization | |
| Developer · dev builds | Autoplay P1 (live), Keep playing unfocused | |
| System | Version, available update, clock, Green import or frontend switch, Game Mode on non-mobile Green, AppImage desktop entry or Switch forwarder where supported | |

## Submenus

| Path | What you can change or check |
| --- | --- |
| Gameplay → Song Select | Random Song Spine, Show Oni, Fast Song Scrolling, Hide tutorial folders |
| Gameplay → Background Video | Playback, dimming, scaling, bottom lane, lane opacity, UI opacity and video frame rate |
| Gameplay → Lyrics | Enable lyrics, position X and Y, scale, outline RGB and background, with live preview |
| Controls → Controller | In Menus, Vibration, First Controller |
| Controls → Drum Pad Bindings | Player, keyboard/controller/MIDI, guided setup, four pad bindings and reset |
| Controls → Button Bindings | Device and Home actions including screenshot. Arcade has coin, service, screenshot and both card buttons. |
| Controls → Touch Drum | Mode, layout and opacity. Single has size, tilt and height. Split has edit and reset. |
| Controls → I/O Test | Test pad inputs. Arcade also tests drum sounds in Sound. |
| Sound → Advanced Audio | Output Mode on Windows and Linux. Shared has Audio Buffer, Exclusive has Exclusive Period, ASIO has driver, outputs and buffer. Non-mobile, non-ASIO output also has a device picker. |
| Display → Scaling & Borders | Letterbox Size, X and Y below 100%, Upscaling and Background Upscaling. Non-mobile only. |
| Display → Performance | Performance Overlay, Record Performance on non-mobile, Bake All Textures and Run Benchmark on non-mobile Home |
| Gameplay visuals → Stage & Characters | Backgrounds, stage floor, dancers, crowd, runners, drumroll dancers, character backdrop and player character |
| Gameplay visuals → Notes & Hit Effects | Go-Go effects, note animation, drum lights, flashes, hit explosions, flying notes, note labels, bar lines and three judgement effects |
| Gameplay visuals → Score & HUD | Score pop-ups, combo milestones, drumroll counter, gauge flames, soul gauge, score and combo panel, nameplate, song information, end banner and Waiwai effects |
| Libraries → Arcade Releases, Wii / Wii U or Nijiiro | Review, remove or add installations. Delete on an osu! folder in Libraries clears that folder. |
| Network → Devices | Pair devices and transfer libraries |
| Network → Server Connection | Server, cabinet ID and token status in arcade, connection status, last check, response time and Test Connection |
| Coins & Cards → Cards & Pairing | Card Reader on supported desktops, Pairing Code and, when enabled, Card Linking |

## Visibility and defaults

- **Display** shows Resolution and Refresh Rate together in Windows exclusive fullscreen, including at native resolution. Exclusive mode hides Frame Limit. Leaving settings previews a changed display mode for 15 seconds. Choose Keep to save it. Revert, Escape or timeout restores the old mode and preserves other edits. VSync reveals Frame Queue.
- **General** offers Texture language when multiple texture languages are available. **Sound** follows frontend support for voice and attract mode. Mobile hides fullscreen, mouse and Discord controls, background mute and performance recording.
- **Gameplay visuals** replaces Skin on Green. Changing a visual switch starts from the active preset and selects Custom. Reset Visual Effects restores Full and clears the custom switches. Gameplay skin and Arcade Timer & Song Number stay unchanged.

The [service menu](../src/Waddamburo.App/Home/ServiceMenu.cs) builds the navigation tree from the [settings catalog](../src/Waddamburo.App/Home/SettingsCatalog.cs), [Green visual switches](../src/Waddamburo.Game/Flow/GreenVisual.cs) and [skin options](../movies/skin.json). [OverlayMenu](../src/Waddamburo.App/Home/OverlayMenu.cs) expands the first level for the sidebar.
