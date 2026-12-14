**English** | [Русский](README.ru.md)

<div align="center">

# RabbitRDP

**Every remote monitor — in its own window.**

An RDP client for Windows and Linux: one session, but not a single "TV" — independent
windows for each remote screen. Drag them across any monitors, go fullscreen one at a
time, and work as if those monitors were local displays.

There is one client over the shared core and native engine: the cross-platform Avalonia
client (`RabbitRDP`), which runs on Windows, X11 and Wayland.

[![License](https://img.shields.io/badge/license-AGPL--3.0--or--later-46E36B)](LICENSE)
[![Platform](https://img.shields.io/badge/platform-Windows%20%7C%20Linux-0078D6)](#quick-start)
[![.NET](https://img.shields.io/badge/.NET-8.0-512BD4)](#quick-start)
[![Release](https://img.shields.io/github/v/release/marikuns/rabbitRDP?color=46E36B&label=release)](https://github.com/marikuns/rabbitRDP/releases)

</div>

<img src="docs/screenshots/hero.png" alt="RabbitRDP: two remote monitors in two independent windows">

## Features

| | |
|---|---|
| 🖥 **A window per monitor** | One RDP session, a separate window for every remote screen. Its own title bar with drag, ⛶ and ✕, edge resizing, F11 — fullscreen just that window. |
| 🧩 **Monitor layout** | Mirrors the local monitors by default; or assemble it with the mouse on a canvas — edges snap magnetically, the preview updates live. Dock/undock and "Apply" update the remote topology without reconnecting when the server supports it. |
| ⚡ **GFX and H.264** | AVC444/AVC420/progressive, frame ack, 60 FPS. Quality profiles `LAN` / `Internet` / `Weak link` / `Custom`. |
| 🖱 **Real input** | Mouse and keyboard are remapped into shared desktop coordinates: dragging between windows, Win, Alt+Tab, remote cursors with hotspot and DPI. |
| 🔐 **Passwords under lock** | AES-256-GCM with a master password that is never stored on disk. License keys are verified offline. |
| 🎁 **Free without limits** | All monitors, all profiles and clean video — no key, no network. Pro/VIP are optional donations. |
| 🔄 **Auto-reconnect (Pro/VIP)** | After an unexpected disconnect the client retries automatically for 30 seconds by default, keeping the local monitor windows. The window and switch are in global settings. |

## Screenshots

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/connections.png" alt="Connection manager"><br><sub><b>Connection manager:</b> saved machines, the last one marked as active</sub></td>
    <td width="50%"><img src="docs/screenshots/settings-monitors.png" alt="Monitor layout"><br><sub><b>Monitor layout:</b> canvas with a preview and numeric fields</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/monitor-1.png" alt="Remote monitor window 2560×1440"><br><sub><b>2560×1440 monitor:</b> green marker border, state in the title bar</sub></td>
    <td width="50%"><img src="docs/screenshots/monitor-2.png" alt="Remote monitor window 1920×1080"><br><sub><b>1920×1080 monitor:</b> second window, fully independent</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/settings-display.png" alt="Display"><br><sub><b>Display:</b> fit, border and watermark — applied live</sub></td>
    <td width="50%"><img src="docs/screenshots/settings-network.png" alt="Network and quality"><br><sub><b>Network and quality:</b> presets, GFX mode, traffic reduction</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/machine-edit.png" alt="Machine settings"><br><sub><b>Machine settings:</b> address, credentials, master password</sub></td>
    <td width="50%"><img src="docs/screenshots/license.png" alt="License"><br><sub><b>License:</b> Free mode, Pro/VIP key, project support</sub></td>
  </tr>
</table>

## Quick start

**Windows**

1. Download the latest `RabbitRDP-<version>-win-x64.zip` from
   [Releases](https://github.com/marikuns/rabbitRDP/releases) and unpack it into any folder.
2. Run `RabbitRDP.exe` — the connection manager opens.
   Use "Add machine…", enter the server address and credentials, then "Connect".

**Linux**

1. Download `RabbitRDP-<version>-linux-x64.tar.gz` or
   `RabbitRDP-<version>-x86_64.AppImage` from Releases.
2. For the archive run `./rabbitrdp` (the launcher sets `LD_LIBRARY_PATH` for the bundled
   shim and its libraries); for the AppImage make it executable and run it directly.

Both packages are self-contained: no separate .NET runtime installation is required.

### Platform notes

- **Windows** — full feature set, including the global keyboard hook for Win/Alt+Tab.
- **Linux/X11** — the same feature set; Win and Alt+Tab are grabbed only while a monitor
  window is focused.
- **Linux/Wayland** — the base session, rendering, input and monitor windows work. A
  Wayland client cannot place windows at absolute coordinates or capture global keys, so
  the compositor decides the window position and Win/Alt+Tab stay local. Use the keyboard
  button on the in-window control bar to send `Win`, `Alt+Tab`, `Ctrl+Esc` or
  `Ctrl+Alt+Del` to the remote session instead. Sound uses the PulseAudio backend when
  available.

### Desktop shortcut

Linux (installs a menu entry and a desktop icon):

```bash
tools/install-shortcut.sh ~/rabbitrdp-run
# remove: tools/install-shortcut.sh --remove
```

Windows (Start Menu + Desktop):

```powershell
powershell -File tools\install-shortcut.ps1 -AppDir .\dist\RabbitRDP-0.25.0
# remove: -Remove
```

Settings live in `config.json` in the per-user application-data directory:
`%APPDATA%\rabbitRDP\config.json` on Windows and
`~/.config/rabbitRDP/config.json` on Linux. A legacy portable `config.json` from the
program folder is migrated on first launch; `config.example.json` is copied there when
no config exists yet. Profiles can be moved together with this file.

### Automatic updates

Pro and VIP keys get an update badge in the connection manager. The client checks the
latest stable GitHub release at startup and once a day; Free stays fully offline. The
badge shows **Update** when a newer version exists. Clicking it downloads the matching
package (Windows zip, Linux tar.gz or AppImage), verifies its GitHub SHA-256 digest and
offers to restart. If the restart is postponed, the prepared update is installed on the
next normal exit. `config.json` and the license store are never touched. The global
settings have an **Check for updates automatically (Pro/VIP)** switch.

### Automatic reconnect (Pro/VIP)

If an established RDP session drops unexpectedly, Pro and VIP clients retry the
connection for 30 seconds by default without recreating the local monitor windows.
The monitor overlay shows the attempt number, a countdown and a **Cancel** button.
Terminal server reasons (logoff, take-over by another user, idle timeout, access
denied, server error) and initial connection failures are not retried. In global
settings, Pro/VIP can disable auto-reconnect or change the window (5–300 seconds).
Free keeps the manual **Reconnect** button.

### Interface language

The client chooses its UI language automatically: Russian on systems with a Russian
interface language, English everywhere else. It can be changed in "Global settings" and
is saved as `language` in `config.json` (an empty value means "system"; the change applies
immediately, without restarting). Language files are plain JSON in the `locales` folder
next to the exe; a new language can be added by dropping another `<code>.json` there.
If the folder is missing or contains no valid files, the app falls back to the built-in
English dictionary. See [`RabbitRDP/locales/en.json`](RabbitRDP/locales/en.json) for the
format. The Avalonia client currently ships with the Russian interface; localization
will follow after the feature-parity pass.

## How it works

- The native part (`native/`) is a thin C shim over the embedded RDP engine (software GDI).
  The engine provides the protocol, decoding and compositing of the whole virtual desktop
  (combined monitors) into a single BGRA framebuffer.
- `RabbitRDP.Core` holds the configuration, quality profiles, vault and the shared
  framebuffer. The Avalonia client (`RabbitRDP/`) creates one window per remote
  monitor and draws only "its own" slice of the framebuffer in each. Input
  (mouse/keyboard) is remapped back into shared desktop coordinates.
- The client declares the remote monitor layout itself (client → server). By default it
  mirrors the local monitors, or is set explicitly in `config.json`.
- Frames are rendered through `WriteableBitmap`: scaling is done by the GPU, not by GDI+
  on the CPU every frame.

## Controls

| Action | How |
|---|---|
| Control bar | `Ctrl+F10` or hover the top edge of a window |
| Fullscreen one window | `F11`, `Ctrl+F11` or ⛶ in the title bar |
| Fullscreen all windows | Control bar → ⛶ |
| Minimize the current window | `Ctrl+F12` |
| Window switcher (Avalonia) | `Ctrl+F9` |
| Debug window (frame preview) | `Ctrl+Shift+F12` |
| Desktop snapshot (into the preview) | `F9` → `logs\frame-*.png` |
| `Ctrl+Alt+Del` into the session | `Ctrl+Alt+End` |
| Win, Alt+Tab and system shortcuts | Sent to the session while a monitor window is active (Windows/X11) |
| Win, Alt+Tab on Wayland | Control bar → keyboard button → choose the combination |
| Close the local window | `Alt+F4` or ✕ |
| Reconnect | Control bar → ↻ (soft reconnect, the layout is preserved) |
| Always on top | 📌 on the control bar, remembered per window |

The panel, fullscreen, minimize and debug-preview hotkeys can be changed in
Global settings → Hotkeys; they work while a monitor window is active.

Holding the minimize hotkey no longer opens a panel: short press minimizes the active window.
In the Avalonia client `Ctrl+F9` (configurable) opens a switcher with all RabbitRDP monitor
windows, centered on the screen under the cursor. Each row shows a live preview of the monitor
frame up to 300 px wide. Selecting a window restores it with its previous fullscreen state. In that client the minimize and switcher hotkeys are intercepted
system-wide on Windows and X11; on Wayland they work only while a monitor window is active.
Hotkeys accept any supported key (function keys, letters, digits, navigation, NumPad or OEM
keys), but always require at least one modifier: Ctrl, Alt, Shift or Win.

## Configuration

<details>
<summary><b>config.json: profile fields</b></summary>

`config.json` is a list of machines with their own settings plus the last selected one.
On startup the machine from `lastConnection` (or the first in the list) is connected
automatically when auto-connect is enabled; otherwise the connection manager opens.

```json
{
  "lastConnection": "My server",
  "debugPreview": false,
  "connections": [
    {
      "name": "My server",
      "host": "192.168.1.10",
      "port": 3389,
      "username": "user",
      "password": "",
      "domain": "",
      "logLevel": "info",
      "monitorsMode": "auto",
      "fitMode": "contain",
      "audio": true,
      "microphone": false,
      "clipboard": true,
      "udp": false,
      "gfx": true,
      "frameAck": 2,
      "borderOverlay": false,
      "borderColor": "#FF3B30",
      "borderThickness": 3,
      "watermarkText": ""
    }
  ]
}
```

`autoConnectLast`, `debugPreview`, `language`, `controlBarButtons` and `hotkeys` are
application-wide settings, not profile fields; they are changed in "Global settings".
`language` is the UI language code (`"en"`, `"ru"`); an empty value means automatic:
Russian on Russian systems, English everywhere else.
`controlBarButtons` is an ordered list of control bar buttons:

```json
"controlBarButtons": [
  { "id": "connections", "visible": true },
  { "id": "settings", "visible": true },
  { "id": "fullscreen", "visible": true },
  { "id": "minimize", "visible": true },
  { "id": "alwaysOnTop", "visible": true },
  { "id": "panelAlwaysVisible", "visible": true },
  { "id": "fit", "visible": true },
  { "id": "sizeToWindow", "visible": true },
  { "id": "reconnect", "visible": true },
  { "id": "disconnect", "visible": true }
]
```

`minimize` and `disconnect` are always visible — only their order is configurable;
missing known `id`s are appended automatically. `panelAlwaysVisible` toggles a per-monitor
mode that keeps the control bar expanded instead of auto-hiding; the state is stored in
`windowLayouts[].panelAlwaysVisible`.

`hotkeys` maps an action to a key combination (letters/digits need Ctrl, Alt or Win):

```json
"hotkeys": {
  "toggleControlBar": "Ctrl+F10",
  "toggleFullscreen": "Ctrl+F11",
  "minimizeWindow": "Ctrl+F12",
  "toggleDebugPreview": "Ctrl+Shift+F12"
}
```

The old "flat" config (fields at the top level) is automatically converted into a single
profile named `user@host` — nothing is lost.

- `monitorsMode: "auto"` — the remote desktop layout mirrors the local monitors;
  `"custom"` — an arbitrary layout from `customMonitors` (windows are sliced by these rectangles):

```json
"monitorsMode": "custom",
"customMonitors": [
  { "x": 0, "y": 0, "width": 1920, "height": 1080, "primary": true },
  { "x": 1920, "y": 0, "width": 2560, "height": 1440 }
]
```

- `fitMode` — `contain` (fit with aspect ratio, default) or `stretch`.
- `audio` — sound from the server (rdpsnd, winmm/waveOut backend).
- `microphone` — send the microphone to the server (audin; servers often block it by policy).
- `clipboard` — clipboard.
- `udp` — RDP-UDP multitransport (experimental, may cause stalls on some links).
- `frameAck` — GFX frame pacing (`0` disables waiting for acknowledgements).
- `gfx` — GFX pipeline with H.264/AVC444.
- `borderOverlay` / `borderColor` / `borderThickness` / `watermarkText` — a visual marker
  "this is RDP": a thin border over the image and (optionally) a text badge in the corner.
  Applied live, without reconnecting.

Changing `audio`/credentials or server-side quality settings requires a reconnect —
the settings window does it itself when you press "Apply". Monitor layout changes are
applied live when the server supports display control ([MS-RDPEDISP]); otherwise
"Apply" falls back to a full reconnect.

</details>

<details>
<summary><b>Build from source</b></summary>

Requirements: .NET 8 SDK, MSVC Build Tools (C++), git, CMake + Ninja, StrawberryPerl (for OpenSSL).

The RDP engine, OpenSSL 3.5.4 and zlib sources are not stored in git: fetch them into
`native/third_party` following `native/third_party/README.md`. The build writes only to
`native/out` — that directory is in `.gitignore`. FFmpeg is a third-party binary
distribution downloaded by a separate script.

```powershell
# 0. RDP engine/OpenSSL/zlib sources -> native\third_party
#    one-off; commands are in native\third_party\README.md

# 0.1 FFmpeg shared (for H.264/AVC444) -> native\third_party\ffmpeg
#     pinned version + SHA-256 check; re-running downloads nothing
powershell -File native\fetch-ffmpeg.ps1

# 1. zlib + OpenSSL (no-asm)  -> native\out\deps\
powershell -File native\deps.ps1

# 2. RDP engine + ffmpeg  -> native\out\deps\freerdp\
powershell -File native\freerdp2.ps1

# 3. native shim       -> native\out\build\x64\Release\*.dll
powershell -File native\build.ps1

# 4. native runtime package (local NuGet feed: artifacts/packages)
powershell -File tools\pack-native.ps1 -SkipNative

# 5. application
dotnet build RabbitRDP\RabbitRDP.csproj -c Release
# output: RabbitRDP\bin\Release\net8.0\RabbitRDP.exe
```

Native libraries are delivered as the `RabbitRDP.Native` NuGet package and copied
to `runtimes\<rid>\native` in the build output, so the apps run directly after
`dotnet build` without manual DLL copying.

On Linux the shim is built by CMake against the distribution's FreeRDP 3 packages:

```bash
sudo apt-get install -y cmake ninja-build pkg-config \
    freerdp3-dev libwinpr3-dev \
    libavcodec-dev libavutil-dev libswresample-dev libswscale-dev \
    libpulse-dev libasound2-dev libcups2-dev libpcsclite-dev libusb-1.0-0-dev
bash native/build.sh
tools/pack-native.sh --skip-native --version "$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props)"
dotnet publish RabbitRDP/RabbitRDP.csproj \
    -c Release -r linux-x64 --self-contained true -o publish/linux
```

Release builds:

```powershell
# Windows: both clients in one self-contained zip
powershell -File tools\build-release.ps1
# or with an explicit version:
powershell -File tools\build-release.ps1 -Version 0.2.0
```

```bash
# Linux: tar.gz with the shim and its non-system libraries
tools/build-release-linux.sh
# additionally build an AppImage (downloads appimagetool if needed)
tools/build-release-linux.sh --appimage
```

The Windows script builds the native shim and both clients, publishes a self-contained
`win-x64` build to `dist\RabbitRDP-<version>\` and packs the files **at the root** of
`dist\RabbitRDP-<version>-win-x64.zip`. The Linux script produces
`dist\RabbitRDP-<version>-linux-x64.tar.gz` (and optionally an `.AppImage`). Both take
the version from `Directory.Build.props` (`<Version>`). `-SkipNative` /
`--skip-native` reuse an already built shim.

</details>

<details>
<summary><b>Logging and common errors</b></summary>

Every run writes a log to `logs\superrdp-YYYYMMDD-HHMMSS.log` next to the exe: connection
parameters, states (`connecting`/`connected`/`disconnected`/`error`), all RDP engine
messages (TLS, NLA, authorization errors), framebuffer size and `desktop resize`,
window actions.

The level is set per profile: `trace`, `debug`, `info` (default), `warn`, `error`.

Typical entries on a failed sign-in:

```
[10:07:43.951] [ERROR] [RDP] - [nla_recv_pdu]: ERRCONNECT_LOGON_FAILURE [0x00020014]
[10:07:43.951] [ERROR] RDP connect failed, error=0x00020014
```

`0x00020014` — wrong username/password; `0x00020005` — the host does not resolve;
`0x0002000D` — TCP timeout.

</details>

<details>
<summary><b>Diagnostics: mstsc stuck on "Please wait"</b></summary>

If, after a RabbitRDP session, the stock `mstsc` cannot connect and hangs on
"Please wait" forever (including when connecting concurrently), the cause is usually
on the Windows server side. The `Application` log shows Winlogon Event 6003:

> The processing of a critical notification event failed because the winlogon
> notification subscriber `<TrustedInstaller>` is unavailable.

This means the Windows Modules Installer service (`TrustedInstaller`) is not responding
to Winlogon, and sign-in/reconnect waits for it. GFX, composition and layout settings in
RabbitRDP do not affect this — the diagnostic matrix confirmed it.

What to do on the server (as an administrator):

1. Run `tools/check-rdp-logon-hang.ps1` — the script shows Winlogon events
   6000/6003/6005/6006, the `TrustedInstaller` state, `quser` sessions and recommendations.
   By default it only reads; `-RestartTrustedInstaller` tries to restart the service.
2. Restart the service:
   `Stop-Service TrustedInstaller -Force` → if needed
   `taskkill /IM TrustedInstaller.exe /F` → `Start-Service TrustedInstaller`.
3. Check for pending Windows updates and reboot the server if required.
4. If needed, run `DISM /Online /Cleanup-Image /RestoreHealth` and
   `sfc /scannow`.
5. If that does not help — disable WDDM for RDP (GPO "Use WDDM graphics display driver
   for Remote Desktop Connections = Disabled") and reboot the server.

After RabbitRDP is closed, the session must stay in the `Disc` state (`quser`):
then `mstsc` reconnects to it instead of creating a new one.

</details>

<details>
<summary><b>Limitations</b></summary>

- Audio, credentials and server-side quality settings (color, GFX, effects) change
  only on reconnect (protocol); the settings window does it itself.
  Monitor layout, FPS and scaling quality are applied live.
- Live monitor topology needs a server that supports display control
  ([MS-RDPEDISP], Windows 8+); otherwise the client reconnects automatically.
- One session instance per process.
- The remote desktop receives the monitor layout from the config (the server adjusts the
  session resolution to the declared virtual monitors).
- Volume is controlled by the system mixer (the client slider is not exposed by the
  rdpsnd backend).

</details>

## License and tiers

RabbitRDP is distributed under **GNU AGPLv3-or-later** (`LICENSE`). The sources of the
client, native layer, licensing libraries, server and tests are open; branding and the
website are under a separate proprietary license. Third parties and the source offer:
`THIRD_PARTY_LICENSES.md`, `SOURCE.md`.

Tiers are voluntary donations, not DRM:

- **Free** — the full client with no key, no network and no limits: all monitors,
  all quality profiles and clean video.
- **Pro** — a signed `RBRDP-…` key: Pro badge, accent theme and window border.
  Suggested price 500 ₽ (200–1000 ₽), equivalents $6 / €5.
- **VIP** — a signed key with a VIP badge, early builds and priority support.
  Suggested price 1500 ₽ (from 1000 ₽), equivalents $17 / €15.

A Pro/VIP key is verified offline with a built-in ECDSA P-256 public key, is not tied to
a computer, and cannot be activated or renewed. Free never contacts the license server.
The key is stored in `%LOCALAPPDATA%\RabbitRDP\license.bin` through the current user's
DPAPI and never lands in `config.json` or logs.

The **"License…"** item in the tray menu shows the Free/Pro/VIP mode, accepts a key and
contains purchase links. The window does not open automatically on startup.

The license server is a separate project in `server/` (see `server/README.md`): it only
issues signed keys after payment or from the admin panel. There are no activations,
seats, HWID, trial or CRL.

## For developers

```
RabbitRDP/  client (RabbitRDP.exe): monitor windows, settings, tray
RabbitRDP.Core/      configuration, quality profiles, vault, shared framebuffer
RabbitRDP.Native/    native runtime NuGet packaging
native/           C shim over the RDP engine + third_party (fetched, not in git)
Licensing/        RabbitRDP.Licensing and RabbitRDP.Licensing.Core
server/           license server
tests/            client, licensing and server tests
tools/            SmokeTest, build and diagnostics scripts
```

Checking without the UI:

```powershell
# console smoke test: connect and watch states/frames
dotnet build tools\SmokeTest\SmokeTest.csproj -c Release
tools\SmokeTest\bin\Release\net8.0\SmokeTest.exe <host> 3389 <user> <password> 20
```

It prints `[state] 1/2/3` (connecting/connected/error), `[size] WxH` and `[frame] ...`.

## Acknowledgements

The project uses an embedded RDP engine, [OpenSSL](https://www.openssl.org/),
[zlib](https://zlib.net/) and [FFmpeg](https://ffmpeg.org/); licenses and terms are in
`THIRD_PARTY_LICENSES.md`.
