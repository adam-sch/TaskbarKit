# Things to test by hand

Everything here has been built and checked only with the command-line preview modes, or not at all, and still needs a real person, real input or another PC. Tick items off as they pass, and note anything that doesn't under **Problems found**. New work adds its untested parts here.

Each item says what to do, then what should happen.

## Hotkeys and keys

- [ ] **Mute the mic.** Press Pause. → A popup says "Microphone muted" and a red mic appears at the left of the panel. Press Pause again to get "Microphone on", and the red mic goes away.
- [ ] **Mic muted elsewhere.** Mute the mic in Windows' sound settings or with a headset button. → The red mic appears within about a second.
- [ ] **New-install hotkeys.** On a new install, on a keyboard without F13, press Ctrl+Alt+F11, then Ctrl+Alt+F12, then Ctrl+Alt+F10. → The output swaps, the volume mixer opens, then the mic mutes. Ctrl+Backspace still deletes the previous word in a text box.
- [ ] **Cheat sheet.** Hold Alt on its own over empty taskbar space. → After about 0.3 s the cheat sheet opens below the taskbar. Let go and it closes.
- [ ] **Cheat sheet leaves shortcuts alone.** Alt+Tab while the cursor is over the taskbar. → It switches windows as normal, and no cheat sheet appears.
- [ ] **Left Ctrl in a full-screen game.** In a full-screen game, hold Left Ctrl and scroll, then middle-click. → The game gets both, and the volume doesn't change. Switch to the desktop and do the same. → The volume changes, at most a quarter of a second after leaving the game. Partly passed on 2026-12-05: with a borderless full-screen game in front, `--status` reported "full-screen app in front: yes". The scroll itself has not been tried.
- [ ] **Left Ctrl with a maximised window.** Maximise a window on a screen that has no taskbar, hold Left Ctrl and scroll. → The volume changes. A maximised window is not a full-screen one.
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
- [ ] **What's playing.** Play something in Spotify, a browser or another player. → Its title and artist show on the panel, with a note icon while playing and a pause icon when paused.
- [ ] **Skip by scrolling.** Scroll down once over what's playing. → It skips to the next track, once per scroll, however many notches. Scrolling up goes to the previous track.
- [ ] **Play and pause.** Middle-click what's playing. → It pauses. Middle-click again and it plays.
- [ ] **Details of what's playing.** While Spotify or another player plays a track with a cover, run `TaskbarKit.exe --dump-media <folder>`. Pause the track and run it again. → The title, artist, album and app name are right, the position matches the player's and stops moving when paused, and `media-art.png` in the folder is the track's cover. Checked on 2026-12-05 only with a browser tab that gave no real title or cover, and with a test app.
- [ ] **Forecast on hover.** Rest the cursor on the panel's weather for half a second. → The 12-hour forecast opens. Move away and it closes.
- [ ] **Rain note.** On a day with rain coming, open the forecast. → A blue line says something like "Rain in about 20 min" or "Rain stopping in about 15 min".
- [ ] **Light taskbar.** Switch Windows to light mode. → The panel draws in black and stays readable.
- [ ] **Turning parts off.** Untick each panel part in the tray menu. → That part disappears, and the rest of the panel moves along.

## Taskbar buttons

- [ ] **One app's volume.** While Chrome or Spotify plays, scroll over its taskbar button. → A popup names the app and its volume, and only that app gets louder or quieter.
- [ ] **Buttons without sound.** Scroll over the button of an app that isn't playing anything. → The main volume changes, as before.
- [ ] **Close one window.** Middle-click the button of an app with one window, such as Notepad. → The window closes. Unsaved work prompts first.
- [ ] **Close a group.** Middle-click a button with several windows, such as File Explorer. → All of its windows close.
- [ ] **Pinned app that isn't running.** Middle-click it. → Windows starts it, as before.
- [ ] **Modifier + middle-click on a button.** Hold Ctrl and middle-click an app's button. → The volume mixer opens, and nothing closes.

## Settings window

- [ ] **Open it.** Tray menu → **Settings…**. → The window opens. Choosing **Settings…** again brings the same window to the front.
- [ ] **Record a hotkey.** Click a hotkey box and press a combination that's already in use, such as Pause. → The box shows "Pause" and the mic doesn't toggle. Add it, Save, and it works.
- [ ] **Save applies at once.** Change a few settings and Save. → A popup says "Settings saved", and the changes work without restarting.
- [ ] **Cancel changes nothing.** Change settings, then Cancel. → Nothing changes.
- [ ] **Weather check.** Type a city and click **Check**. → It shows the place it found and its coordinates.
- [ ] **Device order.** Use Move up and Move down, then Save. → The swap follows the new order.
- [ ] **Start with Windows.** Untick and tick it, saving each time. → The start-up entry is removed and comes back.
- [ ] **First run.** Covered by the install test below: the window opens by itself with a welcome.

## General

- [ ] **Keep awake.** Tick **Keep this PC awake** and leave the PC past its sleep and screen-off times. → It stays awake and the screen stays on. Untick it and they work again.
- [ ] **Starts at sign-in on `Adam`.** Sign out of `Adam` and back in. → The tray icon and the panel appear within a minute. The start-up entry only reached the right place on 2026-12-04 (see **Problems found**), so this has never been seen working on `Adam`.

## Installs and updates

- [ ] **Install on another PC.** Run the one-line install command from the README on a PC without TaskbarKit, ideally one without the .NET 10 runtime too. → The runtime installs, the app starts, the settings window opens with the welcome, and it starts with Windows after a restart.
- [ ] **Automatic update.** Leave a copy running on an older version while a newer release is published. → Within 6 hours, or at once after **Check for updates**, it updates and restarts by itself, with no popup unless you asked from the menu. Partly passed on 2026-12-03: `TaskbarKit.exe --update` took this PC's installed 0.6.0 to the v0.7.0 release, checked against its SHA-256, and both accounts' running copies restarted into it. Still to see: the 6-hour timer and the menu item doing the same on their own.
- [ ] **Uninstall.** Run the uninstall command from the README. → The app, its folder, shortcut and start-up entry are gone.
- [x] **Hand-over started by `Work`.** With both accounts signed in, rebuild from `Work`. → `Adam`'s copy restarts into the new build. Passed several times on 2026-12-03, according to the log.

## Other setups

- [ ] **Taskbar at the bottom.** → The panel, cheat sheet, forecast and popups all appear on the right edge, just above the taskbar.
- [ ] **100% and 150% scaling.** → The panel and the cards are sharp and the right size.
- [ ] **Small screen with many app buttons.** → The panel doesn't cover any buttons.

## Problems found

- **2026-12-04: the app didn't start when `Adam` signed in.** Fixed the same day. Its **Start with Windows** entry had been written from a Claude session on 2026-12-01, which put it in the Claude app's private copy of the registry, so Windows never saw it and never tried to start the app. The entry is now in the real registry, written through `StdRegProv`. Started by hand, the app ran normally. A Windows error message seen around the same time was not captured, and the event logs hold no crash record for the app; it is unexplained.
