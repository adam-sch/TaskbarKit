# TaskbarKit

A Windows tray app that adds three things to the taskbar:

- a hotkey that swaps between two audio devices,
- volume control with the mouse wheel over the taskbar,
- a clock and weather panel drawn on the taskbar.

It replaces Windhawk mods, which were unreliable on this PC. It must stay a separate program that does not inject into Explorer, because injected code breaks when a Windows Insider build changes the taskbar.

## How to work in this repo

- **One thing at a time.** Give a short, clear overview and any necessary questions, then wait for the answer.
- **Work lands as commits on `main`.** The commit identity is set in the repo (`adam-sch`, GitHub no-reply address). There is no remote yet.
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
- To compile or render previews without touching the installed app, run `dotnet build TaskbarKit\TaskbarKit.csproj -c Release -r win-x64 --self-contained false` and use the exe under `TaskbarKit\bin\Release\net10.0-windows\win-x64\`.

## Files

All source is in `TaskbarKit\`.

| File | What it holds |
|---|---|
| `Program.cs` | Entry point, single-instance check, command-line modes |
| `SelfUpdate.cs` | Restarts a running copy when a rebuild replaces its file |
| `TrayApp.cs` | Tray icon and menu, hotkeys, start with Windows; wires the parts together |
| `Config.cs` | Settings classes, loading and hot reload, the log |
| `Audio.cs`, `Switcher.cs` | Audio devices, volume and mute, the device swap |
| `MouseHook.cs`, `Keyboard.cs` | Wheel and middle-click handling, the held-Alt watch for the cheat sheet, hotkey parsing, key state |
| `CheatSheet.cs` | The cheat sheet: its content built from the settings, its drawing, its popup window |
| `TaskbarLayout.cs` | Works out which parts of the taskbar are empty |
| `TaskbarPanel.cs` | The panel window that sits on the taskbar |
| `PanelRenderer.cs` | Draws the clock and weather into the panel |
| `Weather.cs`, `WeatherIcons.cs` | Open-Meteo readings, place lookup, weather icons |
| `Glyphs.cs`, `OsdForm.cs` | Tray and popup icons, the on-screen popup |
| `Native.cs` | Windows API declarations |

## Settings

`TaskbarKit\dist\config.json` holds the live settings and is tracked. The app reloads it when it changes, so no restart is needed. Both accounts read the same file.

Two more files sit next to the exe and are not tracked: `places.json` (weather places already looked up) and `taskbarkit.log`.

## Command-line modes

| Mode | What it does |
|---|---|
| `--status` | Prints the current devices, volume and bindings |
| `--list` | Lists the active audio outputs |
| `--volume` | Prints the volume |
| `--swap` | Swaps the audio device |
| `--quit` | Asks the running copy to exit |
| `--weather [place]` | Looks up a place and prints its reading |
| `--dump-panel <dir>` | Writes sample panels and every weather icon to `panel-preview.png` |
| `--dump-cheatsheet <dir>` | Writes the cheat sheet for the current settings to `cheatsheet-preview.png` |
| `--dump-icons <dir>` | Writes the tray icons as images |
| `--taskbar-scan` | Prints what the app sees on the taskbar |
| `--after <pid>` | Internal. A copy handing over to a new build starts it this way; the new copy waits for that process to exit, then runs as the normal tray app |

## What the app does now

"Modifier" means left or right Ctrl or Shift. One of them is enough.

- **Modifier + F13** swaps the audio device, including the communications device.
- **Modifier + Backspace**, or **modifier + middle-click on the taskbar**, opens the classic volume mixer.
- **Wheel over the taskbar** changes the volume.
- **Middle-click on empty taskbar space** mutes.
- **Left Ctrl + wheel or middle-click anywhere** changes the volume or mutes. This key is provisional; the user wants to come back to it.
- **Holding Alt on its own over empty taskbar space** for 0.3 s shows a cheat sheet of every control, built from `config.json`. It closes when Alt is released or another key is pressed, so Alt+Tab and other shortcuts are left alone. While it is open, the app presses an unassigned key (0xE8) so the app in front does not open its menu when Alt is released. The keyboard hook only watches and is only installed while the cursor is over the taskbar. `"cheatSheet": false` turns it off.
- **The panel** shows the time, day and date, a weather icon, the temperature, and a bar from the day's low to its high. It sits left of the tray, lets clicks pass through, and hides when a fullscreen app covers the taskbar. Weather comes from Open-Meteo, which needs no key.

## Per-account setup

Each Windows account does these once:

1. Run `TaskbarKit\dist\TaskbarKit.exe`.
2. Right-click the tray icon and tick **Start with Windows**.
3. Drag the tray icon out of the overflow onto the taskbar.

Only the copy in `dist` is the installed app. Other `TaskbarKit.exe` files under `bin` and `obj` are build leftovers with their own, older settings file. **Start with Windows** records the path of the copy that was running when it was ticked, and the tick only shows that an entry exists, not which copy it points to.

On `Work`, git may refuse the folder as "dubious ownership" because `Adam` owns it. If so, run `git config --global --add safe.directory C:/Projects/TaskbarKit` once on that account.

Claude sessions and Claude's saved notes are stored per Windows account, so a session on the other account starts with this file and the commit history only.

## Open items (2026-12-02)

- **Windows clock.** The built-in clock still shows at the far right, so the time appears twice. Hiding it is on hold until the user says to do it.
- **Panel position.** The panel is left of the tray. The user asked about the far right. The full panel can only go there by modifying Explorer, which is ruled out. No decision yet.
- **`Work` setup.** On 2026-12-02 `Work` was switched from the leftover copy in `bin` to the `dist` copy, and the panel now shows there. At that point `Work` had no **Start with Windows** entry, so the user still needs to tick it there. The hand-over between builds was tested with `Adam`'s copy while `Adam` was signed in but not at the screen. It has not yet been tested with a copy started by `Work`.
- **Cheat sheet.** Added on 2026-12-02 and checked only as a rendered image (`--dump-cheatsheet`). A real Alt press over the taskbar, and whether the menu-key trick stops menus opening in Explorer and Office, still need the user to try them.
- **Light taskbar.** The black-on-light rendering has not been checked by eye.
- **Elevated windows.** The wheel and middle-click handling does not fire while an elevated window has focus.
