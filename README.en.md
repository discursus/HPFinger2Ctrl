# FingerCtrl

<p align="center">
  <img src="docs/icon.png" width="96" alt="FingerCtrl">
  <img src="docs/icon-paused.png" width="96" alt="FingerCtrl — paused">
</p>

<p align="center">
  <b>Touch the fingerprint sensor → press Right Ctrl.</b><br>
  Windows 10/11 x64 · no administrator rights · no external dependencies · MIT license
</p>

[Русский](README.md) | **English**

FingerCtrl is a small Windows tray app that turns a touch on your laptop's fingerprint sensor into a
**Right Ctrl** key press — whether the fingerprint matches an enrolled one or not.

Developed and verified on an **HP ENVY x360 Convertible 15-ee0xxx** (HP Envy 15-ee0000ur):
Windows 10 Pro 19045 x64, **ELAN WBF Fingerprint Sensor** (`USB\VID_04F3&PID_0C4C`).

## The problem

HP ENVY x360 laptops (and some other models) have no Right Ctrl key: the fingerprint sensor button
takes its place. Owners have raised this question in the HP community more than once:

- ["There is no right side Ctrl key on my Envy x360 laptop"](https://h30434.www3.hp.com/t5/Notebook-Hardware-and-Upgrade-Questions/THere-is-no-right-side-ctrl-key-on-key-on-my-Envy-x360/td-p/7905280) — HP Support Community, thread 7905280;
- ["Right ctrl key"](https://h30434.www3.hp.com/t5/Sprout-by-HP/Right-ctrl-key/td-p/8110852) — "Why does the HP Envy x360 with fingerprint not have a right Ctrl key? This makes my life harder", thread 8110852;
- ["Change fingerprint-button to right-ctrl-button"](https://h30434.www3.hp.com/t5/Notebook-Software-and-How-To-Questions/Change-fingerprint-button-to-right-ctrl-button/td-p/8515647) — "Is there some possibility to change the right fingerprint reader to the ctrl-key it replaced?", thread 8515647;
- ["Missing Right CTRL key!"](https://h30434.www3.hp.com/t5/Notebook-Software-and-How-To-Questions/Missing-Right-CTRL-key/td-p/8643226/page/2) — the same problem on an HP Dragonfly G3: fingerprint sensor instead of Right Ctrl, thread 8643226;
- ["HP Envy: use fingerprint scanner as Ctrl key"](https://www.reddit.com/r/Hewlett_Packard/comments/pef8rv/hp_envy_use_fingerprint_scanner_as_ctrl_key/) — Reddit, r/Hewlett_Packard;
- ["Is the right CTRL key needed for programming? The new HP Envy does not have it…"](https://www.quora.com/Is-the-right-CTRL-key-needed-for-programming-The-new-HP-Envy-does-not-have-it-and-I-wonder-how-useful-it-is-especially-in-VMs-Or-is-there-any-alternative) — Quora discussion on the need for Right Ctrl and possible alternatives.

FingerCtrl solves the problem in software: no keyboard soldering and no driver changes — a touch on
the sensor simply becomes a Right Ctrl key press.

## Features

- Sensor touch → **Right Ctrl** (`VK_RCONTROL`, `0xA3`, scan code `0x1D`, extended) via `SendInput`.
- Reacts to **any touch** on the sensor, including an unregistered finger.
- Three modes: short tap (`tap`), hold-after-touch (`sticky`), toggle (`toggle`).
- Press-test window: click the tray icon to see a Right Ctrl indicator, touch counters and sliders
  for sensitivity (debounce) and press release time.
- Tray icon with a Russian-language menu (the UI is in Russian), pause, autostart on sign-in.
- Automatically pauses the sensor monitor when the session is locked or the PC goes to sleep,
  and resumes after unlock / wake.
- A single `FingerCtrl.exe` (~1.1 MB), no installer required, no external dependencies.
- No administrator rights, no network access.

## Will it work on my laptop?

FingerCtrl relies on the standard Windows Biometric Framework, so it may work on any laptop whose
fingerprint sensor is used by Windows Hello. It has been tested on HP ENVY x360 15-ee0xxx only;
other models (Synaptics, Goodix, etc.) have not been tested.

Quick 30-second check:

```cmd
FingerCtrl.exe --probe 30
```

Touch the sensor a few times while the command is running. If lines like `КАСАНИЕ #1: unit=3 reject=0`
appear, the sensor emits the required events and FingerCtrl will most likely work. If nothing appears,
please open an issue using the "Sensor compatibility" template (in Russian) with the `--probe` output
and your laptop model.

## Installation

### Release build (recommended)

1. Download `FingerCtrl-win-x64.zip` from the [Releases](../../releases) page (or the standalone `FingerCtrl.exe`).
2. Extract the archive and run `install.cmd`.

The script copies the app to `%LOCALAPPDATA%\Programs\FingerCtrl\FingerCtrl.exe`, enables autostart
on sign-in (`HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, value `FingerCtrl`) and starts it.
A FingerCtrl icon appears in the notification area.

You can also skip installation and just run `FingerCtrl.exe`; autostart can be toggled from the
tray menu.

Uninstall:

```cmd
uninstall.cmd          :: remove the program, keep settings and log
uninstall.cmd --purge  :: remove everything, including settings and log
```

### From source

```cmd
build.cmd      :: Release x64 build → dist\FingerCtrl.exe
install.cmd    :: install and enable autostart
```

## Modes

WinBio reports only the **moment of touch** and never reports finger release (one touch, including
a long hold, produces exactly one event). That is why the app has three modes:

| Mode | What a touch does | Setting |
|---|---|---|
| **Short tap** (`tap`, default) | A quick Right Ctrl tap: keydown → keyup after `tap_hold_ms`. | `tap_hold_ms = 40` |
| **Hold after touch** (`sticky`) | Presses Right Ctrl and releases it `sticky_ms` after the last touch. Another touch extends the hold. Handy for Ctrl+click, Ctrl+scroll, Ctrl+drag. | `sticky_ms = 1000` (menu: 300 ms … 5 s) |
| **Toggle** (`toggle`) | First touch presses Right Ctrl, second touch releases it. Safety auto-release after `toggle_timeout_ms` so Ctrl never gets stuck. | `toggle_timeout_ms = 15000` |

Also: debounce `debounce_ms = 60` ms (touches closer than 60 ms are ignored). In the test window it
is controlled by the **Sensitivity** slider: `100 %` means `0 ms` debounce (no delay), `0 %` means
`500 ms` (repeat touches within half a second are ignored). The second slider, **«Время отключения
нажатия»** (press release time), sets the auto-release time for the current mode: `tap_hold_ms`
(`10…1000 ms`) for tap, `sticky_ms` (`50 ms…60 s`) for hold-after-touch, and `toggle_timeout_ms`
(`1…300 s`) for toggle. When the mode changes, the slider switches to that mode's value. On pause,
lock, sleep, settings change and exit the app always force-releases Ctrl.

## Press-test window

Left-click the FingerCtrl tray icon (or choose **«Проверка нажатия…»** in the menu) to open a small
window:

![Press-test window](docs/test-window.png)

- The large indicator turns green whenever Right Ctrl is pressed; a short `40 ms` tap stays visible
  for about half a second. An amber "!" means the touch was filtered out by debounce.
- "Accepted" / "Filtered" counters, the last event and the measured press duration.
- **Sensitivity** slider (`100 %` … `0 %` ↔ debounce `0` … `500 ms`): the higher it is, the sooner
  repeat touches are treated as new presses. Changes apply immediately and are saved to `config.ini`
  (`debounce_ms`).
- **Press release time** slider («Время отключения нажатия»): how long to hold Right Ctrl — `10…1000 ms`
  for tap (`tap_hold_ms`), `50 ms…60 s` for hold-after-touch (`sticky_ms`), `1…300 s` for toggle
  (safety auto-release, `toggle_timeout_ms`). Changes apply immediately and are saved to `config.ini`;
  the label and range follow the active mode.
- Buttons **Pause / Resume**, **Test Ctrl** (send Right Ctrl down+up), **Reset** counters and **Close**;
  an "Open log" link.
- **Always on top** checkbox (enabled by default), handy when the window sits over the target app.

## Tray controls (UI is in Russian)

- **Left-click** — open (or bring to front) the press-test window.
- **Right-click** — menu:
  - status line (listening / paused / screen locked / sensor unavailable);
  - **Проверка нажатия…** (press-test window);
  - **Режим работы** (mode): tap / hold after touch / toggle;
  - **Удержание Ctrl** (hold duration): 300 ms, 500 ms, 1 s, 1.5 s, 2 s, 3 s, 5 s (sticky mode);
  - **Пауза** (pause);
  - **Запускать при входе в Windows** (autostart);
  - **Проверить правую Ctrl** (send Right Ctrl down+up and report the result);
  - **Открыть журнал** (open log), **Папка настроек и журнала** (open data folder);
  - **О программе** (about), **Выход** (exit).
- Icon: colored — active; grey with an amber pause badge — paused or sensor unavailable.
- The first touch after launch shows a "FingerCtrl работает" balloon tip.

## Command line

| Command | Description |
|---|---|
| `FingerCtrl.exe` | start in the tray |
| `FingerCtrl.exe --minimized` | start in the tray silently (used by autostart) |
| `FingerCtrl.exe --probe [sec]` | listen to the sensor for the given time (default 30 s) and print touch events without injecting keys |
| `FingerCtrl.exe --selftest` | self-test: mode logic + real Right Ctrl injection verified by a low-level keyboard hook |
| `FingerCtrl.exe --selftest --logic` | mode logic only, no injection/hook (used in CI) |
| `FingerCtrl.exe --exit` | stop the running instance |
| `FingerCtrl.exe --version` | print version |
| `FingerCtrl.exe --help` | help |

## How it works

1. `winbio.dll` (Windows Biometric Framework): the app opens a system-pool session
   (`WINBIO_POOL_SYSTEM`) and registers an event monitor for **`WINBIO_EVENT_FP_UNCLAIMED`**.
2. This event fires on every sensor touch that is not claimed by another client (such as Windows
   Hello) and does **not** depend on whether the fingerprint matches. `RejectDetail` (poor quality,
   etc.) is ignored — any touch triggers the action.
3. The app injects Right Ctrl via `SendInput`: `VK_RCONTROL` (`0xA3`), scan code `0x1D`,
   `KEYEVENTF_EXTENDEDKEY` — the actual right Ctrl key, not the left one.
4. On a WinBio error the monitor reopens the session automatically.

## Files and settings

| Item | Location |
|---|---|
| Settings (INI, editable manually) | `%LOCALAPPDATA%\FingerCtrl\config.ini` |
| Log (1 MB rotation → `fingerctrl.log.1`) | `%LOCALAPPDATA%\FingerCtrl\fingerctrl.log` |
| Installed app (after `install.cmd`) | `%LOCALAPPDATA%\Programs\FingerCtrl\FingerCtrl.exe` |
| Autostart | `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` → `FingerCtrl` |

Example `config.ini`:

```ini
mode=tap
tap_hold_ms=40
sticky_ms=1000
toggle_timeout_ms=15000
debounce_ms=60
paused=0
notify_first_touch=1
```

Settings are loaded at startup; changes made from the tray menu and the test window sliders are saved
immediately. After editing `config.ini` manually, restart the app (`FingerCtrl.exe --exit`, then start
it again).

## Limitations and notes

- **No finger-release event.** A true "hold Ctrl while the finger is on the sensor" mode is impossible
  through WinBio; use `tap`, `sticky` or `toggle`. Real release detection would require raw access to
  the sensor protocol (e.g. USB capture) and is left for future work.
- **Administrator rights.** `SendInput` from a normal process does not work in a window running as
  administrator (UIPI). If the target app runs elevated, run FingerCtrl elevated too. The manifest is
  intentionally `asInvoker` so autostart never triggers UAC.
- **Windows Hello / lock screen / UAC.** While the sensor is claimed by the system, no `UNCLAIMED`
  events arrive; the app does not interfere with authentication. On lock/sleep the monitor is stopped
  and resumed after unlock/wake.
- **Secure sensors.** The verified ELAN sensor (`SENSOR|SCP_V1`, subtype `touch`) denies raw capture
  (`WINBIO_FLAG_RAW`) to a non-elevated process (`E_ACCESSDENIED`).
- **WBF sensors only.** Behaviour depends on the driver and firmware; swipe sensors and exotic
  adapters have not been tested.
- **Single instance.** Starting it twice does not create a second icon; `--exit` shuts it down cleanly.
- **Windows 11** has not been tested personally (the app uses the same WinBio and .NET Framework 4.8
  as on Windows 10).

## Privacy and security

- **No network access**, no telemetry, no administrator rights required.
- FingerCtrl **never reads, stores or transmits fingerprints**: WinBio is used only for the touch
  notification (`WINBIO_EVENT_FP_UNCLAIMED`); templates and samples are never requested.
- The local log contains only the touch time, unit id, `RejectDetail` and app actions; log and
  settings live in `%LOCALAPPDATA%\FingerCtrl`.
- The app does not replace or modify drivers, system files or Windows Hello settings.

## Verified

- HP ENVY x360 15-ee0xxx, ELAN WBF Fingerprint Sensor (`USB\VID_04F3&PID_0C4C`), Windows 10 Pro 19045 x64.
- 3 touches → 3 `WINBIO_EVENT_FP_UNCLAIMED` events (`unit=3`, `reject=0`); a ~3 s hold produced a
  single event — no release event exists.
- `FingerCtrl.exe --selftest`: **13/13 PASS**, including the low-level keyboard hook seeing
  `down: vk=0xA3, scan=0x1D, flags=0x11 (EXT|INJ)`, `up: vk=0xA3, scan=0x1D, flags=0x91 (EXT|INJ|UP)`,
  `extra=0x46435054`. Logic-only part (`--selftest --logic`): **11/11 PASS**.
- Press-test window: indicator, counters, sensitivity slider (100…0 % ↔ 0…500 ms) and press release
  time slider (for all three modes) with saving `debounce_ms`, `tap_hold_ms`, `sticky_ms` and
  `toggle_timeout_ms` to `config.ini`.
- End-to-end test "finger on sensor → tray app → KeySpy": three touches produced three
  `RCONTROL DOWN` (INJ, EXT) / `RCONTROL UP` pairs with auto-release.

## Building from source

Requirements: Windows x64, .NET SDK 5.0 or newer (verified with 5.0.104) and .NET Framework 4.8
Reference Assemblies (included with Visual Studio / Build Tools, or install the .NET Framework 4.8
Developer Pack). No external NuGet dependencies.

```cmd
build.cmd
dist\FingerCtrl.exe --selftest
```

Or `dotnet build FingerCtrl.sln -c Release -p:Platform=x64`. Target platform is `net48`, x64:
the `INPUT` and `WINBIO_UNIT_SCHEMA` layouts assume x64.

## Project layout

```
FingerCtrl/
├─ .github/workflows/ci.yml  build, logic self-test, release on v* tags
├─ build.cmd                 Release x64 build → dist\FingerCtrl.exe
├─ install.cmd / uninstall.cmd
├─ CHANGELOG.md / CONTRIBUTING.md / LICENSE / README.md
├─ docs/                     README icons
├─ src\FingerCtrl\           application sources (.NET Framework 4.8, C# 9, WinForms)
├─ probe\                    research WinBio probe (see probe\README.md)
└─ tools\                    KeySpy, icon generator, dev helper scripts
```

## Contributing and feedback

- Tested on another laptop, or no touches arrive? Please open an issue using the "Sensor
  compatibility" template — it helps other owners.
- Found a bug or want to improve something? See [CONTRIBUTING.md](CONTRIBUTING.md) (in Russian).
- Version history: [CHANGELOG.md](CHANGELOG.md).

## Roadmap ideas

- Finger-release detection (via USB capture / sensor protocol analysis) for a true "hold while
  touching" mode.
- Configurable target key or macro instead of Right Ctrl, per-app profiles.
- A full settings window (mode, all durations, pause hotkey) — the test window currently exposes the
  press indicator, sensitivity and press release time.
- Testing and adaptation for other sensors (Synaptics, Goodix, etc.).

## License

[MIT](LICENSE) © FingerCtrl contributors.

Not affiliated with HP, ELAN Microelectronics or Microsoft. Device and software names are trademarks
of their respective owners.
