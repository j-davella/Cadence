# Cadence

Hands-free SolidWorks. Say **"solid" + a command** and Cadence fires the shortcut instantly.

- 100% offline — uses the speech engine built into Windows. No installs, no internet, no account.
- Uses **your** SolidWorks keymap (Shift+A extrude, Shift+S cut, F line, C circle, D dimension, T trim…).
  Tools that have no shortcut key are triggered directly by their SolidWorks command ID.
- Small always-on-top overlay that never steals focus from SolidWorks, plus a tray icon.
- Commands only fire while SolidWorks is the active window (except "any program" commands like `desk left`).

## Install

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1            # Start Menu shortcut, launches it
powershell -ExecutionPolicy Bypass -File install.ps1 -Desktop   # also a desktop shortcut
```

Installs to `%LOCALAPPDATA%\Programs\Cadence`. No admin needed. `uninstall.ps1` removes it.
Want it running at login? Tray icon → right-click → **Start with Windows**.

## Using it

| Say | Does |
| --- | --- |
| `solid extrude` | Extruded Boss (Shift+A) |
| `solid extrude cut` / `solid cut` | Extruded Cut (Shift+S) |
| `solid sketch`, `solid line`, `solid circle`, `solid dimension`, `solid trim` | sketch tools |
| `solid escape` / `solid okay` | Esc / Enter |
| `solid value two point five` | types `2.5` and presses Enter (dimension boxes) |
| `solid type one point two five` | types `1.25` (no Enter) |
| `solid hold control` … `solid release` | holds Ctrl for multi-select |
| `solid sleep` / `solid wake up` | pause / resume listening |
| `desk left` / `desk right` | switch virtual desktop (Ctrl+Win+←/→), works in any program |

The full list is in `commands.txt` (~220 phrases: features, sheet metal, weldments, sketch,
relations, assembly, drawing, views).

**Overlay:** click = on/off, drag = move, right-click = menu.
**Tray icon:** click = on/off, double-click = show overlay, right-click = menu.
Green flash = done. Yellow = heard but not sure / SolidWorks not in front. Grey dot = off. Red dot = no mic.

## Customising

Right-click → **Edit commands…** (your copy lives in `%APPDATA%\Cadence\commands.txt`), save, then **Reload commands**.

```
phrase, another phrase | shift+a        # key combo
revolve                | cmd:32818      # SolidWorks command ID (no key needed)
double escape          | esc esc        # several keys in a row
* desk left            | ctrl+win+left  # leading * = any program, "solid" optional
!prefix solid                           # the wake word
!threshold 0.55                         # raise if it fires on random talk, lower if it misses you
```

Command IDs come from SolidWorks' own `lang\english\sldresu.dll`. `tools\dump_keys.py` re-reads your
current SolidWorks keymap from the registry; `tools\dump_strings.py` dumps every command name + ID.

## Tips

- Accuracy comes from the mic. A headset beats a webcam mic. Pick the mic in Windows Sound settings
  (Cadence uses the Windows default recording device).
- Windows "Speech Recognition → Train your computer" (Control Panel) improves accuracy for your voice.
- Phrases are matched against a fixed list, so short and distinct beats long. Avoid adding phrases that
  sound alike.
- Log of everything heard: right-click → **Open log** (`%APPDATA%\Cadence\cadence.log`).

## Build

`build.bat` — uses the C# compiler that ships with Windows (.NET Framework 4). No SDK needed.
`Cadence.exe --test` speaks every phrase through Windows text-to-speech and checks it's recognised
(writes `selftest.txt`).
