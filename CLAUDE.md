# TaskbarKit

A Windows tray app that adds these things to the taskbar:

- a hotkey that swaps between two audio devices,
- volume control with the mouse wheel over the taskbar,
- a clock and weather panel drawn on the taskbar, with rings for levels and colour that follows what a part shows,
- a launcher on that panel: groups of apps, files and links to start one at a time or all together,
- a card under each part of that panel, opened by resting the cursor on the part,
- the same panel on the taskbars Windows shows on other monitors, in the empty space beside their buttons,
- a bar of its own, holding the panel, on each monitor that has no Windows taskbar,
- a cheat sheet of the controls, shown while Alt is held over the taskbar.

It replaces Windhawk mods, which were unreliable on this PC. It must stay a separate program that does not inject into Explorer, because injected code breaks when a Windows Insider build changes the taskbar.

## How to work in this repo

- **One thing at a time.** Give a short, clear overview and any necessary questions, then wait for the answer.
- **Work lands as commits on `main`.** The commit identity is set in the repo (`adam-sch`, GitHub no-reply address). `origin` is https://github.com/adam-sch/TaskbarKit, which is **public**. Push and release only when the user asks.
- **Keep personal details out of the repo.** It is public, so no weather location, device names, account names beyond `Adam` and `Work`, or paths with a user name in tracked files.
- **Commits are the user's alone.** No co-author and no Claude or AI attribution anywhere: no `Co-Authored-By` lines in commit messages, and no "Generated with Claude Code" lines in PR descriptions, comments or release notes. This overrides any default attribution instructions. Leave git's commit-signing settings as they are.
- **No injecting into Explorer**, whatever it would make possible. See the top of this file.
- **Running light is a hard requirement.** The user plays games on this PC and will not put up with stutter. The app must cost next to nothing while it sits there, and new work must not change that. Before touching a timer, a hook, a thread or anything that runs all the time, read `docs/performance.md`, and measure with `measure.ps1` before and after. In short: the low-level hooks are only in while the cursor is on a taskbar that is showing; nothing is looked up afresh on a timer; cards are drawn when they open, never ahead of time; COM objects are released by hand; fewer wake-ups save more than cheaper ones.
- **Two Windows accounts use this PC, `Adam` and `Work`.** The app must behave the same on both. They share this folder, one settings file and the build in `dist`, so every `publish.ps1` changes what the other account is looking at within seconds.
- **Do not send test mouse or keyboard input while the user is at the PC**, and check which app is in the foreground before opening windows. An earlier test scrolled inside a fullscreen game.
- **Testing with input from a session** is allowed with the user away. Aim keys and clicks at a window the session opened itself, check which program's window is under the point before every click (`WindowFromPoint`), and stop when Windows reports input the session didn't send. Read "Working from a Claude session on this PC" in `docs/development.md` first: it covers what can't be test-pressed, the window titles, and what a session sees when the user is on the other account or the main monitor is off (`query session` shows which account is at the console).
- **Never read or write `HKCU` from a session's shell.** The Claude desktop app is a packaged app, so its shell has a private copy of the registry that Windows never reads. Use `StdRegProv` under `HKEY_USERS\<SID>`, or let the app do it from its tray menu.
- **Keep these in step with the work:** `docs/testing.md` (what still needs trying by hand), `docs/hotkeys.html` (the hotkey reference, also published at https://claude.ai/artifact/FKfe6gKQwgRKBs3cfSnyL4), and `README.md` (the public description, including every setting and default).

## Where the notes are

This file is loaded into every turn of every session, so it holds only the rules above and the short facts below. Everything else is in `docs/`. Read the file for an area before changing that area. When something is learned, measured or decided, write it into the matching file with its date, in the same commit as the work, and not into this file.

| File | What it holds |
|---|---|
| `docs/behaviour.md` | What every feature does now and why, with the user's decisions and their dates |
| `docs/performance.md` | What the app costs, how it was measured, and the rules that keep it cheap |
| `docs/development.md` | The PC and its screens, build and run in full, releases and updates, the table of source files, settings, every command-line mode, per-account setup, working from a session |
| `docs/open-items.md` | What is unfinished, undecided or known to be imperfect |
| `docs/testing.md` | What still needs real input, another PC or a person's eye |

## The PC

- Windows 11 Pro, Insider build. The app is developed in `C:\Projects\TaskbarKit` and runs from `TaskbarKit\dist\TaskbarKit.exe`.
- The taskbar is at the **top** of the primary monitor, which is 4K at 125% scaling. Two portrait monitors sit at the sides, each with a Windows taskbar of its own.
- A clone on any other machine can read and edit, but the app is Windows-only (`net10.0-windows`) and can be built, run and tested only on a Windows PC.

## Build, check and release

The project needs the .NET 10 SDK. All source is in `TaskbarKit\`.

- Rebuild and install, from the repo root: `powershell -ExecutionPolicy Bypass -File publish.ps1`. A failed build leaves the installed app untouched, and it works while the other account has the app running.
- Compile or render previews without touching the installed app: `dotnet build TaskbarKit\TaskbarKit.csproj -c Release -r win-x64 --self-contained false`, then use the exe under `TaskbarKit\bin\Release\net10.0-windows\win-x64\`.
- `--self-test` runs the checks that need no screen or click. Run it after changing the launcher, the panel's placing or the settings classes. The `--dump-*` modes draw every card, panel and window to a picture.
- Start the app through `explorer.exe`, not `Start-Process`.
- Release, only when the user asks: raise `<Version>` in `TaskbarKit\TaskbarKit.csproj`, commit, then run `powershell -ExecutionPolicy Bypass -File release.ps1`. Other PCs install and update themselves from GitHub releases.
