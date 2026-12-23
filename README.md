# TaskbarKit

A small Windows 11 tray app that adds a few things to the taskbar:

- **Swap the audio output** between two or more devices with a hotkey, a click on the device's icon on the taskbar, or a click on the tray icon.
- **Mute the microphone** with one key, with a red indicator on the taskbar while it's muted.
- **Scroll over the taskbar** to change the volume, or over an app's button to change just that app; **middle-click** empty taskbar space to mute, or an app's button to close it.
- **Clock and weather** drawn on the taskbar, left of the tray: time, day and date, conditions, temperature, what's on its way ("Rain in 25 min"), and the day's high and low. Optionally also what's playing, the output device and volume, and processor and memory use. Levels are capsules that fill, and colour follows what a part shows: load, the weather, a muted microphone.
- **A launcher.** A button on the panel opens your groups of apps, files, folders and links. Click one to start it, or to go to its window if it is already open, or **Start all** to start whatever in a group isn't running yet: every small app a sim-racing session needs, say. **Close all** asks them to close again. A group can have a hotkey. Add things from the Start menu, from what's on the taskbar, or by browsing, and right-click anything on the launcher to rename, move or remove it. Where the Claude app is installed, the launcher also opens a new chat, your chats and projects, and the Code sessions you last worked in.
- **A card under each part of the panel.** Rest the cursor on a part and a card opens under it:
  - **Weather:** the sky as it is now, with the sun or the moon where it really is, a note when rain is about to start or stop, the next 12 hours as a curve, wind, daylight and humidity, and the week ahead.
  - **Clock:** the time with seconds, the date in full, and a month calendar with week numbers that the wheel or the arrows turn.
  - **Volume:** a slider for the main volume, the outputs to switch between, a slider for each of up to six apps that have sound (a line says how many more there are and opens the mixer), the microphone by name, with a list to choose another as the default, and buttons for the mixer and Sound settings.
  - **What's playing:** the cover, title, artist and album, a progress bar you can click or drag where the app allows it, and previous, play or pause, and next. With more than one player open, a button for each: click one to see and control it until the card closes.
  - **Meter:** the processor core by core, memory, the graphics card's load, memory and temperature, network speed, and the apps using the most processor and memory.
  - **Launcher:** the groups, with a mark under each app that is running.
- **Media controls on the panel.** Scroll over what's playing to skip tracks; middle-click it to play or pause.
- **On your other monitors too.** Where Windows shows its taskbar on another monitor, the panel goes on that one as well, in the empty space beside its buttons. On a monitor with no Windows taskbar, TaskbarKit can show a slim bar of its own on the same edge instead (off until you turn it on). Each monitor picks its own parts, so a narrow or portrait monitor can show only the clock while a wide one shows everything. Scrolling, middle-click, the cards and the cheat sheet work there as they do on the main taskbar.
- **Hold Alt** over empty taskbar space to see a cheat sheet of every control. **Controls…** in the tray menu shows it too.

It runs as its own program and does not inject anything into Explorer, so Windows updates that change the taskbar don't break it.

![The panel on a dark and on a light taskbar, with made-up contents](docs/panel.png)

![The cards, drawn with made-up contents](docs/cards.png)

## Install

Run this in PowerShell:

```powershell
irm https://raw.githubusercontent.com/adam-sch/TaskbarKit/main/install.ps1 | iex
```

This puts TaskbarKit in `%LOCALAPPDATA%\Programs\TaskbarKit` for your Windows account, starts it, and has it start with Windows. If the .NET 10 Desktop Runtime is missing, it installs it with winget, which may ask for permission. The app isn't signed, so a PC with Smart App Control turned on may refuse to run it.

On its first start the settings window opens. Tick the devices to swap between, set your weather location under **Panel and weather**, and save. Everything else can stay as it is. You can drag the tray icon out of the overflow onto the taskbar so it's always in view.

## Updates

Each running copy checks GitHub for a new release a minute after it starts and every 6 hours after that. When it finds one, it downloads it, checks it against the release's SHA-256, and restarts into it. While a full-screen app such as a game is in front it waits. Your settings are kept. **Check for updates** in the tray menu checks right away. Set `"autoUpdate": false` to turn automatic updates off.

## Controls

These are the defaults, which work on any keyboard: Ctrl+Alt+F10, F11 and F12 for the microphone, the swap and the mixer, with F13 and Pause as extras on keyboards that have them. All of them can be changed under **Settings…** in the tray menu.

| Action | Default |
|---|---|
| Swap the audio output | Ctrl+Alt+F11, Ctrl or Shift + F13, click the output device's icon on the panel, or left-click the tray icon |
| Change the volume | Scroll over the taskbar, or hold Ctrl and Alt and scroll anywhere (not in a full-screen app) |
| Mute | Middle-click empty taskbar space, hold Ctrl and Alt and middle-click anywhere (not in a full-screen app), or middle-click the tray icon |
| Mute the microphone | Ctrl+Alt+F10, or Pause. A red microphone shows on the panel while it's muted |
| Volume mixer | Ctrl+Alt+F12, or Ctrl or Shift + middle-click on the taskbar |
| An app's volume | Scroll over its taskbar button while it's playing sound. Over any other button, scrolling changes the main volume |
| Close an app | Middle-click its taskbar button. Every window in the group closes, as if you'd clicked each one's close button |
| Skip track | Scroll over what's playing on the panel: down for next, up for previous |
| Play or pause | Middle-click what's playing on the panel |
| Open a part's card | Rest the cursor on that part of the panel, or click it. Move away and it closes |
| Start something | Click the launcher's button on the panel, then an item, or **Start all** for its whole group. The groups are in the tray menu too, under **Launch** |
| Change the launcher | Click **Add** at the end of a group, or right-click an item or a group's name. **Launcher settings…** opens its page in the settings |
| Use a card | Click its buttons and rows, drag its sliders, or scroll over a slider or the calendar |
| Cheat sheet | Hold Alt over empty taskbar space, or over a bar on another monitor |
| This app's menu | Right-click the tray icon, or a bar on another monitor |

## Settings

**Settings…** in the tray menu opens a window with every setting, including a recorder for hotkeys. Behind it is `config.json`, next to `TaskbarKit.exe`, which you can also edit by hand; the app picks up changes when you save the file. Each PC and each Windows account keeps its own copy. A setting left out of the file takes its default.

| Setting | Default | What it does |
|---|---|---|
| `panel.enabled` | `true` | Show the clock and weather on the taskbar |
| `panel.scale` | `1.0` | Size of the panel |
| `panel.showVolume` | `true` | Show the output device and its volume on the panel |
| `panel.showMeters` | `true` | Show processor and memory use on the panel |
| `panel.showNetwork` | `false` | Show network speed beside them, on every panel that has the meter. The Meter card shows it either way |
| `panel.showLauncher` | `true` | Show the launcher's button on the panel |
| `panel.leftParts` | all six | The parts that sit at the left end of the main taskbar while it is empty, as it is with the icons in the middle: any of `"launcher"`, `"meters"`, `"media"`, `"volume"`, `"clock"`, `"weather"`. Where it is short of room, the quieter words go first and then whole parts. Where the left end is taken they stay with the rest, beside the tray. `[]` keeps everything beside the tray |
| `launcher.enabled` | `true` | The launcher. See below |
| `launcher.showClaude` | `true` | Add shortcuts into the Claude app to the launcher, where that app is installed |
| `launcher.groups` | none | The launcher's groups. Easier to edit on the launcher itself or in the settings window |
| `panel.showMedia` | `true` | Show what's playing on the panel, with scroll to skip and middle-click to play or pause |
| `panel.showCards` | `true` | Open a card when the cursor rests on a part of the panel. Also in the tray menu |
| `panel.otherTaskbars` | `true` | Show a panel on the taskbars Windows puts on other monitors too |
| `sideBars.enabled` | `false` | Show a bar on each monitor that has no Windows taskbar. Also in the tray menu |
| `sideBars.monitors` | none | What each of the other monitors shows, on its taskbar or its bar. See below |
| `weather.location` | `""` | City, postal code or coordinates. Empty shows no weather |
| `weather.units` | `"fahrenheit"` | `"fahrenheit"` or `"celsius"`. A new install starts with the one your region uses |
| `swapDevices` | none | The devices to swap between, in order. Easiest to pick from the tray menu. Each can have an `"icon"` of `"headphones"` or `"speakers"`; without one it is guessed from the name, in English |
| `switchCommunicationsDevice` | `true` | Also move the communications device (calls) |
| `swapHotkeys` | `["Ctrl+Alt+F11", "Ctrl+F13", "Shift+F13", "Ctrl+Shift+F13"]` | Hotkeys that swap the output |
| `mixerHotkeys` | `["Ctrl+Alt+F12"]` | Hotkeys that open the volume mixer |
| `micMuteHotkeys` | `["Ctrl+Alt+F10", "Pause"]` | Hotkeys that mute and unmute the default microphone, and the default one for calls |
| `mixerClickModifiers` | `"Ctrl\|Shift"` | Modifiers that turn a middle-click on the taskbar into "open the mixer". `\|` means either one, `+` means both, `"none"` turns it off |
| `mixer` | `"classic"` | `"classic"` (per-app mixer window), `"flyout"` or `"settings"` |
| `anywhereKey` | `"Ctrl+Alt"` | One key, or two joined with `+` that must both be held. Held, it makes the wheel and middle button control the volume anywhere. It is ignored while a full-screen app, such as a game or a full-screen video, is in front, so the app stays out of the game's way. `"none"` turns it off. A plain Ctrl key here is read as `"Ctrl+Alt"`: Ctrl with the wheel is zoom in most apps |
| `middleClickMute` | `true` | Middle-click on empty taskbar space mutes |
| `appVolume` | `true` | Scrolling over the button of an app that's playing sound changes that app's volume |
| `middleClickClose` | `true` | Middle-clicking a running app's button closes its windows. On a pinned app that isn't running, middle-click still starts it |
| `wheel.enabled` | `true` | Scrolling over the taskbar changes the volume |
| `wheel.stepPercent` | `2` | Volume change per notch. With Windows' own volume popup it goes in steps of 2 |
| `wheel.mode` | `"native"` | `"native"` shows the Windows volume flyout; `"api"` shows TaskbarKit's own popup |
| `showSwapPopup` | `true` | Show a popup when the output changes |
| `cheatSheet` | `true` | Hold Alt over empty taskbar space for the cheat sheet |
| `keepAwake` | `false` | Keep the PC from sleeping and the screen from turning off. Also in the tray menu |
| `autoUpdate` | `true` | Install new releases automatically |

### Other monitors

What another monitor gets depends on whether Windows shows a taskbar there (**Settings > Personalization > Taskbar > Taskbar behaviors > Show my taskbar on all displays**).

**With a Windows taskbar**, the panel goes on it (`panel.otherTaskbars`). It only uses empty space: the left end of the taskbar when the icons are in the middle, and otherwise the gap between the buttons and the clock. As windows open and the buttons take up the room, the panel leaves parts out, starting with what's playing, and hides when nothing fits. It follows the buttons about half a second after a window opens, closes or moves to another monitor. The taskbar itself is Windows' own, so its buttons work as on the main one, including scrolling for an app's volume and middle-click to close.

**With no Windows taskbar**, TaskbarKit can put a bar of its own there (`sideBars.enabled`). A bar is a strip the height of the taskbar, on the same edge of the screen. Windows keeps other windows clear of it the way it does for the taskbar: maximised and snapped windows stop at it, and a full-screen app or video covers it. Turning bars on or off, or starting and closing TaskbarKit, moves the windows on those monitors by the bar's height. A bar has no app buttons.

The **Monitors** page of the settings window lists the monitors and what each one shows. In `config.json` a monitor is named by where it is from the main one: `"left"`, `"right"`, `"above"` or `"below"`, and `"left 2"` for a second one on the same side. `TaskbarKit.exe --monitors` lists the names on your PC. A monitor with no entry shows the clock, the weather, the volume and the launcher's button.

```json
"sideBars": {
  "enabled": true,
  "monitors": [
    { "monitor": "left", "showClock": true, "showWeather": true, "showVolume": false, "showMedia": false, "showMeters": false, "align": "right" },
    { "monitor": "right", "enabled": false }
  ]
}
```

| In a monitor's entry | Default | What it does |
|---|---|---|
| `monitor` | | Which monitor the entry is for |
| `enabled` | `true` | Show anything on this monitor |
| `showClock` | `true` | The time, day and date |
| `showWeather` | `true` | The weather icon, the temperature, what's coming, and the day's high and low |
| `showVolume` | `true` | The output device and its volume |
| `showMedia` | `false` | What's playing |
| `showMeters` | `false` | Processor and memory use |
| `showLauncher` | `true` | The launcher's button |
| `align` | `"auto"` | Where the parts sit: `"left"`, `"center"`, `"right"` or `"auto"`. On a bar, auto is the right. On a Windows taskbar, auto and `"left"` are the left end when that is free and otherwise beside the clock, `"right"` is beside the clock, and `"center"` is the middle of the widest gap |

A red microphone shows on every one of them while the microphone is muted. If there isn't room for everything picked, parts are left out, starting with what's playing.

### The launcher

A group is a name, an optional hotkey that starts all of it, and a list of items. An item is a name and a target: the full path of a program, shortcut, file or folder (`%NAMES%` of environment variables are filled in), an app from the Start menu as `shell:AppsFolder\` and its ID (the launcher's **Add** fills this in for you), or a link such as `https://…` or `steam://…`. `args` is passed to a program.

```json
"launcher": {
  "groups": [
    { "name": "Writing", "hotkey": "Ctrl+Alt+F9", "items": [
      { "name": "Notes", "target": "%USERPROFILE%\\Documents\\Notes" },
      { "name": "Editor", "target": "C:\\Program Files\\Editor\\editor.exe", "args": "--new-window" },
      { "name": "Reference", "target": "https://example.com/reference" }
    ] }
  ]
}
```

**Start all** leaves out the apps that are already running, and starts the rest a third of a second apart. An app counts as running when its program is, in your own Windows account, with or without a window. A link, a folder or a document is opened every time. A click on an item whose app has a window open goes to that window; **Start another** in its right-click menu starts a second one. An item with arguments is always started. **Close all** asks each of the group's windows to close, the way its own close button would, so an app with unsaved work can still ask; an app that only sits in the tray is left alone.

A `claude.ai` address added as a link is turned into one the Claude app answers to, so a chat or a project opens in the app. The Code sessions on the launcher are read from the records the Claude app keeps on this PC; that list has no published format, so it may come up empty after a Claude update, and the fixed shortcuts stay.

A launcher taller than the screen shows six icons across in place of four, and past that the wheel moves it.

The launcher's button needs the cards turned on (`panel.showCards`). With cards off, the groups are still in the tray menu and on their hotkeys.

## Command line

`TaskbarKit.exe` also takes one-shot commands, which is handy for macro keys: `--swap`, `--status`, `--list`, `--volume`, `--weather [place]`, `--media`, `--monitors`, `--launcher`, `--start-apps [text]`, `--version`, `--check-update`, `--update` and `--quit`.

## Uninstall

```powershell
& ([scriptblock]::Create((irm https://raw.githubusercontent.com/adam-sch/TaskbarKit/main/install.ps1))) -Uninstall
```

## Known limits

- **Start all** knows an app running as administrator only by its program's name, and doesn't see an app that keeps no window and was started through a shortcut it can't read.
- Scrolling and middle-clicking on the taskbar don't work while an app running as administrator has focus.
- Middle-click to close needs Windows in English: in other languages the click does what Windows does with it.
- With the taskbar icons at the left, or with very many of them on a small screen, the panel beside the tray can cover some app buttons. **Settings…** can turn parts of it off.
- The clock and weather panel only supports a taskbar at the top or bottom of the screen.
- Windows has one icon alignment for all its taskbars, so the icons can't be in the middle on one monitor and at the left on another.
- On another monitor's taskbar the panel finds the buttons by reading the taskbar after Windows reports a window opening or closing. For about half a second after that, a new button can sit under the panel.

## Building

Building needs the .NET 10 SDK.

- `publish.ps1` builds and installs into `TaskbarKit\dist`.
- `release.ps1` tags the version in `TaskbarKit.csproj` and pushes it. GitHub Actions then builds the release that installed copies update to.

Weather comes from [Open-Meteo](https://open-meteo.com/), which needs no key.

## License

MIT. See [LICENSE](LICENSE).
