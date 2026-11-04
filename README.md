# Eyelull

A small Windows tray app that warms and dims your screen and reminds you to rest your eyes.

![The Eyelull quick panel](docs/quick-panel.png)

## Download

**[Download Eyelull.exe](https://github.com/truelearnerarjun/Eyelull/releases/latest/download/Eyelull.exe)** and double-click it. There's nothing to install.

Windows may show a SmartScreen warning because the app isn't code-signed. Choose **More info**, then **Run anyway**.

## Using it

Run `Eyelull.exe` and the settings window opens. Closing it leaves Eyelull running in the system tray
(check the ^ overflow arrow). Left-click the icon for the quick panel, or right-click it for the menu.
Opening the exe again brings settings back.
Quit any other screen filter first, because two filters will fight over the display colours.

## Features

- Colour temperature (1900K to 6500K) and brightness (10% to 100%)
- Presets: Daylight, Office, Reading, Evening, Late night
- Day and night schedule with a gradual fade
- Break reminders with a full-screen countdown on every monitor, plus snooze, skip and a strict mode
- Breaks wait for fullscreen apps, and idle or locked time counts as rest
- Focus mode: dims everything except the active window
- Magnifier: a click-through lens that follows your cursor
- Quick panel with sliders, presets and switches
- Dark and light themes
- Optional start with Windows

## Shortcuts

| Keys | Action |
| --- | --- |
| Ctrl+Alt+PageUp / PageDown | Brighter / dimmer |
| Ctrl+Alt+Home / End | Cooler / warmer |
| Ctrl+Alt+Q | Quick panel |
| Ctrl+Alt+F | Focus mode |
| Ctrl+Alt+Z | Magnifier |
| Ctrl+Alt+Up / Down, Plus / Minus, or hold Ctrl+Alt and scroll | Zoom the magnifier while it is on |
| Ctrl+Alt+P | Pause everything, or end a break early |
| Ctrl+Alt+B | Take a break now |

Using a brightness or temperature shortcut turns the schedule off.

## Command line

| Option | Effect |
| --- | --- |
| `--tray` | Starts without opening settings (used by start with Windows) |
| `--quit` | Closes the running copy and restores the display |
| `--reset` | Sets the display colours back to neutral, for example after a crash |
| `--selftest <file>` | Runs the checks and writes the results to a file |
| `--render <folder>` | Saves images of the windows to an existing folder |
| `--write-icon <file>` | Writes the app icon as an .ico file |

## Building

Run `build.cmd`. It uses the C# compiler included with Windows, so nothing needs installing.
The exe icon comes from `assets\eyelull.ico`. Delete that file and rebuild if you change the artwork in `Art.Draw`.

Settings are stored in `%APPDATA%\Eyelull\settings.ini`.

## Requirements

Windows 10 or 11. The .NET Framework it needs is included with Windows.

## License

MIT. See [LICENSE](LICENSE).
