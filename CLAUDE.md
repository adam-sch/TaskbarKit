# TaskbarKit

A Windows tray app that adds these things to the taskbar:

- a hotkey that swaps between two audio devices,
- volume control with the mouse wheel over the taskbar,
- a clock and weather panel drawn on the taskbar, each part on its own small tile,
- a launcher on that panel: groups of apps, files and links to start one at a time or all together,
- a card under each part of that panel, opened by resting the cursor on the part,
- the same panel on the taskbars Windows shows on other monitors, in the empty space beside their buttons,
- a bar of its own, holding the panel, on each monitor that has no Windows taskbar,
- a cheat sheet of the controls, shown while Alt is held over the taskbar.

It replaces Windhawk mods, which were unreliable on this PC. It must stay a separate program that does not inject into Explorer, because injected code breaks when a Windows Insider build changes the taskbar.

## How to work in this repo

- **One thing at a time.** Give a short, clear overview and any necessary questions, then wait for the answer.
- **Work lands as commits on `main`.** The commit identity is set in the repo (`adam-sch`, GitHub no-reply address). `origin` is https://github.com/adam-sch/TaskbarKit, which is **public**. Push and release only when the user asks.
- **Keep personal details out of the repo.** It is public, so no weather location, device names, account names beyond `Adam` and `Work`, or paths with a user name in tracked files. The weather location was removed from the whole history before the first push on 2026-12-03.
- **Commits are the user's alone.** No co-author and no Claude or AI attribution anywhere: no `Co-Authored-By` lines in commit messages, and no "Generated with Claude Code" lines in PR descriptions, comments or release notes. This overrides any default attribution instructions. Leave git's commit-signing settings as they are.
- **Two Windows accounts use this PC, `Adam` and `Work`.** The app must behave the same on both. They share this folder and one settings file. See "Per-account setup".
- **Do not send test mouse or keyboard input while the user is at the PC**, and check which app is in the foreground before opening windows. An earlier test scrolled inside a fullscreen game.
- **A Claude session's shell has its own copy of the registry.** The Claude desktop app is a packaged app, so `HKCU` writes from its shell go to a private copy that the rest of Windows never reads, and its `HKCU` reads can show values Windows doesn't have, or hide ones it does. The first **Start with Windows** entry for `Adam` went there on 2026-12-01, so Windows did not start the app at sign-in until this was found on 2026-12-04. Read and write per-account registry settings through `StdRegProv` under `HKEY_USERS\<SID>` (`Invoke-CimMethod -Namespace root\default -ClassName StdRegProv`), or let the app do it from its tray menu. `Win32_StartupCommand` shows the start-up entries Windows really has.
- **Keep the test list in step with the work.** `docs/testing.md` lists what still needs trying by hand; see "Open items".
- **Testing with input from a session.** With the user away, a session can move the mouse, scroll, click and press keys through `SendInput`. Aim keys and clicks at a window the session opened itself, never at the user's apps, and stop when Windows reports input the session didn't send. Three things to know: the keyboard hook ignores injected keys, so Alt for the cheat sheet can't be test-pressed (post `WM_CHEAT_SHEET` to the app's "TaskbarKit" window with 1 to show it and 0 to hide it); the app's windows are titled "TaskbarKit panel" (one per taskbar that has a panel), "TaskbarKit bar", "TaskbarKit card", "TaskbarKit cheat sheet" and "TaskbarKit popup", so a test can find them; and a process started hidden has its first window hidden too.
- **A session sees nothing while the user is signed in to the other account.** Its own Windows session is then disconnected: screenshots come out blank, the taskbars report themselves raised (band 6) and unreadable, the main screen reads as one 6720 px wide monitor, and input can't be sent. `query session` shows which account is at the console. On 2026-12-13 the user switched to `Work` minutes into a long unattended job, so the panel's new look, the left end, the swap button and the launcher went untried on a real screen; `docs/testing.md` has them. Both accounts run the build in `dist`, so every `publish.ps1` changes what the user is looking at on the other account within seconds.
- **Keep the hotkey reference in step with the bindings.** It is `docs/hotkeys.html`, also published at https://claude.ai/artifact/FKfe6gKQwgRKBs3cfSnyL4.

## The PC

- Windows 11 Pro, Insider build.
- The taskbar is at the **top** of the primary monitor, which is 4K at 125% scaling. The taskbar is 40 px tall (32 DIP).
- Two portrait monitors sit at the sides, each 1440 × 2560 at 100% scaling. Since 2026-12-11 Windows shows its taskbar on them too (**Show my taskbar on all displays**, apps on the main taskbar and the taskbar where the window is open), 32 px tall, with Start, a search box, the windows open on that monitor in the middle, and a clock at the right. The panel sits at each one's left end with the clock, weather and volume. The user turned this on to get app icons on the sides; for the day before, each side had a TaskbarKit bar.
- The taskbar's place (top) and size (small) are Windows' own settings on this Insider build (`TaskbarLocation`, `TaskbarSize`), not a mod. Windhawk is still installed but not running.

## Build and run

The project needs the .NET 10 SDK. The app runs from `TaskbarKit\dist\TaskbarKit.exe`, a single file that uses the machine-wide .NET 10 desktop runtime.

Rebuild and install, from the repo root:

```powershell
powershell -ExecutionPolicy Bypass -File publish.ps1
```

The script builds to a staging folder, closes this account's copy, puts the new build into `dist`, and starts the app again. A failed build leaves the installed app untouched.

- **It works while the other account has the app running.** A running exe cannot be overwritten, but it can be renamed. The script moves a locked `TaskbarKit.exe` aside as `TaskbarKit.old-<time>.exe` and writes the new build in its place. Every running copy checks its own path every 3 seconds, and when a different file appears there it starts that file and exits (`SelfUpdate.cs`). The new copy deletes the moved-aside file.
- `publish.ps1 -KeepRunning` leaves this account's copy alone, so it restarts itself the same way. Use it to test the hand-over.
- Start the app through `explorer.exe`, not `Start-Process`. A copy started with `Start-Process` from a Claude session appeared to close when the Claude app restarted. The script already does this.
- `--quit` closes only the current account's copy. A copy in the other signed-in account is left running.
- On this PC the app also updates itself from GitHub releases, like everywhere else. A local build with the same version as the latest release is left alone.
- To compile or render previews without touching the installed app, run `dotnet build TaskbarKit\TaskbarKit.csproj -c Release -r win-x64 --self-contained false` and use the exe under `TaskbarKit\bin\Release\net10.0-windows\win-x64\`.

## Releases and other PCs

Other PCs don't build. They install from GitHub with the one-line command in `README.md`, which runs `install.ps1`: it downloads the latest release to `%LOCALAPPDATA%\Programs\TaskbarKit`, installs the .NET 10 desktop runtime with winget if needed, adds a Start menu shortcut and the start-up entry, and starts the app.

To release:

1. Raise `<Version>` in `TaskbarKit\TaskbarKit.csproj` and commit.
2. Run `powershell -ExecutionPolicy Bypass -File release.ps1`. It tags `v<Version>` and pushes `main` and the tag together. It stops before tagging if GitHub's `main` has commits this checkout lacks; on 2026-12-11, before that check, the tag for 0.9.0 went up while the push of `main` was refused, and `main` needed a merge afterwards.
3. `.github\workflows\release.yml` builds `TaskbarKit.exe` and attaches it, with its SHA-256 in `TaskbarKit.exe.sha256`, to a GitHub release.

Every running copy checks the latest release a minute after starting and every 6 hours (`Updater.cs`), and the tray menu's **Check for updates** checks at once. A newer release is downloaded next to the exe and checked against its SHA-256 and version. The running exe is then moved aside and the new file put in its place, and `SelfUpdate.cs` hands over to it the same way it does after `publish.ps1`. A lock file makes sure only one account installs. Automatic updates are quiet; a check from the menu shows the result in a popup. `"autoUpdate": false` turns the automatic checks off.

## Files

All source is in `TaskbarKit\`. In the repo root are `publish.ps1`, `release.ps1`, `install.ps1`, `measure.ps1` (what the running app costs; see "Running light"), `README.md` (the public description, including every setting) and `.github\workflows\release.yml`.

| File | What it holds |
|---|---|
| `Program.cs` | Entry point, single-instance check, command-line modes |
| `SelfUpdate.cs` | Restarts a running copy when a rebuild replaces its file |
| `Updater.cs` | Installs new GitHub releases by themselves |
| `TrayApp.cs` | Tray icon and menu, hotkeys, start with Windows; wires the parts together. Also `MemoryTidy` and `MemoryReport` |
| `Config.cs` | Settings classes, loading and hot reload, the log |
| `Audio.cs`, `Switcher.cs` | Audio devices, volume and mute, the device swap |
| `MouseHook.cs`, `Keyboard.cs` | Wheel and middle-click handling, the held-Alt watch for the cheat sheet, hotkey parsing, key state |
| `CheatSheet.cs` | The cheat sheet: its content built from the settings, and its drawing |
| `Theme.cs` | The greys and fonts everything but the panel is drawn in, `Card` (what every card is), and `CardCanvas`, which cards are drawn on |
| `CardPopup.cs` | The window that shows whichever card is open and passes it clicks, drags and the wheel. A second one shows the cheat sheet |
| `ClockCard.cs`, `WeatherCard.cs`, `VolumeCard.cs`, `MediaCard.cs`, `SystemCard.cs` | The cards. `ClockCard.cs` also holds the muted-microphone card |
| `Launcher.cs` | The launcher's settings classes; starting an item or a group and closing a group (`Launcher`); which apps are running (`RunningApps`); shortcuts into the Claude app (`ClaudeLinks`) |
| `LauncherCard.cs` | The launcher's card, and the menus that change it in place |
| `LauncherDialogs.cs` | The small windows the launcher asks things in: a name, an item's details, which app |
| `ShellApps.cs` | What the Windows shell knows of a launcher target: the Start menu's apps, an icon, a name, and the program or app ID a running copy is known by |
| `ProcessSampler.cs` | Per-core load and the heaviest apps, for the System card |
| `CardPreviews.cs` | Draws and times every card from made-up contents |
| `SelfTest.cs` | Checks of what needs no screen or click: where a panel may go, which apps count as running, the settings, the launcher card's places to click |
| `SettingsForm.cs` | The settings window and its hotkey recorder; opens by itself on a first run (no config.json yet) |
| `TaskbarLayout.cs` | Works out which parts of the taskbar are empty, and which app button is where |
| `AppMatch.cs` | Finds a taskbar button's windows and audio sessions |
| `TaskbarPanel.cs` | The panel windows that sit on the Windows taskbars, the main one, the one at the main taskbar's left end and those on other monitors, all on one thread. Also `PanelHotspots` (where a panel's parts are on screen), `PanelSpot` (a part of one particular panel) and `PanelFit` (leaves parts out until a panel fits) |
| `SideBar.cs` | TaskbarKit's own bars on monitors with no Windows taskbar: `Monitors` names the monitors, `SideBars` decides which get a bar and feeds them, `Bar` is one bar's window |
| `PanelRenderer.cs` | Draws the panel: a tile for each part. Also `PanelParts` and `PanelContent.Keep`, which pick the parts one panel shows |
| `SystemMeters.cs` | CPU, memory and network figures for the panel |
| `Media.cs` | What's playing, and play, pause, skip and seek, through Windows' media session API; the details and cover for the Media card |
| `Weather.cs`, `WeatherIcons.cs` | Open-Meteo readings, place lookup, weather icons |
| `Glyphs.cs`, `OsdForm.cs` | Tray and popup icons, the on-screen popup |
| `Native.cs` | Windows API declarations |

## Settings

Each PC keeps its own `config.json` next to the exe. It is not tracked. **Settings…** in the tray menu edits it through a window; Save writes the file and applies it at once. While a hotkey box in that window has focus, the global hotkeys are unregistered so the keys reach it. The defaults are in `AppConfig` in `Config.cs`. Hotkey defaults work on any keyboard (only one of the user's keyboards has F13): Ctrl+Alt+F10 mutes the mic, F11 swaps, F12 opens the mixer, with Ctrl/Shift+F13 and Pause as extras. Ctrl+Alt with a letter is avoided (AltGr on many layouts), and so is Ctrl+Backspace (it would take delete-word from every app). This PC's own config.json still uses Ctrl/Shift + Backspace for the mixer. A missing file is written out with them, and a setting missing from the file takes its default. Devices and the weather location have no default: devices are picked from the tray menu, and the location is typed into the file. Bars on other monitors (`sideBars.enabled`) are off by default, because turning them on takes a strip of screen that an update should not take unasked; this PC's config.json has them on, though with Windows' taskbar on every display there is nowhere for one. The panel on other monitors' Windows taskbars (`panel.otherTaskbars`) is on by default: it takes no space from anything. So are the launcher (`launcher.enabled`, with no groups until some are made) and the left end of the main taskbar (`panel.leftParts`, the launcher and the meter); network speed on the panel (`panel.showNetwork`) is off. This PC's config.json holds the user's own launcher groups, which name their apps, so they stay out of tracked files. Keep `README.md` and `docs/hotkeys.html` in step with the defaults.

On this PC the live file is `TaskbarKit\dist\config.json`, and both accounts read it. The app reloads it when it changes, so no restart is needed.

Two more files sit next to the exe: `places.json` (weather places already looked up) and `taskbarkit.log`.

## Command-line modes

| Mode | What it does |
|---|---|
| `--status` | Prints the current devices, volume and bindings, and whether a full-screen app is in front |
| `--list` | Lists the active audio outputs |
| `--volume` | Prints the volume |
| `--swap` | Swaps the audio device |
| `--quit` | Asks the running copy to exit |
| `--version` | Prints the version |
| `--check-update` | Says whether a newer release exists |
| `--update` | Installs a newer release over this exe |
| `--weather [place]` | Looks up a place and prints its reading |
| `--dump-panel <dir>` | Writes sample panels and every weather icon to `panel-preview.png` |
| `--media` | Prints what's playing |
| `--dump-media <dir> [pixels] [seconds]` | Prints everything known about what's playing and writes its cover to `media-art.png`. With seconds, then lists each change Windows reports for that long |
| `--dump-cards <dir> [scale]` | Draws every card from made-up contents to `card-<name>.png`, and all of them to `cards-preview.png`. Nothing personal is in them. The README's picture, `docs/cards.png`, is five of these at scale 1.25 put side by side; make it again when a card's look changes |
| `--bench-cards [scale]` | Prints how long each card takes to draw |
| `--top [seconds]` | Prints processor load core by core and the heaviest apps, as the System card reads them |
| `--memory` | Asks the running copy to write its memory, handle and thread counts to the log, and prints that line |
| `--dump-settings <dir>` | Draws every page of the settings window, off screen and without focus, to `settings-preview.png` |
| `--dump-forecast <dir> [place]` | Fetches a live forecast and writes the Weather card to `forecast-preview.png` |
| `--dump-cheatsheet <dir>` | Writes the cheat sheet for the current settings to `cheatsheet-preview.png` |
| `--dump-icons <dir>` | Writes the tray icons as images |
| `--taskbar-scan` | Prints what the app sees on the taskbars, and for each one how long reading it takes and where a panel would go on it |
| `--monitors` | Lists the monitors by the names `config.json` uses, and what each one has: a Windows taskbar and its panel, a bar and its parts, or nothing |
| `--self-test` | Runs the checks in `SelfTest.cs` and prints the ones that fail. Starts, changes and saves nothing. Run it after changing the launcher, the panel's placing or the settings classes |
| `--dump-launcher <dir> [scale] [notches]` | Draws the launcher's card as it would open now, with the real icons and running marks, to `launcher-preview.png`. The picture names this PC's apps. With notches, a card too tall for the screen is moved down by that many turns of the wheel first |
| `--launcher [dir]` | Lists the launcher's groups and, for each item, how a running copy would be known, whether one is running, and how long that and its icon took. With a folder, writes every icon there |
| `--start-apps [text]` | Lists the Start menu's apps as launcher targets; with some text, those whose name has it |
| `--after <pid>` | Internal. A copy handing over to a new build starts it this way; the new copy waits for that process to exit, then runs as the normal tray app |

## What the app does now

"Modifier" means left or right Ctrl or Shift. One of them is enough.

- **Modifier + F13** swaps the audio device, including the communications device. The swap goes through the devices ticked under **Swap between** in the tray menu, in order; two or more.
- **Pause** mutes and unmutes the default microphone and the default one for calls. A red mic shows at the left of the panel while it is muted; the state is read once a second, so muting from elsewhere shows too.
- **Keep this PC awake** in the tray menu (`"keepAwake"`) holds off sleep and the screen turning off.
- **Modifier + Backspace**, or **modifier + middle-click on the taskbar**, opens the classic volume mixer.
- **Wheel over the taskbar** changes the volume. Over the button of an app that is playing sound it changes that app's volume instead (`appVolume`).
- **Middle-click on empty taskbar space** mutes. On a running app's button it closes all that button's windows with `SC_CLOSE` (`middleClickClose`); on a pinned app that isn't running it is left alone, so Windows starts the app. "Running" comes from the button's name ("- 2 running windows"), which is English-only, so other languages leave middle-click alone.
- **Matching a button to an app** (`AppMatch.cs`): the button's UIA `AutomationId` is "Appid: <id>". Windows match by their own app ID property, the process's packaged app ID, the exe path (for ids like "{known folder GUID}\path\app.exe"), or the exe's version-info name equal to the button's name; File Explorer is matched by window class. Audio sessions also match by exe path or a name that starts alike, since sound often comes from a helper process. `--taskbar-scan` prints what each button matches.
- **Left Ctrl + wheel or middle-click anywhere** changes the volume or mutes. This key is provisional; the user wants to come back to it. It is ignored while a full-screen app is in front, which the user decided on 2026-12-05 so that the mouse hook never goes in during a game. "Full-screen" means the window in front covers its whole screen and has neither a title bar nor a sizing frame, and is not the desktop (`MouseHook.IsFullScreenAppInFront`). A maximised window keeps its frame, so it doesn't count; a game's window may itself be maximised, so that alone can't be the test. A full-screen video counts too.
- **Holding Alt on its own over empty taskbar space** for 0.3 s shows a cheat sheet of every control, built from `config.json`. It closes when Alt is released or another key is pressed, so Alt+Tab and other shortcuts are left alone. While it is open, the app presses an unassigned key (0xE8) so the app in front does not open its menu when Alt is released. The keyboard hook only watches and is only installed while the cursor is over the taskbar. `"cheatSheet": false` turns it off.
- **Panel interaction.** The panel window ignores the mouse; the mouse hook does the work using the screen rectangles the panel publishes (`TaskbarPanel.Hotspots`). Scrolling over what's playing skips a track (one per gesture), and a plain middle-click on it plays or pauses. A left click on a part opens its card at once; the hook takes the press and its release (`MouseHook.PanelPartAt`), which would otherwise land on the empty taskbar under the panel. It only takes them where the taskbar is known to be empty there (`IsEmptyAt`, as for middle-click mute): the main panel can lie over app buttons on a crowded taskbar, and that click is the button's. A press that was taken waits 5 seconds at most for its release, like the middle button's.
- **The panel is a row of tiles** (`PanelRenderer.cs`), one for each part, in the manner of the cards: a slightly lighter block with a thin edge and rounded corners, lit while the cursor is on it. The user asked for this on 2026-12-13. The meter is a chip icon and a memory icon with a figure each, amber from 90%; before that day it was two lines of text and too wide. Network speed beside it is `panel.showNetwork`, off by default.
- **The output device's icon swaps the output.** With two or more devices to swap between, the icon sits on a button of its own on the volume tile (`PanelPart.Swap`). It is a part in itself: listed before its tile in the panel's hotspots so it is found first, lit alone, with no card. A click on it does what the swap hotkey does (`WM_PANEL_CLICK`); the rest of the tile still opens the Sound card.
- **Parts at the main taskbar's left end** (`panel.leftParts`, the launcher and the meter by default). The user asked for the meter there on 2026-12-13. A second panel window (`TaskbarPanel._lead`, panel number `LeadSurface`, 99) holds them while the left end is empty, which is found by reading the main taskbar's buttons the way the other monitors' are read (`LeadSpan`: the first good gap that begins in the taskbar's left quarter, so a Widgets button there is stepped over). The left end has to stop before the taskbar's middle, as it does where the icons are centred; the stretch after the last button, with the icons at the left and few of them, begins at the left too but runs on to the clock, and is not taken. It is whole or not there: when the left end is taken, too small, or not read yet, the main panel shows those parts beside the tray. It is looked at once a second and whenever the main panel comes or goes, not at every tick.
- **The launcher** (`Launcher.cs`, `LauncherCard.cs`, `launcher` in the settings). The user asked for it on 2026-12-13: groups such as games, social and sim racing, started one item at a time or all together, easy to edit, with a way into Claude.
  - **What a group holds.** Items with a name and a target: a path, a `shell:AppsFolder\<ID>` Start menu app, or a link. Everything is started through the shell (`Launcher.Start`), a program in its own folder, and always on a thread of its own (`StartLater`, `StartGroup`), so a slow target holds nothing up.
  - **Start all** starts what isn't running yet, 350 ms apart, on a thread of its own. **Close all** sends `SC_CLOSE` to the group's windows after a second press. A group's hotkey does Start all and says so in the popup.
  - **Running** (`RunningApps`) is worked out when asked, never watched: a process list by program name (Toolhelp), narrowed to this Windows account's session, then compared by full path, or by being the same program one folder below the one named, in a folder with a number to its name (`IsVersionOf`: an app that updates itself, as many chat apps do, keeps each version in its own folder under the one its Start menu entry points to; found on 2026-12-13, when one sitting in the tray read as not running); packaged apps and web apps by the app ID of a process with a window or of the window itself (a Store app's window belongs to a host process all of them share); apps started through an updater (`Update.exe`) by the name they give themselves. An app in the other account's session doesn't count. A file on another PC is never asked after, for its name, its icon's turn or what it runs: one that is off takes 5 seconds to say so (`Launcher.OnNetwork`).
  - **The card** shows a tile for each group with four icons across, or six where it would be taller than the screen; past that it shows the stretch that fits and the wheel moves it (`LauncherCard.Window`, which cuts the drawn card and shifts its places to click). Icons and running marks are read on a pool thread while the card is open and let go of when it closes. The last place in a group adds to it, or a small plus beside the group's name when its last row is full; a right-click on an item or a group's name opens a menu (`CardHit.Menu`), and the card stays open under the menu and under a window the menu's item opens (`CardPopup.Hold`, which counts). What a menu item does runs after its menu has closed, from the message loop. Changes are saved at once (`TrayApp.EditLauncher`). The settings window's Launcher page does the same on its own copy, saved with Save.
  - **Claude.** Where the Claude app answers `claude://` links, a section opens a new chat (`claude://claude.ai/new`), the chats and the projects (`/recents`, `/projects`: untried, they follow the site's addresses), a new Code session (`claude://code/new`), and the Code sessions last worked in. Those come from the records the app keeps under `%LOCALAPPDATA%\Claude-Data\<package>\claude-code-sessions` (title, time, archived or not), opened with `claude://claude.ai/epitaxy/<session id>`, the link the app's own session list gives out. Neither the records nor that link is documented, so when nothing can be read the section falls back to "New session in <folder>" for the folders in `~/.claude/projects`. A `claude.ai` address added as a link becomes a `claude://claude.ai/…` one.
  - **Elsewhere.** The groups are in the tray menu under **Launch**, and on the cheat sheet. The launcher's button needs cards on; a monitor's own panel shows it only if its entry says so (`showLauncher`).
- **Cards.** Resting the cursor on a part of the panel for 0.4 s lights that part and opens its card under it; with a card open, sliding to another part swaps cards after 0.12 s, and the card closes 0.3 s after the cursor has left both the part and the card. `MouseHook.PollCards` decides this on the hook thread and posts to the UI thread, where one window (`CardPopup`) shows whichever card is open. A card object is made when it opens and dropped when it closes, so nothing is kept or read between openings. Cards answer clicks, drags on sliders, and the wheel; the mouse hook hands the wheel over while the cursor is on a card. A slider being dragged keeps its card open wherever the drag wanders. A card and the cheat sheet never show together. Where the taskbar hides itself, a card stays while the cursor is on it. `panel.showCards` and the tray menu turn them off. The cards:
  - **Weather** (`WeatherCard.cs`): a top tinted by the weather that leads with the rain note, or else the weather in words; when rain or snow is due within two hours, a strip of how much in each quarter hour (the app already downloaded this and only used it for the note); then tiles for wind, humidity and the sun's times, the next 12 hours, and 7 days. All from the reading the app already holds. Its colours are in `WeatherColours`.
  - **Clock** (`ClockCard.cs`): time with seconds, the date, and a calendar the wheel or arrows turn.
  - **Volume** (`VolumeCard.cs`): main volume, outputs to switch between (the swap list first), a slider per app with sound, the microphone, and buttons for the mixer and Sound settings. Rows keep their place while the card is open, so nothing moves from under the cursor.
  - **Media** (`MediaCard.cs`): cover, title, artist, album, progress with seek, and previous, play or pause, next. It reads when it opens and when Windows reports a change. A seek is sent once the drag comes to rest, not at every step of it.
  - **System** (`SystemCard.cs`): per-core load, memory, network, and the heaviest apps, read once a second on a worker thread while the card is open.
  - **Microphone** (in `ClockCard.cs`): under the red mic, with a button to unmute.
- **Panels on other monitors' taskbars** (`TaskbarPanel.cs`, `panel.otherTaskbars`, on by default). The user chose this on 2026-12-11, to have app icons on the side monitors without TaskbarKit copying the taskbar's buttons.
  - **Where.** Each `Shell_SecondaryTrayWnd` gets a panel window owned by it, like the main one. The taskbars are looked for every 2 seconds, and matched to monitors again only when what was seen is different: which taskbars there are, where each is, and how the screens are laid out. A taskbar that is on no monitor yet is looked for again until it is. Before 2026-12-12 only the number of taskbars was compared, so after the screens woke up, with the taskbars there before they were in place, the side panels stayed gone until the app restarted. It may only use empty space (`TaskbarPanel.FreeSpan`): the left end when that is free, as it is with centred icons, and otherwise the gap between the buttons and the clock. `align` in the monitor's entry can ask for the left end, beside the clock, or the middle of the widest gap.
  - **Fitting.** The panel leaves parts out until it fits (`PanelFit`: media, meters, volume, weather) and hides when nothing does. The main taskbar's panel is unchanged: drawn whole, and hidden only at the taskbar's left edge.
  - **Finding the buttons.** The main taskbar's tray is a child window whose edge is free to read. A secondary taskbar has nothing like it, so its buttons are read through UI Automation (8 to 9 ms each on this PC), on a pool thread. That happens when a panel first appears, and 0.4 s and 1.5 s after Windows reports a window opening, closing, being replaced or changing monitor. The reports come from `RegisterShellHookWindow`, a documented call that gives a window the notices the taskbar itself gets; nothing is injected. A hidden window titled "TaskbarKit shell watch" on the panel thread receives them, and exists only while a secondary taskbar has a panel. Once a minute the buttons are read anyway, except while a full-screen app is in front.
  - **Per monitor.** The same `sideBars.monitors` entries as the bars, whether or not bars are on. A panel's number (`PanelHotspots.Surface`) is its monitor's place in `Monitors.List()`, as for a bar; a monitor has one or the other, never both.
  - **Same controls.** These are Windows taskbars, so the mouse watcher already treats them as such, buttons included. The hook is given the side panels' parts (`MouseHook.SidePanels`) for hover, cards and media.
  - **Alignment.** Windows has one icon alignment for every taskbar. Left on the sides with centred on the main one is only possible by injecting into Explorer (a Windhawk mod does it); the user ruled that out on 2026-12-11.
- **Bars on other monitors** (`SideBar.cs`, `sideBars` in the settings, off by default). The user chose this on 2026-12-10 over panels on Windows' own second taskbars, then turned those taskbars on the next day for the app icons. The bars stay for monitors without one; on this PC there is now none.
  - **Where.** Each monitor that has no Windows taskbar gets a bar: a strip the taskbar's height (in that monitor's scaling) on the edge the taskbar is on. A monitor where Windows shows a taskbar gets none.
  - **How.** A bar is a window registered as an app bar (`SHAppBarMessage`), which is how Windows' own taskbar keeps its strip. Maximised and snapped windows stop at it. Nothing in Explorer is touched. Starting, closing or updating the app frees and takes the strip again, so windows on those monitors shift by the bar's height.
  - **Per monitor.** `sideBars.monitors` says what each bar shows (and each panel on another monitor's taskbar): clock, weather, volume, what's playing, meters, and whether the parts sit left, centre or right. A monitor is named by where it is from the main one ("left", "right", "above", "below", "left 2"), because Windows' display numbers are not stable; on this PC they are 1, 2 and 5. A monitor with no entry shows clock, weather and volume, placed automatically (`align` "auto": the right of a bar). The **Monitors** page of the settings window edits this, and `--monitors` lists the names. The red mic shows on every bar. A bar too narrow for its parts leaves out media, then meters, then volume, then weather.
  - **Same controls.** The mouse watcher counts a bar as taskbar and all of it as empty space: the wheel changes the volume, middle-click mutes, a modifier with middle-click opens the mixer, Alt shows the cheat sheet, and resting on a part opens its card under that bar. A right-click opens the tray menu. The taskbar's buttons are not read while the cursor is on a bar.
  - **One status, filtered.** `RefreshStatus` reads each part once if any panel shows it, keeps the whole in `_status`, and hands the taskbar's panel and each bar only their own parts. Hover and card messages carry the panel's number (`PanelSpot`, `PanelHotspots.Surface`): 0 is the taskbar's panel.
  - **Full screen.** A bar goes behind a window that fills its monitor and comes back when it leaves (`Bar.IsUnderFullScreen`). With the strip reserved, a maximised window never reaches the monitor's edge, so reaching every edge is the whole test. Windows' own notice (`ABN_FULLSCREENAPP`) only prompts an earlier look. A game on the main monitor leaves the side bars showing.
- **Every card is drawn the same way** (`Theme.cs`): a dark ground (`Theme.Ground`) with each section on a lighter tile that has a thin edge, a line of light along its top and a shade under it. A card's title sits on the ground above its first tile (`CardCanvas.Heading`), and its buttons on the ground below the last. A section is wrapped in `CardCanvas.BeginTile` and `EndTile`, which need no height in advance; text on a tile needs `Back` set to the tile's colour, which those two do. The user picked this from mockups on 2026-12-12, first for the weather card and then for the rest.
- **Greys, with colour only where it says something.** The user asked for neutral greys, not blue, on 2026-12-05, and on 2026-12-12 for some colour on the weather card: an icon's weather, rain, how warm a day is, and the tint of that card's top (`WeatherColours`). The other cards stay grey, with amber for a bar that is nearly full and red for a muted microphone. The cheat sheet and the popup are still drawn flat on the older, slightly lighter grey (`Theme.Surface`).
- **Closing an app from its button checks the taskbar again first.** The hook's map of the buttons can be 4 seconds old while the cursor rests, so `OnTaskCloseRequested` re-reads it and drops the click unless the same running app is still under it. A dropped click is written to the log. The first wheel notch over a button re-reads the map too (`StepVolume`), and uses what is there now.
- **Times follow the PC's clock setting** in the cards: 24-hour where Windows is set to it (`Theme.TwelveHour`). The panel's own clock is always 12-hour with AM or PM.
- **Media** comes from Windows' media session API (WinRT). The project projects only the few namespaces it needs, through `Microsoft.Windows.CsWinRT` with `CsWinRTIncludes` and the PC's own Windows metadata, so the exe stays about 1 MB; the full Windows SDK projection would add 24 MB.
- **The panel** shows, left to right: a red mic when muted, the launcher's button (`panel.showLauncher`), processor over memory use (`panel.showMeters`), what's playing (`panel.showMedia`), the output device icon and volume (`panel.showVolume`), the time, day and date, a weather icon, the temperature, and two small lines: what is on its way ("Rain in 25 min") or, with nothing coming, the weather in words, over the day's high and low (↑ 58° ↓ 41°). The words are worked out once a minute for a reading (`PanelContent.View`), not at every tick. Status parts are read once a second (`RefreshStatus` in `TrayApp.cs`, `SystemMeters.cs`); the meter is not read while the panel is hidden. It sits left of the tray, lets clicks pass through, and hides when a fullscreen app covers the taskbar. Weather comes from Open-Meteo, which needs no key.

## Running light

The user plays games on this PC and will not put up with stutter. The app must cost next to nothing while it sits there, and new work must not change that.

- **Measure with `measure.ps1`** in the repo root. It only reads, and reports processor time from exact cycle counts, the handle count every 5 seconds, memory, and each thread's share. Task Manager's figures miss most of this app's work, because its threads wake briefly on timers.
- **Measured on 2026-12-05**, in milliseconds of processor time a second (10 ms is 1% of one core):
  - **A full-screen app in front: 0.5**, or 0.05% of one core, with the handle count steady (a full-screen test window; 0.6 with a real game earlier that day). That is 0.19 for the mouse watcher, 0.17 for the panel's thread and 0.13 for the main thread. Before that day's changes this case cost over 1% and the handle count climbed by 10 a second. With the game covering the taskbar but another app in front, it is about 1.7, since the mouse watcher is back to its normal pace.
  - **The desktop, panel showing, cursor elsewhere: 2.9.** Panel 1.5, mouse watcher 1.1, main thread 0.2.
  - **Cursor resting on the taskbar: 4.7.** The mouse watcher rises to 1.5 with its hook in, and reading the taskbar's buttons adds 1.2. That reading cost 9.6 before it slowed down for a resting cursor.
  - **A card held open, in all:** Weather 4.7 (it adds nothing), Clock 7, Media 8, Sound 10, System 11.5. Up to 2 of each figure was one-off compiling in the first minutes after a start.
  - **Drawing a card** takes 1 to 5 ms (`--bench-cards`).
- **The bars have no timer of their own** except one that fires as the minute turns. Everything else rides on the status read (`SideBars.Tick`, once a second on the main thread): whether the screens or taskbars changed, and whether a full-screen window covers a bar. A bar is drawn again only when what it shows is different, which for clock, weather and volume is once a minute. Measured on 2026-12-10 with a real game in front on the main monitor and both bars showing: 0.9 in all, of which the main thread was 0.25 (0.13 before the bars), the panel's thread 0.29 and the mouse watcher 0.26. A bar set to show the meters is drawn every second, and the meter is then read during a game too; that is why meters are off on a bar by default.
- **The panels on other monitors' taskbars ride on the panel's thread**, which already wakes for the main panel. They are looked at once a second, and when a status changes, a part is lit, the minute turns or a reading of the buttons falls due. Measured on 2026-12-11 with a real game in front on the main monitor and a panel on each side taskbar: the panel's thread 0.38, the mouse watcher 0.27, the main thread 0.19, about 0.9 in all, the same as with the bars. With the side panels turned off in the same session the panel's thread was 0.27, so the two cost about 0.12. Looking at them once a second instead of four times did not lower that, so the look itself is not where it goes; where it does go has not been found. Windows sent no window notices at all in a 20-second count, so the shell watch costs nothing while nothing opens or closes.
- **The left end of the main taskbar adds a reading of that taskbar** (about 20 ms on this PC, on a pool thread) to each reading of the side ones: after a window opens or closes, and once a minute outside a game. The main taskbar is only read while it is showing and there is something to put at its left end (`_leadScan`), so not under a full-screen app; what was known of it is kept meanwhile, and it is read as soon as that changes. On a PC with no other taskbar, the shell watch comes and goes with it. The window itself is looked at once a second. None of this was measured with `measure.ps1`: the session's screen was disconnected on 2026-12-13.
- **The launcher costs nothing closed.** Open, its card reads which apps are running every 2 seconds on a pool thread (11 to 14 ms for 19 items on this PC, by `--launcher`) and each icon once (5 to 80 ms each, the first time). Drawing it takes about 3 ms.
- **Reading a side taskbar's buttons** takes 8 to 9 ms and happens on a pool thread, only after a window opens, closes or changes monitor, and once a minute outside a game.
- **What runs all the time:** the mouse watcher's check (`MouseHook.Poll`, every 30 ms, or every 250 ms while a full-screen app is in front), the panel's tick (every 50 ms while it shows, every 250 ms while it is hidden), and the status read once a second. A check costs 40 to 60 millionths of a second, nearly all of it the thread waking up rather than the work it does, so fewer wake-ups save more than cheaper ones.
- **The low-level hooks are the part that can hold up a game.** While one is in, every mouse or key event in Windows waits for this app to pass it on. They are only in while the cursor is on a taskbar that is really showing at that point, or while the anywhere key is held with no full-screen app in front.
- **Nothing is looked up afresh on a timer.** `AudioService` keeps the device objects and the device list until Windows reports a device change, and `SystemMeters` keeps the network adapters until Windows reports a network change. The meter is not read, and nothing is drawn, while the panel is hidden.
- **Reading the taskbar's buttons is the dearest thing the app does**, about 5 ms each time, through UI Automation. Only the taskbar the cursor is on is read: with one on every monitor, reading all three took twice as long as the main one alone (38 ms against 17 on the clock, in `--taskbar-scan`). It is done every half second only while the cursor is in use on the taskbar (it moved, clicked, scrolled or Alt went down in the last 1.5 s), and every 4 seconds while it rests there. Anything that acts on the map and can't afford an old one reads it again first (`TaskbarLayout.EnsureFresh`).
- **COM objects made for one reading are let go of by hand** (`Marshal.ReleaseComObject`, as in `AudioSessions.Release`), not left for the garbage collector. Each is an open handle until then.
- **Cards and popups are drawn when they open**, never ahead of time. A new one should fetch what it shows when the cursor arrives, or use what the app already holds.
- **The garbage collector** is set to `SustainedLowLatency` in `Program.cs`, so tidying memory doesn't stop the hook thread.
- **The app tidies its own memory** (`MemoryTidy` in `TrayApp.cs`). The runtime waits until its young generation is full, and sizes that from the processor's cache: about 48 MB on this PC, which this app takes hours to fill. Until then nothing was tidied at all, and private memory climbed from 23 MB to 90 MB over an hour of opening cards. So after every 4 MB handed out the app asks for a small tidy, which takes about 0.9 ms (the longest seen was 1.9 ms). Opening every card 60 times now leaves private memory at 29 to 36 MB. `--memory` prints the running copy's figures, including how many tidies there have been and how long they took; Task Manager can't tell uncollected garbage from a leak.

## Per-account setup

Each Windows account does these once:

1. Run `TaskbarKit\dist\TaskbarKit.exe`.
2. Right-click the tray icon and tick **Start with Windows**. Do this from the tray menu, not from a Claude session, whose registry writes Windows doesn't see.
3. Drag the tray icon out of the overflow onto the taskbar.

Only the copy in `dist` is the installed app. Other `TaskbarKit.exe` files under `bin` and `obj` are build leftovers with their own, older settings file. **Start with Windows** records the path of the copy that was running when it was ticked, and the tick only shows that an entry exists, not which copy it points to.

On `Work`, git may refuse the folder as "dubious ownership" because `Adam` owns it. If so, run `git config --global --add safe.directory C:/Projects/TaskbarKit` once on that account.

Claude sessions and Claude's saved notes are stored per Windows account, so a session on the other account starts with this file and the commit history only.

## Open items (2026-12-13)

- **The 2026-12-13 work is untried on a real screen.** The tiles, the meter icons, the swap button, a click opening a card, the left end and the whole launcher were checked by drawing them off screen, by `--launcher` against this PC's apps, and by review of the code. Nothing was clicked, and the app's cost with them was not measured: the user was signed in to the other account. `docs/testing.md` lists what to try.
- **The Claude section's session list** leans on files and a link that Claude doesn't document.
- **Launcher edits while the settings window is open** stand if the window's Save comes without the launcher having been changed there too. Changed in both places, the window's copy wins.
- **The panels blink when the taskbar is raised.** At 01:10 on 2026-12-13, with the user at the PC, both panels on the main taskbar were made again and came back 4 seconds later ("A taskbar wouldn't take its panel" in the log). What the user did then is not known; opening Start is the likely cause. It is in `docs/testing.md`.
- **Snapping against a bar.** Maximised windows stop at a bar, and Windows reports the smaller work area. Dragging to the top edge and the corners, and the snap layouts bar that drops down while dragging, have not been tried against a bar; they are in `docs/testing.md`.
- **Windows shift when the app restarts.** A bar's strip is freed when the app exits and taken again when it starts, so every rebuild, update and hand-over moves the windows on the side monitors twice. A new copy can't take over the old one's app bar.
- **Hooks over a side taskbar or bar during a game.** With a game in front on the main monitor and the cursor resting on a side monitor's taskbar (or a bar), both hooks are in. A session kept bars the same as taskbars on 2026-12-10 without asking; the user has not decided whether the side monitors should go quiet during a game instead.
- **A new button under a side panel.** For about half a second after a window opens on a side monitor, its new button can be under the panel, until the taskbar has been read again. With the icons centred and the panel at the left end this only happens once the buttons have nearly filled the taskbar.
- **A taskbar Windows has raised.** While Start or search is open on a monitor, Windows lifts that monitor's taskbar above ordinary windows (`GetWindowBand` gives 6, against 1). On 2026-12-13 it left the right monitor's taskbar there with nothing open, for minutes. UI Automation reports nothing inside a raised taskbar, so a taskbar on another monitor gets no panel then, and a panel made then is given no owner by Windows and stays under the taskbar after it comes down. So every panel checks once a second that its taskbar owns it and is made again if not (`TickSlot`), trying every 2 seconds until the taskbar takes it; the log says when that starts and ends. What leaves a taskbar raised is not known.
- **The side taskbars with real input.** Cards, hover and the wheel on the side panels have not been tried with real input; the user was at the PC. They are in `docs/testing.md`.

- **Testing by hand.** `docs/testing.md` is the running list of everything that still needs real input, another PC or a person's eye. The user will work through it later. Add the untested parts of every new change to it, and tick items off or move them to **Problems found** as they're tried.
- **Panel width.** With every part on, the panel is about 650 DIP wide. On a smaller screen with many taskbar buttons it could sit over buttons; it only hides when it would reach the taskbar's left edge.
- **Windows clock.** The built-in clock still shows at the far right, so the time appears twice. Hiding it is on hold until the user says to do it.
- **Panel position.** The panel is left of the tray. The user asked about the far right. The full panel can only go there by modifying Explorer, which is ruled out. No decision yet.
- **Elevated windows.** The wheel and middle-click handling does not fire while an elevated window has focus.
- **The panel's own cost on the desktop.** Its thread wakes every 50 ms while the panel shows, which is 1.5 of the 2.9 ms a second the app costs there. Waking only when something changes would remove most of that. Not done; it costs nothing in a game, where the panel is hidden.
- **A click on a button just after the taskbar changed.** With the cursor resting on a button, a window opening or closing elsewhere moves the buttons, and for up to 4 seconds a middle-click there is dropped rather than risk closing the wrong app. The next click works. Seen in testing on 2026-12-05; a person moving onto the button doesn't meet it.
