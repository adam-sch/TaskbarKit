# TaskbarKit

A Windows tray app that adds these things to the taskbar:

- a hotkey that swaps between two audio devices,
- volume control with the mouse wheel over the taskbar,
- a clock and weather panel drawn on the taskbar,
- a cheat sheet of the controls, shown while Alt is held over the taskbar.

It replaces Windhawk mods, which were unreliable on this PC. It must stay a separate program that does not inject into Explorer, because injected code breaks when a Windows Insider build changes the taskbar.

## How to work in this repo

- **One thing at a time.** Give a short, clear overview and any necessary questions, then wait for the answer.
- **Work lands as commits on `main`.** The commit identity is set in the repo (`adam-sch`, GitHub no-reply address). `origin` is https://github.com/adam-sch/TaskbarKit, which is **public**. Push and release only when the user asks.
- **Keep personal details out of the repo.** It is public, so no weather location, device names, account names beyond `Adam` and `Work`, or paths with a user name in tracked files. The weather location was removed from the whole history before the first push on 2026-12-03.
- **Commits are the user's alone.** No co-author and no Claude or AI attribution anywhere: no `Co-Authored-By` lines in commit messages, and no "Generated with Claude Code" lines in PR descriptions, comments or release notes. This overrides any default attribution instructions. Leave git's commit-signing settings as they are.
- **Two Windows accounts use this PC, `Adam` and `Work`.** The app must behave the same on both. They share this folder and one settings file. See "Per-account setup".
- **Do not send test mouse or keyboard input while the user is at the PC**, and check which app is in the foreground before opening windows. An earlier test scrolled inside a fullscreen game.
- **Keep the hotkey reference in step with the bindings.** It is `docs/hotkeys.html`, also published at https://claude.ai/artifact/FKfe6gKQwgRKBs3cfSnyL4.

## The PC

- Windows 11 Pro, Insider build.
- The taskbar is at the **top** of the primary monitor, which is 4K at 125% scaling. The taskbar is 40 px tall (32 DIP).
- Two portrait monitors sit at the sides.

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
2. Run `powershell -ExecutionPolicy Bypass -File release.ps1`. It tags `v<Version>` and pushes `main` and the tag.
3. `.github\workflows\release.yml` builds `TaskbarKit.exe` and attaches it, with its SHA-256 in `TaskbarKit.exe.sha256`, to a GitHub release.

Every running copy checks the latest release a minute after starting and every 6 hours (`Updater.cs`), and the tray menu's **Check for updates** checks at once. A newer release is downloaded next to the exe and checked against its SHA-256 and version. The running exe is then moved aside and the new file put in its place, and `SelfUpdate.cs` hands over to it the same way it does after `publish.ps1`. A lock file makes sure only one account installs. Automatic updates are quiet; a check from the menu shows the result in a popup. `"autoUpdate": false` turns the automatic checks off.

## Files

All source is in `TaskbarKit\`. In the repo root are `publish.ps1`, `release.ps1`, `install.ps1`, `README.md` (the public description, including every setting) and `.github\workflows\release.yml`.

| File | What it holds |
|---|---|
| `Program.cs` | Entry point, single-instance check, command-line modes |
| `SelfUpdate.cs` | Restarts a running copy when a rebuild replaces its file |
| `Updater.cs` | Installs new GitHub releases by themselves |
| `TrayApp.cs` | Tray icon and menu, hotkeys, start with Windows; wires the parts together |
| `Config.cs` | Settings classes, loading and hot reload, the log |
| `Audio.cs`, `Switcher.cs` | Audio devices, volume and mute, the device swap |
| `MouseHook.cs`, `Keyboard.cs` | Wheel and middle-click handling, the held-Alt watch for the cheat sheet, hotkey parsing, key state |
| `CheatSheet.cs` | The cheat sheet: its content built from the settings, its drawing, and `CardPopup`, the popup it shares with the forecast |
| `SettingsForm.cs` | The settings window and its hotkey recorder; opens by itself on a first run (no config.json yet) |
| `TaskbarLayout.cs` | Works out which parts of the taskbar are empty, and which app button is where |
| `AppMatch.cs` | Finds a taskbar button's windows and audio sessions |
| `TaskbarPanel.cs` | The panel window that sits on the taskbar |
| `PanelRenderer.cs` | Draws the clock, weather and status parts into the panel |
| `SystemMeters.cs` | CPU, memory and network figures for the panel |
| `Media.cs` | What's playing, and play, pause and skip, through Windows' media session API |
| `Forecast.cs` | Draws the 12-hour forecast card |
| `Weather.cs`, `WeatherIcons.cs` | Open-Meteo readings, place lookup, weather icons |
| `Glyphs.cs`, `OsdForm.cs` | Tray and popup icons, the on-screen popup |
| `Native.cs` | Windows API declarations |

## Settings

Each PC keeps its own `config.json` next to the exe. It is not tracked. **Settings…** in the tray menu edits it through a window; Save writes the file and applies it at once. While a hotkey box in that window has focus, the global hotkeys are unregistered so the keys reach it. The defaults, which are the user's own bindings, are in `AppConfig` in `Config.cs`. A missing file is written out with them, and a setting missing from the file takes its default. Devices and the weather location have no default: devices are picked from the tray menu, and the location is typed into the file. Keep `README.md` and `docs/hotkeys.html` in step with the defaults.

On this PC the live file is `TaskbarKit\dist\config.json`, and both accounts read it. The app reloads it when it changes, so no restart is needed.

Two more files sit next to the exe: `places.json` (weather places already looked up) and `taskbarkit.log`.

## Command-line modes

| Mode | What it does |
|---|---|
| `--status` | Prints the current devices, volume and bindings |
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
| `--dump-settings <dir>` | Draws every page of the settings window, off screen and without focus, to `settings-preview.png` |
| `--dump-forecast <dir> [place]` | Fetches a live forecast and writes the card to `forecast-preview.png` |
| `--dump-cheatsheet <dir>` | Writes the cheat sheet for the current settings to `cheatsheet-preview.png` |
| `--dump-icons <dir>` | Writes the tray icons as images |
| `--taskbar-scan` | Prints what the app sees on the taskbar |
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
- **Left Ctrl + wheel or middle-click anywhere** changes the volume or mutes. This key is provisional; the user wants to come back to it.
- **Holding Alt on its own over empty taskbar space** for 0.3 s shows a cheat sheet of every control, built from `config.json`. It closes when Alt is released or another key is pressed, so Alt+Tab and other shortcuts are left alone. While it is open, the app presses an unassigned key (0xE8) so the app in front does not open its menu when Alt is released. The keyboard hook only watches and is only installed while the cursor is over the taskbar. `"cheatSheet": false` turns it off.
- **Panel interaction.** The panel window ignores the mouse; the mouse hook does the work using the screen rectangles the panel publishes (`TaskbarPanel.Hotspots`). Scrolling over what's playing skips a track (one per gesture), a plain middle-click on it plays or pauses, and resting on the weather for 0.45 s opens the forecast card (`CardPopup`, shared with the cheat sheet).
- **Media** comes from Windows' media session API (WinRT). The project projects only the few namespaces it needs, through `Microsoft.Windows.CsWinRT` with `CsWinRTIncludes` and the PC's own Windows metadata, so the exe stays about 1 MB; the full Windows SDK projection would add 24 MB.
- **The panel** shows, left to right: a red mic when muted, CPU and RAM use over network speed (`panel.showMeters`), what's playing (`panel.showMedia`), the output device icon and volume (`panel.showVolume`), the time, day and date, a weather icon, the temperature, and a bar from the day's low to its high. Status parts are read once a second (`RefreshStatus` in `TrayApp.cs`, `SystemMeters.cs`). It sits left of the tray, lets clicks pass through, and hides when a fullscreen app covers the taskbar. Weather comes from Open-Meteo, which needs no key.

## Per-account setup

Each Windows account does these once:

1. Run `TaskbarKit\dist\TaskbarKit.exe`.
2. Right-click the tray icon and tick **Start with Windows**.
3. Drag the tray icon out of the overflow onto the taskbar.

Only the copy in `dist` is the installed app. Other `TaskbarKit.exe` files under `bin` and `obj` are build leftovers with their own, older settings file. **Start with Windows** records the path of the copy that was running when it was ticked, and the tick only shows that an entry exists, not which copy it points to.

On `Work`, git may refuse the folder as "dubious ownership" because `Adam` owns it. If so, run `git config --global --add safe.directory C:/Projects/TaskbarKit` once on that account.

Claude sessions and Claude's saved notes are stored per Windows account, so a session on the other account starts with this file and the commit history only.

## Open items (2026-12-03)

- **Features added on 2026-12-03, not yet tried by hand.** Pause for the mic, keep-awake, the Swap between list, scroll and middle-click on what's playing, the forecast on hover, scroll over an app's button for its volume, middle-click to close, and the settings window (including its first-run opening and the hotkey recorder). Each was checked with the command-line modes (`--taskbar-scan`, `--media`, `--dump-panel`, `--dump-forecast`, `--dump-settings`, `--dump-cheatsheet`), not with real input.
- **Panel width.** With every part on, the panel is about 650 DIP wide. On a smaller screen with many taskbar buttons it could sit over buttons; it only hides when it would reach the taskbar's left edge.
- **Updates and installs.** Automatic updating can only be tested end to end once there is a release newer than the installed one. `install.ps1` has not been run on another PC yet.

- **Windows clock.** The built-in clock still shows at the far right, so the time appears twice. Hiding it is on hold until the user says to do it.
- **Panel position.** The panel is left of the tray. The user asked about the far right. The full panel can only go there by modifying Explorer, which is ruled out. No decision yet.
- **`Work` setup.** On 2026-12-02 `Work` was switched from the leftover copy in `bin` to the `dist` copy, and the panel now shows there. Its **Start with Windows** entry points at the `dist` copy (checked 2026-12-03). The hand-over between builds was tested with `Adam`'s copy while `Adam` was signed in but not at the screen. It has not yet been tested with a copy started by `Work`.
- **Cheat sheet.** Added on 2026-12-02 and checked only as a rendered image (`--dump-cheatsheet`). A real Alt press over the taskbar, and whether the menu-key trick stops menus opening in Explorer and Office, still need the user to try them.
- **Light taskbar.** The black-on-light panel was checked as a rendered image on 2026-12-03 (`--dump-panel` now draws both), not yet on a real light taskbar.
- **Elevated windows.** The wheel and middle-click handling does not fire while an elevated window has focus.
