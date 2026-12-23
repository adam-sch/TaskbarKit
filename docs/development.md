# Development notes

The PC the app is developed on, building, releasing, the source files, settings, command-line modes, the two Windows accounts, and what a Claude session has to know to test on this PC. `CLAUDE.md` holds the short rules; the detail is here.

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

Every running copy checks the latest release a minute after starting and every 6 hours (`Updater.cs`), and the tray menu's **Check for updates** checks at once. A newer release is downloaded next to the exe and checked against its SHA-256 and version. The running exe is then moved aside and the new file put in its place, and `SelfUpdate.cs` hands over to it the same way it does after `publish.ps1`. A lock file makes sure only one account installs. While a full-screen app is in front, the automatic check waits and looks again after 10 minutes, and the hand-over waits until that app has left the front (2026-12-23). It also waits while the settings window or one of the launcher's windows is open, which closing would lose. The new copy gives the old one up to a minute and a half to go. Automatic updates are quiet; a check from the menu shows the result in a popup. `"autoUpdate": false` turns the automatic checks off.

The settings file is written to a new file that then takes the old one's place, so a power cut can't leave half of one, and the text before is kept as `config.previous.json` (2026-12-23). Windows does that as two renames; a start that finds no `config.json` but a `config.json.<id>.tmp` finishes the save (`ConfigStore.FinishSave`). A `config.json` another program has locked is tried again every 3 seconds for a minute before it is reported, and nothing is saved over it meanwhile. At a start the app says at once that it is on defaults for now.

## Files

All source is in `TaskbarKit\`. In the repo root are `publish.ps1`, `release.ps1`, `install.ps1`, `measure.ps1` (what the running app costs; see `performance.md`), `README.md` (the public description, including every setting) and `.github\workflows\release.yml`.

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
| `Fade.cs` | `WindowFade`, which fades a card, the cheat sheet or the popup in and out |
| `Theme.cs` | The colours and what each means, the cards' fonts, `Card` (what every card is), and `CardCanvas`, which cards are drawn on |
| `CardPopup.cs` | The window that shows whichever card is open and passes it clicks, drags and the wheel. A second one shows the cheat sheet |
| `SkyScene.cs` | The sky along the top of the weather card |
| `ClockCard.cs`, `WeatherCard.cs`, `VolumeCard.cs`, `MediaCard.cs`, `SystemCard.cs` | The cards. `ClockCard.cs` also holds the muted-microphone card |
| `Launcher.cs` | The launcher's settings classes; starting an item or a group and closing a group (`Launcher`); which apps are running (`RunningApps`); shortcuts into the Claude app (`ClaudeLinks`) |
| `LauncherCard.cs` | The launcher's card, and the menus that change it in place |
| `LauncherDialogs.cs` | The small windows the launcher asks things in: a name, an item's details, which app |
| `ShellApps.cs` | What the Windows shell knows of a launcher target: the Start menu's apps, an icon, a name, and the program or app ID a running copy is known by |
| `ProcessSampler.cs` | Per-core load and the heaviest apps, for the System card |
| `GraphicsSampler.cs` | The graphics card's load, memory and temperature, for the System card |
| `CardPreviews.cs` | Draws and times every card from made-up contents |
| `SelfTest.cs` | Checks of what needs no screen or click: where a panel may go, which apps count as running, the settings, the launcher card's places to click |
| `SettingsForm.cs` | The settings window and its hotkey recorder; opens by itself on a first run (no config.json yet) |
| `TaskbarLayout.cs` | Works out which parts of the taskbar are empty, and which app button is where |
| `AppMatch.cs` | Finds a taskbar button's windows and audio sessions |
| `TaskbarPanel.cs` | The panel windows that sit on the Windows taskbars, the main one, the one at the main taskbar's left end and those on other monitors, all on one thread. Also `PanelHotspots` (where a panel's parts are on screen), `PanelSpot` (a part of one particular panel) and `PanelFit` (leaves parts out until a panel fits) |
| `SideBar.cs` | TaskbarKit's own bars on monitors with no Windows taskbar: `Monitors` names the monitors, `SideBars` decides which get a bar and feeds them, `Bar` is one bar's window |
| `PanelRenderer.cs` | Draws the panel: one line of type, with a capsule for a part that has a level. Also `PanelParts` and `PanelContent.Keep`, which pick the parts one panel shows |
| `SystemMeters.cs` | CPU, memory and network figures for the panel |
| `Media.cs` | What's playing, and play, pause, skip and seek, through Windows' media session API; the details and cover for the Media card, and the players it can go between |
| `Weather.cs`, `WeatherIcons.cs` | Open-Meteo readings, place lookup, weather icons |
| `Glyphs.cs`, `OsdForm.cs` | Tray and popup icons, the on-screen popup |
| `Native.cs` | Windows API declarations |

## Settings

Each PC keeps its own `config.json` next to the exe. It is not tracked. **Settings…** in the tray menu edits it through a window; Save writes the file and applies it at once. While a hotkey box in that window has focus, the global hotkeys are unregistered so the keys reach it. The defaults are in `AppConfig` in `Config.cs`. Hotkey defaults work on any keyboard (only one of the user's keyboards has F13): Ctrl+Alt+F10 mutes the mic, F11 swaps, F12 opens the mixer, with Ctrl/Shift+F13 and Pause as extras. Ctrl+Alt with a letter is avoided (AltGr on many layouts), and so is Ctrl+Backspace (it would take delete-word from every app). This PC's own config.json still uses Ctrl/Shift + Backspace for the mixer. A missing file is written out with them, and a setting missing from the file takes its default. Devices and the weather location have no default: devices are picked from the tray menu, and the location is typed into the file. Bars on other monitors (`sideBars.enabled`) are off by default, because turning them on takes a strip of screen that an update should not take unasked; this PC's config.json has them on, though with Windows' taskbar on every display there is nowhere for one. The panel on other monitors' Windows taskbars (`panel.otherTaskbars`) is on by default: it takes no space from anything. So are the launcher (`launcher.enabled`, with no groups until some are made) and the left end of the main taskbar (`panel.leftParts`: every part since 2026-12-13, when the user asked for everything at the left on all monitors, leaving the middle and right to Windows; a config.json written before then keeps the launcher and the meter); network speed on the panel (`panel.showNetwork`) is off. This PC's config.json holds the user's own launcher groups, which name their apps, so they stay out of tracked files. Keep `README.md` and `docs/hotkeys.html` in step with the defaults.

On this PC the live file is `TaskbarKit\dist\config.json`, and both accounts read it. The app reloads it when it changes, so no restart is needed.

Since 2026-12-22, Save in the settings window writes only what was changed in that window on top of the settings as they are by then (`ConfigStore.Merge`), so a change made meanwhile from the tray menu, in the file or on the other account stands. A list counts as one setting. While the file has an error nothing is saved over it from the tray menu or a card, and a popup says so; Save in the settings window first keeps the broken file as `config.bad.json`.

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
| `--dump-cards <dir> [scale]` | Draws every card from made-up contents to `card-<name>.png`, and all of them to `cards-preview.png`. Nothing personal is in them. The README's picture, `docs/cards.png`, is six of these at scale 1.25 put side by side; make it again when a card's look changes |
| `--bench-cards [scale]` | Prints how long each card takes to draw |
| `--top [seconds]` | Prints processor load core by core, the graphics card's figures and the heaviest apps, as the System card reads them, and how long each reading took |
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

## Per-account setup

Each Windows account does these once:

1. Run `TaskbarKit\dist\TaskbarKit.exe`.
2. Right-click the tray icon and tick **Start with Windows**. Do this from the tray menu, not from a Claude session, whose registry writes Windows doesn't see.
3. Drag the tray icon out of the overflow onto the taskbar.

Only the copy in `dist` is the installed app. Other `TaskbarKit.exe` files under `bin` and `obj` are build leftovers with their own, older settings file. **Start with Windows** records the path of the copy that was running when it was ticked, and the tick only shows that an entry exists, not which copy it points to.

On `Work`, git may refuse the folder as "dubious ownership" because `Adam` owns it. If so, run `git config --global --add safe.directory C:/Projects/TaskbarKit` once on that account.

Claude sessions and Claude's saved notes are stored per Windows account, so a session on the other account starts with this file and the commit history only.

## Working from a Claude session on this PC

- **A Claude session's shell has its own copy of the registry.** The Claude desktop app is a packaged app, so `HKCU` writes from its shell go to a private copy that the rest of Windows never reads, and its `HKCU` reads can show values Windows doesn't have, or hide ones it does. The first **Start with Windows** entry for `Adam` went there on 2026-12-01, so Windows did not start the app at sign-in until this was found on 2026-12-04. Read and write per-account registry settings through `StdRegProv` under `HKEY_USERS\<SID>` (`Invoke-CimMethod -Namespace root\default -ClassName StdRegProv`), or let the app do it from its tray menu. `Win32_StartupCommand` shows the start-up entries Windows really has.
- **Testing with input from a session.** With the user away, a session can move the mouse, scroll, click and press keys through `SendInput`. Aim keys and clicks at a window the session opened itself, never at the user's apps, and stop when Windows reports input the session didn't send. Three things to know: the keyboard hook ignores injected keys, so Alt for the cheat sheet can't be test-pressed (post `WM_CHEAT_SHEET` to the app's "TaskbarKit" window with 1 to show it and 0 to hide it); the app's windows are titled "TaskbarKit panel" (one per taskbar that has a panel), "TaskbarKit bar", "TaskbarKit card", "TaskbarKit cheat sheet" and "TaskbarKit popup", so a test can find them; and a process started hidden has its first window hidden too. Before every click, check which program's window is under the point (`WindowFromPoint`): on 2026-12-13 a window the test expected in front had opened behind the Claude app, and one click landed there. And don't click the main panel where it lies over app buttons: the click is the button's.
- **A session sees nothing while the user is signed in to the other account.** Its own Windows session is then disconnected: screenshots come out blank, the taskbars report themselves raised (band 6) and unreadable, the main screen reads as one 6720 px wide monitor, and input can't be sent. `query session` shows which account is at the console. On 2026-12-13 the user switched to `Work` minutes into a long unattended job, so the panel's new look, the left end, the swap button and the launcher went untried on a real screen; `docs/testing.md` has them. Both accounts run the build in `dist`, so every `publish.ps1` changes what the user is looking at on the other account within seconds.
- **With the main monitor off, the screens are laid out differently.** The user confirmed it on 2026-12-13: Windows then has a portrait monitor as the main one, so the main taskbar is 1440 px wide at 100%, and the 4K one reads as 1920 × 1080 at the right. Screenshots and input still work. The app follows within 2 to 5 seconds ("A taskbar on another monitor isn't on a monitor the app can name yet" in the log, then "all placed now").

## History worth knowing

- The weather location was removed from the whole history before the first push on 2026-12-03. The repo is public: keep personal details out of tracked files.
