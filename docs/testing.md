# Things to test by hand

Everything here has been built and checked only with the command-line preview modes, or not at all, and still needs a real person, real input or another PC. Tick items off as they pass, and note anything that doesn't under **Problems found**. New work adds its untested parts here.

Each item says what to do, then what should happen.

Items marked "by test input" were passed on 2026-12-05, or on the date they give, by a Claude session sending real mouse and key input while nobody was at the PC. They are ticked, but a person hasn't tried them.

## Hotkeys and keys

- [x] **Mute the mic.** Press Pause. → A popup says "Microphone muted" and a red mic appears at the left of the panel. Press Pause again to get "Microphone on", and the red mic goes away. By test input, with Ctrl+Alt+F10: the red mic came and went, and the window in front didn't get the keys. Pause itself wasn't pressed.
- [x] **Swap and mixer hotkeys.** Press Ctrl+F13, then again; press Shift+Backspace, then again. → The output swaps and swaps back; the mixer opens and closes. By test input.
- [ ] **Mic muted elsewhere.** Mute the mic in Windows' sound settings or with a headset button. → The red mic appears within about a second.
- [ ] **New-install hotkeys.** On a new install, on a keyboard without F13, press Ctrl+Alt+F11, then Ctrl+Alt+F12, then Ctrl+Alt+F10. → The output swaps, the volume mixer opens, then the mic mutes. Ctrl+Backspace still deletes the previous word in a text box.
- [ ] **Cheat sheet.** Hold Alt on its own over empty taskbar space. → After about 0.3 s the cheat sheet opens below the taskbar. Let go and it closes. Not possible by test input, because the app ignores keys that a program sends. On 2026-12-05 the sheet was shown in place by sending the app its own message, and it drew correctly in the dark greys.
- [ ] **Cheat sheet leaves shortcuts alone.** Alt+Tab while the cursor is over the taskbar. → It switches windows as normal, and no cheat sheet appears.
- [ ] **Ctrl + Alt with the wheel.** Since 2026-12-19 the key for the wheel and middle-click anywhere is Ctrl and Alt together, not Left Ctrl; the four items below were written and tried with Left Ctrl. Hold Ctrl and Alt and scroll over an ordinary window, then middle-click. → The volume changes, then mutes, and the window gets neither. Ctrl alone with the wheel zooms the app as usual and leaves the volume alone. Letting go of Ctrl and Alt opens no menu in the app in front. Not tried.
- [ ] **Left Ctrl in a full-screen game.** In a full-screen game, hold Left Ctrl and scroll, then middle-click. → The game gets both, and the volume doesn't change. Switch to the desktop and do the same. → The volume changes, at most a quarter of a second after leaving the game. Passed by test input with a borderless full-screen window in place of a game: the window got the scroll and the click, the volume stayed, the panel hid, and an open card closed. With a real game in front, `--status` reported "full-screen app in front: yes"; the scroll in a real game has not been tried.
- [x] **Left Ctrl on the desktop.** With an ordinary window in front, hold Left Ctrl and scroll, then middle-click twice. → The volume changes, then mutes and unmutes, and the window gets neither. By test input.
- [x] **Left Ctrl with a maximised window.** Maximise a window on a screen that has no taskbar, hold Left Ctrl and scroll. → The volume changes. A maximised window is not a full-screen one. By test input.
- [ ] **Left Ctrl over a full-screen video.** Play a video full screen, or press F11 in a browser, hold Left Ctrl and scroll. → The volume doesn't change. This follows from the rule for games; note it under **Problems found** if it should work there.
- [ ] **Another screen's taskbar during a game.** On a PC with a taskbar on a second screen, with a full-screen game in front, move to that taskbar and scroll. → The volume changes, at most a quarter of a second after the cursor arrives.
- [ ] **No menus after the cheat sheet.** With File Explorer, then Word or Excel, in front, hold Alt over the taskbar until the sheet opens, then let go. → The app's menu bar or key tips don't open.

## Audio

- [ ] **Swap between three or more devices.** In the tray menu under **Swap between**, tick a third device, then swap repeatedly. → The swap goes through the devices in the order they were ticked, then starts over.
- [ ] **A device in the list isn't connected.** Unplug one device in the list and swap. → It's skipped. If nothing else is left, a popup names the missing device.
- [ ] **The output in use goes away.** Unplug the output that is playing, or turn off a Bluetooth headset, then bring it back. → Both times the panel's icon and percentage move to the device Windows now uses, within a second or two, and the wheel changes that device's volume. Since 2026-12-05 the app keeps hold of the device between changes instead of looking it up every second, so this is the case to watch.
- [ ] **A different default microphone.** Pick another default microphone in Windows' sound settings while one of the two is muted. → The red mic follows the new microphone's state within a second or two, and Pause mutes the new one.

## Panel

- [ ] **Volume and device.** Change the volume and swap devices. → The panel's device icon and percentage follow within a second. Muting shows "Muted".
- [ ] **System meter.** Start a large download or a CPU-heavy task. → The CPU, RAM and ↓/↑ figures move, and the panel stays the same width.
- [ ] **Meter across a network change.** Switch between Wi-Fi and Ethernet, or connect a VPN, while something downloads. → The ↓/↑ figures carry on within a second or two, with no huge figure at the moment of the change.
- [ ] **Back from a full-screen app.** Play a full-screen game for a few minutes, then switch to the desktop. → The panel is back within about a quarter of a second, and the meter reads sensibly from its second update on.
- [ ] **Explorer restart.** Restart Windows Explorer from Task Manager. → The panel comes back with the taskbar.
- [ ] **What's playing.** Play something in Spotify, a browser or another player. → Its title and artist show on the panel, with a note icon while playing and a pause icon when paused. Seen on 2026-12-05 with a private browser window, which gives no real title.
- [ ] **Skip by scrolling.** Scroll down once over what's playing. → It skips to the next track, once per scroll, however many notches. Scrolling up goes to the previous track.
- [ ] **Play and pause.** Middle-click what's playing. → It pauses. Middle-click again and it plays.
- [ ] **Details of what's playing.** While Spotify or another player plays a track with a cover, run `TaskbarKit.exe --dump-media <folder>`. Pause the track and run it again. → The title, artist, album and app name are right, the position matches the player's and stops moving when paused, and `media-art.png` in the folder is the track's cover. Checked on 2026-12-05 only with a browser tab that gave no real title or cover, and with a test app.
- [ ] **Light taskbar.** Switch Windows to light mode. → The panel draws in black and stays readable. The cards stay dark.
- [ ] **Turning parts off.** Untick each panel part in the tray menu. → That part disappears, and the rest of the panel moves along.

## Cards

- [ ] **A card over a full-screen game.** With a game full screen on the main monitor, bring the taskbar up over it (the Windows key), rest on the launcher and move down onto its card. → The card stays while the cursor is on it, also after the taskbar has gone back under the game, and an item can be clicked. It closes 0.3 s after the cursor leaves. Do the same from a side monitor. Then switch to the game with a card open. → No card is left over it.
- [ ] **A slider let go elsewhere.** Hold a slider on the Sound card, press Alt+Tab, and let go away from the card. → The card closes as usual.
- [x] **Open, swap and close.** Rest the cursor on each part of the panel. → After 0.4 s the part lights and its card opens under it. Slide to another part and the card swaps. Move away and it closes after 0.3 s. By test input, 60 rounds of all five cards in a row: memory and handles stayed level.
- [x] **Media card.** With something playing, open the card under what's playing. Click play or pause, click the progress bar, then drag it. → It pauses and plays; the position jumps to the click, also while paused; a drag moves it once, when the drag comes to rest. By test input with a browser video.
- [ ] **Media card, the rest.** With Spotify or another player that has covers and a queue: → The cover, title, artist and album are the track's. Previous and next change the track, and the card follows.
- [ ] **Media card with two players.** Play music in a music app and open a video in a browser, then open the card. → Both have a button at the foot of the card, the one shown is raised, and one that is playing has a pink note. Click the other: its title, cover and position show, and play or pause, skip and the progress bar act on it alone. The panel, and scrolling and middle-click on it, still follow the player Windows calls current. Move away and open the card again. → It shows the current player. Not tried with real players: the drawing is checked with made-up ones, and the list of sessions was only read.
- [ ] **Media card, a player that comes or goes.** With the card open on the player that isn't the current one, close that player (from another device, or have a video end). → The card goes back to the current one. Start a third player with the card open. → It gets a button at the end within about a second.
- [ ] **Media card, two tabs of one browser.** Play a video in two tabs. → Where the browser gives each a session, the buttons are numbered, and each shows its own tab.
- [x] **Sound card.** Open the card under the volume. Drag the main slider, click the speaker to mute, switch output and back, drag an app's slider, click an app's name to mute it, click the microphone row, and try both buttons. → Each does what it says, and the figure on the taskbar follows. By test input; that the taskbar figure follows at once, rather than a second later, was not checked by eye.
- [ ] **Sound card rows hold still.** With two apps listed, drag one app's slider while the other starts or stops playing. → The rows don't change places during the drag, and only the app being dragged changes.
- [x] **A drag that leaves the card.** Start dragging a slider and wander off the card with the button held. → The card stays open until the button is let go. By test input.
- [x] **Clock card.** Open the card under the time and scroll over the calendar. → The month turns. By test input. The arrows and the way back to today haven't been clicked.
- [x] **Microphone card.** Mute the mic, then rest on the red mic. → A card says it is muted, and its button unmutes. By test input.
- [ ] **System card.** Open the card under the meters. → Each core, memory, network and the heaviest apps update once a second. **Task Manager** at the bottom opens Task Manager. The card has been seen updating; the button hasn't been clicked, because Task Manager runs as administrator and a test session can't close it again.
- [ ] **Graphics on the System card (built 2026-12-23).** Open the card beside Task Manager's Performance page, at rest and with a game running, on both accounts. → Load, video memory and temperature are near Task Manager's for the same card, and the first opening after a start fills in within about a second. The readings have been compared with the card maker's own tool, through `--top`; the open card has not been looked at, nor a game tried.
- [ ] **Graphics on another PC (built 2026-12-23).** On a PC with only the processor's own graphics, one with two adapters, and one with none (a virtual machine). → The first has a Graphics row and no Video memory, the second shows the one with the most memory, the third has neither row. A figure the driver doesn't give is left out. On a laptop that turns its graphics card off, see whether an open card wakes it.
- [ ] **Weather card on a wet day.** On a day with rain coming, open the card under the weather. → Its top shows the sky as it is, with something like "Rain in about 20 min" or "Rain stopping in about 15 min", and a strip under that shows the rain for the next two hours, a bar for each quarter hour.
- [ ] **Panels while Start is open.** Open Start on the main monitor, then on a side monitor, and close it again. → Each panel is back on its taskbar within a couple of seconds of Start closing, and stays. `taskbarkit.log` may say a taskbar wouldn't take its panel and then that it took it back.
- [ ] **The panel's capsules (2026-12-23).** On the main taskbar and the side ones, on a dark and a light taskbar: one line of type, room above and below every part, and the clock and weather with no block until the cursor is on them. The part under the cursor lights.
- [ ] **The meter.** A chip icon and a memory icon with a figure each; amber from 70%, red from 90%. With `panel.showNetwork` on, the speeds beside them.
- [ ] **The swap button.** With two devices ticked under Swap between, the device's icon on the volume tile is a button: it lights on its own, a click swaps the output and the icon changes within a second, and no card opens while the cursor rests on it. The rest of the tile still opens the Sound card. With the Sound card open, moving onto the button keeps the card.
- [ ] **A click opens a card at once.** On every part, on the main taskbar, at its left end and on a side taskbar. A click on a part whose card is open does nothing. Dragging a window's title bar across the panel, and a right-click on the panel, behave as before (the taskbar's own menu).
- [ ] **The left end.** With the icons in the middle, the launcher and the meter sit at the main taskbar's left end and are gone from beside the tray. With many windows open, so that the buttons reach the left end, they come back beside the tray. The same after Explorer restarts, after the screens wake, and while a full-screen app covers the taskbar (both ends hide together). With the Widgets button shown, they sit to its right. Unticking everything under "At the left end of the taskbar" puts all parts beside the tray.
- [x] **The launcher's card.** Opens under its button by resting or clicking. Icons fill in within a moment; an app that is running has a mark under its icon, and the group says how many are. A click starts the item and closes the card. (By test input, 2026-12-13.)
- [ ] **Going to a running app (built 2026-12-23).** Click a launcher item whose app has a window open, behind others and then minimised. → Its window comes to the front and no second copy starts. Start another in its right-click menu starts one. An app only in the tray is started again, which brings its window up. By test input, 2026-12-23: a browser's window came to the front and no second copy started. From minimised, **Start another** and an app only in the tray haven't been tried.
- [ ] **A full-screen app on a side monitor (built 2026-12-23).** Bring a game or a full-screen video to the front on a monitor whose taskbar has a panel. → The panel is gone within about a tenth of a second. Not tried: in the one timing run Windows didn't let the test window come to the front, and the panel then went after 0.3 to 0.7 s, as before.
- [ ] **Controls in the tray menu (built 2026-12-23).** Tray menu → **Controls…**. → The cheat sheet opens in the middle of the screen, and a click, any key or going to another window closes it. Not tried.
- [ ] **Another time zone (built 2026-12-23).** Change the PC's time zone in Settings, then change it back. → The panel's clock follows within a minute and the forecast is fetched again. Not tried.
- [ ] **A small screen (built 2026-12-23).** On a 1366×768 screen or 1080p at 150%. → The panel at the left end leaves parts out before it touches Start, the settings window is whole with Save in sight, and the weather card is whole. Only the panel's fitting is checked, by `--self-test`.
- [ ] **An ARM PC (built 2026-12-23).** Run `install.ps1` on one without .NET. → It installs the x64 runtime and the app starts. Not tried.
- [ ] **An update during a game (built 2026-12-23).** With a game in front, rebuild from the other account. → This copy restarts only after the game has left the front. Not tried.
- [ ] **Start all and Close all.** Start all starts only what isn't running, a little apart, and each window comes to the front in turn. Close all asks once ("Sure?"), then closes the group's windows; an app with unsaved work still asks. An app that only sits in the tray stays.
- [ ] **Changing the launcher in place.** Add at the end of a group: an app from the list (type to narrow it), one from the taskbar, a file, a folder, a link. Right-click an item: Open, Show where it is, Change, Move left and right, Move to another group, Remove. Right-click a group's name: Start all, Close all, Rename, Move up and down, Delete. The card stays open while a menu is up and closes normally after. Each change is in `config.json` at once, and the other account's copy picks it up.
- [ ] **The launcher's windows come to the front.** The name box, the item box, the app list and the file and folder pickers open in front of whatever is on screen, on the monitor the cursor is on.
- [ ] **Group hotkeys.** Set one on the Launcher page of the settings; it starts the group from anywhere and the popup says how many apps. A hotkey another app has is reported.
- [ ] **The tray menu's Launch.** Each group, with Start all and its items.
- [ ] **Claude on the launcher.** New chat, Chats, Projects and New Code open in the Claude app; `claude://claude.ai/recents` and `/projects` are untried. Each session under them opens that Code session. Add a link with a `claude.ai` chat or project address: it opens in the app, not the browser. On a PC without the Claude app the section isn't there.
- [ ] **The launcher on the other account.** Its groups are shared through `config.json`; an app installed for one account only fails to start on the other with a popup, and an app running in the other account's session doesn't count as running.
- [ ] **Many groups.** With enough groups to pass the screen's height, the card widens to six icons across, and past that the wheel moves it: a thin bar at its right edge shows where it is, the places to click move with it, and a menu opened on a moved card acts on the item under the cursor.
- [ ] **A full row.** A group whose last row is full has a small plus beside its name in place of the Add cell; it opens the same menu.
- [ ] **A click on a button under the panel.** With enough windows open that the main panel lies over app buttons, a left click there reaches the button and opens no card.
- [ ] **Half a click.** Press on a panel part, drag off the taskbar, wait a second, release. The next click on a taskbar button works normally.
- [ ] **Icons at the left.** With the taskbar's icons aligned left, the launcher and the meter stay beside the tray and don't sit after the last button.
- [ ] **Opening Start.** Open Start and search on the main monitor and on a side one. The panels on that taskbar stay where they are the whole time and after. Changed on 2026-12-13: before, they went as Start opened and came back up to 2 seconds after it closed. With the user opening Start four times that day, the app kept the same panel windows and the taskbar owned them again after;  and screenshots with Start open on the main taskbar show the panel on it. The user saw the side ones stay.
- [ ] **The levels.** The processor and memory capsules fill and go amber, then red, under load; the volume's follows the wheel and empties when muted; the red microphone shows when muted; the weather's colour follows the weather through a day. On a light taskbar the colours are dark enough to read. Every part still lights, opens its card and takes the wheel where it is drawn, and the swap button still swaps. Seen only in `--dump-panel`.
- [ ] **Everything at the left of the main taskbar.** All parts sit at the left end; with enough windows open to reach it they go back beside the tray; the red microphone goes with them. Also with the app started while a game covers the taskbar, then Start opened over the game: the parts are at the left, not beside the tray (they were beside the tray on 2026-12-13, because the main taskbar had never been read; changed that day, not seen since).
- [ ] **Fades.** A card, the cheat sheet and the popup fade in quickly and out a little quicker; sliding from one part to the next swaps cards at once with no flicker; a card reopened while it fades out comes straight back. A panel fades in when it appears: after a game, when Start opens over a game, at start-up. Nothing is left half see-through, and a click on a card lands from its first moment. Seen on 2026-12-13 only as far as the side panels being solid after a restart.
- [ ] **A Store app in a group.** Calculator or Settings, added from the app list, counts as running while its window is open, and Close all closes it.
- [ ] **An app that updates itself** (Discord, Slack) counts as running while it sits in the tray with no window.
- [ ] **Renaming from the card.** The card stays up behind the name box, and shows the new name if the cursor is still on it afterwards.
- [ ] **Card and settings together.** With the settings window open on another page, add an item on the card, then Save the window: the item is still there.
- [ ] **A file on a PC that is off**, as a launcher item: the other icons show at once, its own stays a letter, and a click on it gives a popup after a few seconds without freezing the card.
- [ ] **Cost with the new parts.** `measure.ps1` on the desktop, with the cursor on the taskbar, and with the launcher open: the panel's thread should be where it was (about 1.5 on the desktop). Done for a game in front on 2026-12-13, with the user playing: 0.94 ms a second in all, the panel's thread 0.37 and the mouse watcher 0.27, as before.
- [ ] **The cards' new look.** Open each card: Weather, Clock, Sound, Media, System, and the one under a muted microphone. → Each has a dark ground with its sections on lighter tiles, nothing is cut off at a tile's edge, and sliders, buttons and rows light up and answer where they are drawn.
- [ ] **The cards in colour (2026-12-23).** Open System, Sound, Media, Launcher and Microphone. → Loads are green, amber from 70% and red from 90%; volume is blue and grey when muted; the track's progress is pink and grey when paused; a running app's mark is green. A slider no longer lights up as a block under the cursor, and still clicks, drags and takes the wheel.
- [ ] **A muted app and the wheel.** Mute an app on the Sound card and scroll down over its row, then up. → Down leaves it muted; up unmutes it. The same over the app's button on the taskbar, where the popup says "Muted at" and the level.
- [ ] **Close all asks for about 4 seconds.** Press Close all on a group and wait. → "Sure?" goes back to "Close all" by itself after 4 to 6 seconds, and the buttons beside it never move. Close all in the group's right-click menu asks on the same button; press it there to close.
- [ ] **Which microphone.** Open the Sound card. → Its bottom row names the default microphone. With only one connected there is no mark beside the name, and a click anywhere on the row mutes. Seen only in `--dump-cards`.
- [ ] **Choosing a microphone.** With two connected, click the name on the microphone's row, then the other one. → The list unfolds and folds again, the name changes, and Windows' sound settings show the new one as the default for calls too. Mute one of the two first, then choose the other: it is muted as well. Not tried.
- [ ] **A double-click in the list of microphones (2026-12-23).** Double-click a microphone, and double-click the mark. → One microphone is chosen, or the list folds or unfolds once. The mixer does not open and nothing is muted or moved. The mark by test input, 2026-12-23: the list folded once and nothing else happened. A microphone itself has not been double-clicked.
- [ ] **A microphone unplugged mid-drag.** Hold a slider on the Sound card and pull out a USB microphone that has no output of its own. → The slider keeps following, and the row changes once the button is let go.
- [ ] **More than six apps with sound.** → A line under the sixth says how many more, and a click on it opens the volume mixer and closes the card.
- [ ] **No playback device.** Disable every output in Windows' sound settings and open the Sound card. → It says "No playback device" in red in place of the slider.
- [ ] **The popup's new look.** Mute the microphone, swap devices, and with TaskbarKit's own volume popup chosen, scroll over the taskbar. → A message with its icon, and for the volume a name, a figure and a blue bar. It still lets clicks through and takes no focus.
- [ ] **The settings window's type.** Open each page at its smallest size. → Headings are larger than the text, notes aren't cut off at the right, and the tick boxes on the Monitors page go on to a second line where they don't fit. The launcher's small windows use the same type, and OK and Cancel are as large as Save. The settings pages were looked at off screen on 2026-12-23 at 100%; the small windows were not.
- [ ] **Weather on the taskbar.** Look at the weather part of the panel on a dry day and on a day with rain coming. → After the temperature, on the same line, is the weather in words ("Partly cloudy"), or what is coming ("Rain in 25 min") in brighter text, then ↑ high and ↓ low. The minutes count down.
- [ ] **Weather card in other weather.** Open the card at noon, near sunset and at night, and in rain, snow, fog or thunder if they come. → The sky at its top matches the one outside: the sun or moon about where it is, the moon in its phase, warm light near sunrise and sunset, grey under cloud. The words on it can be read in all of them.
- [ ] **Side panels after sleep.** Let the screens sleep, or sign out and back in, then look at the side taskbars. → The panels are back within a few seconds. (They stayed gone until a restart before 2026-12-12; a line in `taskbarkit.log` about a taskbar not being on a monitor yet shows the case was met.)
- [x] **Cards off.** Untick **Cards when the cursor rests on the panel** in the tray menu, or set `panel.showCards` to false. → An open card closes, and none opens. Turn it back on and they work again. By test input, through the settings file.
- [x] **Cards under a full-screen app.** With a card open, bring a full-screen app to the front. → The card closes with the panel, and resting where the panel was opens nothing. By test input.
- [ ] **Cards on a taskbar that hides itself.** Turn on "Automatically hide the taskbar", open a card and move onto it. → The card stays while the cursor is on it, though the taskbar slides away.
- [ ] **24-hour clock.** Set Windows to a 24-hour time format. → The Clock card shows 24-hour time with no AM or PM, and the Weather card's hours read 14, 15, 16.
- [ ] **Card and cheat sheet.** Hold Alt over empty taskbar space, then slide onto the panel with Alt still held. → No card opens over the sheet. On 2026-12-05 this held with the sheet shown by message rather than by Alt.

## Taskbar

- [x] **Wheel and middle-click on empty space.** Scroll over empty taskbar space, then middle-click twice. → The volume moves a step each notch, then mutes and unmutes. By test input.
- [x] **Mixer by click.** Hold Shift and middle-click empty taskbar space, or an app's button. → The volume mixer opens, and nothing closes. By test input.

## Panels on other monitors' taskbars

Built on 2026-12-11. Needs Windows' **Show my taskbar on all displays**.

- [x] **Panels appear.** → Each other monitor's taskbar has the clock, weather and volume at its left end (icons centred). Seen on 2026-12-11 on both side monitors.
- [x] **Parts per monitor.** Give one monitor every part and another no volume. → Each panel changes at once; a panel too wide for its space leaves parts out. Seen on 2026-12-11 through `config.json`.
- [x] **Beside the clock, and in the widest gap.** Set a monitor to "Beside the clock", then "In the widest gap". → The panel moves there. Seen on 2026-12-11.
- [x] **Follows the buttons.** With a panel "In the widest gap", open and close a window on that monitor. → The panel shifts within a second each time. Seen on 2026-12-11 with a game in front on the main monitor.
- [ ] **Cards from a side panel.** Rest the cursor on the side panel's clock, then slide to the weather and the volume. → Each card opens under it on that monitor, and the part lights up.
- [ ] **Main panel still works.** Rest on each part of the main taskbar's panel. → Cards open as before.
- [ ] **Scroll and middle-click on a side taskbar.** Scroll over empty space, over the panel, and over an app's button that is playing sound; middle-click empty space. → Main volume, main volume, that app's volume, mute.
- [ ] **Moving between taskbars.** Middle-click empty space on the main taskbar, move straight to a side taskbar and middle-click empty space there. → Both mute; neither is dropped.
- [ ] **Close from a side button.** Middle-click a running app's button on a side taskbar. → Its windows close.
- [ ] **Cheat sheet on a side taskbar.** Hold Alt over empty space there. → The cheat sheet opens under it.
- [ ] **Filling up.** Open windows on a side monitor until the buttons reach the panel. → The panel loses the volume, then the weather, then hides; closing windows brings it back.
- [ ] **Full-screen video on a side monitor.** → The panel goes with the taskbar and comes back with it.
- [ ] **Icons at the left.** Set Windows' taskbar alignment to Left. → The side panels move to beside the clock, and the main panel is as before.
- [ ] **Explorer restart.** → The side panels come back with the taskbars.
- [ ] **Stays on top of its taskbar.** Play a full-screen game on the main monitor for a while, opening Start on the side monitors now and then. → Each side panel stays visible. On 2026-12-14 the left one had slipped under its taskbar; the app now puts it back on top, within about a quarter of a second since 2026-12-23, and writes "had gone under its taskbar" to the log with the panel's name, so a line like that means it happened again.
- [ ] **Back after a game** (built 2026-12-23). Play a full-screen game on the main monitor, then leave it with Alt+Tab, and once more by closing it. → The panel fades in on the main taskbar each time and stays. A log line ending "while hidden; moved it back on top" means it had been under the taskbar and was put right before it was shown.
- [ ] **The tray growing and shrinking** (built 2026-12-23). With a part of the panel beside the tray, start and close an app that adds a tray icon, then restart Explorer. → The panel keeps its distance from the tray each time.
- [ ] **Network speeds** (built 2026-12-23). With the speeds off on the panel, open the System card during a download. → The card's speeds change every second. Turn the speeds on in Settings. → The panel shows them, changing too.
- [ ] **Turning it off.** Untick **Show the panel on the taskbars of other monitors** in Settings → Monitors. → The side panels go and the main one stays.
- [ ] **Windows' side taskbars turned off.** With bars on in the settings, turn off "Show my taskbar on all displays". → The panels go and bars take their place within a few seconds.

## Bars on other monitors

Built on 2026-12-10. Turn them on with **Bars on monitors without a taskbar** in the tray menu.

- [x] **Bars appear.** Turn bars on. → Each monitor with no Windows taskbar gets a strip on the taskbar's edge, the taskbar's height, with the clock, weather and volume at its right end. Seen on 2026-12-10 on both side monitors (1440 × 2560, 100%): 32 px bars, and each monitor's work area shrank by 32 px.
- [x] **Maximised windows stop at the bar.** Maximise a window on a side monitor. → Its title bar sits just under the bar. Seen on 2026-12-10 with windows that were already maximised.
- [ ] **Snapping.** Drag a window to the top edge of a side monitor, then to a corner, then use Win + arrow keys. → It maximises, quarters and halves into the space under the bar. While dragging, Windows' snap layouts bar appears as it does on the main monitor.
- [ ] **Scroll and middle-click on a bar.** Scroll over a bar, then middle-click it twice. → The volume changes, then mutes and unmutes.
- [ ] **Mixer from a bar.** Hold Shift and middle-click a bar. → The volume mixer opens.
- [ ] **Cards from a bar.** Rest the cursor on the bar's clock, then slide to the weather and the volume. → Each card opens under that bar, on that monitor, at that monitor's size, and the part lights. Move away and it closes.
- [ ] **A card's controls on a side monitor.** Open the Sound card from a bar, drag the main slider and scroll over it. → The volume follows, and the main taskbar's panel shows the same figure.
- [ ] **Cheat sheet on a bar.** Hold Alt over a bar. → The cheat sheet opens under it on that monitor.
- [ ] **Right-click.** Right-click a bar. → The tray icon's menu opens at the cursor, and a click elsewhere closes it.
- [ ] **Per-monitor parts.** In **Settings… → Monitors**, give the left monitor only the clock and the right one everything, and save. → Each bar changes at once, and `config.json` has an entry for each. Untick **Show a bar on this monitor** for one. → That bar goes and its windows get the strip back.
- [ ] **Where the parts sit.** Set one bar to "At the left" and one to "In the middle". → The parts move, and cards still open under them.
- [ ] **Full-screen video on a side monitor.** Play a video full screen on a side monitor, then click a window on the main monitor. → The bar is behind the video the whole time. Leave full screen. → The bar is back within a second, with the right time.
- [ ] **Game on the main monitor.** With a full-screen game in front on the main monitor, look at the side bars, then move to one and scroll. → They keep showing the time, and the volume changes.
- [ ] **Explorer restart.** Restart Windows Explorer from Task Manager. → The bars stay, and maximised windows on the side monitors still stop at them afterwards.
- [ ] **Quit and update.** Exit TaskbarKit. → The bars go and windows get the strip back. Start it again, or let it update. → The bars return.
- [ ] **A monitor unplugged or turned off.** → Its bar goes without an error in the log, and comes back with the monitor.
- [ ] **Windows' taskbar on all displays.** Turn on Windows' own "Show my taskbar on all displays". → The bars go within a second. Turn it off. → They come back.
- [ ] **Taskbar at the bottom.** On a PC with the taskbar at the bottom. → The bars are at the bottom of their monitors, and cards open above them.
- [ ] **Light taskbar.** Switch Windows to a light taskbar. → The bars turn light with dark text.
- [ ] **A monitor at another scaling.** Set a side monitor to 150%. → Its bar and its parts are that much larger, and sharp.

## Taskbar buttons

- [x] **One app's volume.** While Chrome or Spotify plays, scroll over its taskbar button. → A popup names the app and its volume, and only that app gets louder or quieter. By test input with Chrome, on the first notch after arriving.
- [ ] **Buttons without sound.** Scroll over the button of an app that isn't playing anything. → The main volume changes, as before.
- [x] **Close one window.** Middle-click the button of an app with one window, such as Notepad. → The window closes. Unsaved work prompts first. By test input with Character Map; the prompt for unsaved work wasn't tried.
- [ ] **Close a group.** Middle-click a button with several windows, such as File Explorer. → All of its windows close.
- [ ] **Pinned app that isn't running.** Middle-click it. → Windows starts it, as before.
- [ ] **Modifier + middle-click on a button.** Hold Ctrl and middle-click an app's button. → The volume mixer opens, and nothing closes.

## Settings window

- [ ] **Changes made while it is open.** Open it, tick Keep this PC awake in the tray menu, change something else in the window and Save. → Both changes stand.
- [ ] **Hotkeys with a hotkey box focused.** Click in a hotkey box, then click into another app. → The global hotkeys work there; back in the window, the box records them again.
- [ ] **A broken config.json.** Put a typo in the file and save it, then tick something in the tray menu. → A popup says it wasn't saved, and the file keeps what was typed.
- [ ] **Open it.** Tray menu → **Settings…**. → The window opens. Choosing **Settings…** again brings the same window to the front.
- [ ] **Record a hotkey.** Click a hotkey box and press a combination that's already in use, such as Pause. → The box shows "Pause" and the mic doesn't toggle. Add it, Save, and it works.
- [ ] **Save applies at once.** Change a few settings and Save. → A popup says "Settings saved", and the changes work without restarting.
- [ ] **Cancel changes nothing.** Change settings, then Cancel. → Nothing changes.
- [ ] **Weather check.** Type a city and click **Check**. → It shows the place it found and its coordinates.
- [ ] **Device order.** Use Move up and Move down, then Save. → The swap follows the new order.
- [ ] **Start with Windows.** Untick and tick it, saving each time. → The start-up entry is removed and comes back.
- [ ] **First run.** Covered by the install test below: the window opens by itself with a welcome.

## General

- [ ] **The mixer on both accounts.** Leave the classic mixer open on one account and use its hotkey on the other. → It opens there too.
- [ ] **File Explorer in a launcher group.** With a folder window open it has a running mark, Start all doesn't open another, and Close all closes it.
- [ ] **Keep awake.** Tick **Keep this PC awake** and leave the PC past its sleep and screen-off times. → It stays awake and the screen stays on. Untick it and they work again.
- [ ] **Starts at sign-in on `Adam`.** Sign out of `Adam` and back in. → The tray icon and the panel appear within a minute. The start-up entry only reached the right place on 2026-12-04 (see **Problems found**), so this has never been seen working on `Adam`.

## Installs and updates

- [ ] **Install on another PC.** Run the one-line install command from the README on a PC without TaskbarKit, ideally one without the .NET 10 runtime too. → The runtime installs, the app starts, the settings window opens with the welcome, and it starts with Windows after a restart. Partly passed on 2026-12-08, on a PC with neither: the runtime installed through winget and, once the checksum check was fixed (see **Problems found**), the app installed and started. That run was from a Claude session, so its start-up entry went to the session's private copy of the registry and was written again through `StdRegProv`. Still to see: the one-line command from an ordinary PowerShell window, the welcome, and the start after a restart.
- [ ] **Automatic update.** Leave a copy running on an older version while a newer release is published. → Within 6 hours, or at once after **Check for updates**, it updates and restarts by itself, with no popup unless you asked from the menu. Partly passed on 2026-12-03: `TaskbarKit.exe --update` took this PC's installed 0.6.0 to the v0.7.0 release, checked against its SHA-256, and both accounts' running copies restarted into it. Still to see: the 6-hour timer and the menu item doing the same on their own.
- [ ] **Uninstall.** Run the uninstall command from the README. → The app, its folder, shortcut and start-up entry are gone.
- [x] **Hand-over started by `Work`.** With both accounts signed in, rebuild from `Work`. → `Adam`'s copy restarts into the new build. Passed several times on 2026-12-03, according to the log.

## Other setups

- [ ] **Taskbar at the bottom.** → The panel, cheat sheet, cards and popups all appear on the right edge, just above the taskbar. A card opens above its part, not under it.
- [ ] **100% and 150% scaling.** → The panel and the cards are sharp and the right size.
- [ ] **Small screen with many app buttons.** → The panel doesn't cover any buttons. (It does: see **Problems found**, 2026-12-13.)

## Problems found

- **2026-12-13: with a real game in front** (the user playing, a session only reading): the app cost 0.94 to 0.99 ms of processor time a second over 10 minutes in all, the two panels on the main taskbar were hidden and nothing was drawn over the game, the side taskbars kept their panels, and the handle count did not climb. With another window in front on a side monitor and the game still covering the main one, about 2. Opening search or Start made both of the main taskbar's panels again, as the log says, at 30 to 38 ms in that second: see **Opening Start** above. No input was sent, so the wheel, cards and clicks on a side taskbar during a game are still untried.

- **2026-12-13: Cancel didn't close the settings window**, and neither did Esc. Fixed the same day; found and checked by test input.

- **2026-12-13: the settings window opened behind the app in front** when asked for from the launcher's card (Edit…). Fixed the same day: it comes up on top, though the keyboard may stay with the app that was in front. Checked by test input; a person hasn't tried it.

- **2026-12-13: the main panel lies over app buttons on a narrow main taskbar.** Not fixed. Seen when Windows had a 1440 px wide monitor as the main one: the panel covered about ten buttons. A click there still reaches the button. Making the panel fit the space after the last button was tried and taken back: it would hide the panel behind a Widgets button beside the tray, and the user has not decided on it.

- **2026-12-13, passed by test input** (a person hasn't tried them): resting on the launcher's button opens its card; a click on the meter at the left end opens the System card within 120 ms; an item's menu, Move right saved at once with the card staying open; Start all, the running marks and count, Close all with "Sure?"; a click on an item starts it and closes the card; the Add menu and the link window, which came up in front; the swap button on a side taskbar's panel (no card on it, a click swaps, a second swaps back, the rest of the tile opens the Sound card). Not tried: the main panel's parts, the wheel on a tall card, group hotkeys, the tray menu's Launch, the Claude links, a game in front.

- **2026-12-13: no panel on one side taskbar.** Fixed the same day, as far as the app can. After the app restarted for 0.9.1, the right monitor's taskbar had no panel while the left one's did. Windows had that taskbar in the window band it uses while Start or search is open on a monitor (band 6, where the others were in band 1), with nothing open there, for at least five minutes. In that state UI Automation reports nothing inside the taskbar, so the app can't tell which part is empty and shows no panel. When the taskbar could be read again the app made its panel, but Windows gave that window no owner, so it sat under the taskbar where it couldn't be seen, and stayed there after the taskbar came down. Now every panel checks once a second that its taskbar owns it, and is made again until it does. With that build the panel came back and was above its taskbar. Not known: what leaves a taskbar raised (the screens had woken 20 minutes earlier).

- **2026-12-08: the one-line install stopped at "The download did not match its checksum".** Fixed the same day. On a second PC, with Windows PowerShell 5.1, the download was intact, but GitHub serves `TaskbarKit.exe.sha256` as bytes and `install.ps1` split them as if they were text, so it compared the file's hash with "55", the number of the first byte. Every install failed there. The script now turns the bytes into text first. Run again from the fixed file on that PC, it installed over the running copy and kept the settings, and a download with bytes added was still refused.

- **2026-12-05: a middle-click on a button was dropped.** Not fixed; it is the safe side of a trade-off. With the cursor resting on a button, the volume mixer was opened and closed, which moved the buttons. A middle-click in the next few seconds was dropped and logged ("the taskbar had changed"), because the app's picture of the taskbar was up to 4 seconds old and it won't close windows on an old one. Moving the cursor onto the button first, as a person does, makes the app look again, and the click then closed the window.

- **2026-12-04: the app didn't start when `Adam` signed in.** Fixed the same day. Its **Start with Windows** entry had been written from a Claude session on 2026-12-01, which put it in the Claude app's private copy of the registry, so Windows never saw it and never tried to start the app. The entry is now in the real registry, written through `StdRegProv`. Started by hand, the app ran normally. A Windows error message seen around the same time was not captured, and the event logs hold no crash record for the app; it is unexplained.
