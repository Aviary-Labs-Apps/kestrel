# Kestrel

A lightweight, native Windows 11 FPS counter and gaming overlay built with C#, .NET 11, WPF-UI, and Event Tracing for Windows (ETW).

Kestrel captures real-time frame presentation telemetry at the OS level with minimal CPU and GPU overhead, rendering a customizable, click-through HUD over windowed and borderless fullscreen games without DLL injection.

---

## Features

### Telemetry & Capture
- **OS-Level Frame Tracking:** Reads `Microsoft-Windows-DXGI` Present events via ETW (with per-poll buffer flushing) at a `1000ms` polling interval and computes FPS the same way Intel PresentMon does — QPC-timestamped presents aggregated in a sliding ~1 second window, reported as `1000 / average frame time` (Steam-counter-style integer display).
- **Automatic & Manual Targeting:** Tracks the active foreground window automatically or locks onto a specific running application selected from a dropdown.
- **Extensible Metric Pipeline:** Built around an `IMetricProvider` contract so additional telemetry (frametime, 1% lows, CPU/GPU load, memory, temperatures) can plug into the polling engine cleanly.
- **Benchmark Capture:** Start/stop a frame-time benchmark capture via a global hotkey (or the settings toggle) and export a CSV (`FrameIndex,FrameTimeMs,InstantFps`) plus a summary (`Avg`, `Max`, `1% Low`, `0.1% Low`) to `%AppData%\Kestrel\Benchmarks\`.

### Overlay Customization
- **Multi-Monitor Support:** Select any connected display as the host monitor for the HUD.
- **Flexible Positioning:** Snap to 6 preset anchors (**Top Left**, **Top Center**, **Top Right**, **Bottom Left**, **Bottom Center**, **Bottom Right**) or unlock the overlay to drag it anywhere on screen. Press `Escape` while unlocked to lock and save the custom coordinates immediately.
- **Typography & Layout:** Adjust padding (`0–32 px`), font size (`12–48 pt`), font weight (`Light`, `Regular`, `SemiBold`, `Bold`), and whether to show or hide the `FPS` label. Each metric also shows its specific label (e.g., `Max FPS`, `1% Low`, `Frame Time`) before its value; the per-metric `Show Label` toggle in MainWindow controls this.
- **Static & Dynamic Color Modes:** Use a custom static font color (default `#FFFFFF`) or enable dynamic FPS thresholds (`< 30 FPS` Red, `30–59 FPS` Yellow, `>= 60 FPS` Green).
- **Independent Opacity Controls:** Adjust text opacity (`10%–100%`) and background opacity (`0%–100%`, supporting a fully transparent background) separately via sliders or numeric inputs.

### OLED Burn-In Protection & Controls
- **Pixel Shift:** Periodically offsets the overlay text within a bounded perimeter grid to prevent static burn-in on OLED displays, with configurable shift distance (default `3 px`) and interval (default `2 min`).
- **Global Hotkey:** System-wide visibility toggle (default `Ctrl + Shift + F`, customizable) using Win32 `RegisterHotKey`.

### System Integration
- **Fluent Design Settings UI:** Native Windows 11 Mica backdrop and collapsible section layout defaulting to Dark mode, with Light and System theme options for the settings window (leaving overlay colors independent).
- **System Tray & Close Behavior:** Configure closing the customization window to either minimize to the system tray or exit the application.
- **Elevated Auto-Startup:** Registers a highest-privilege Windows Task Scheduler entry (`ONLOGON`) when launch-at-startup is enabled so elevated ETW capture starts cleanly at login.
- **One-Click Reset:** Restore all visual, hotkey, and behavior preferences to factory defaults at any time.

### Bug Reporting & Feature Suggestions
- **In-App Feedback:** Use the "Report a Bug or Suggest a Feature" clickable text at the bottom of MainWindow to open a modal feedback dialog. Submissions are posted to a Cloudflare Worker relay (`relay/worker.js`) holding a repo-scoped GitHub App secret — no GitHub credentials are embedded in the app — with an automatic pre-filled `issues/new` browser URL fallback when the relay URL isn't configured or is temporarily unavailable. See [`relay/README.md`](relay/README.md) for Cloudflare dashboard setup steps.

---

## Anti-Cheat Compatibility

Kestrel does not inject DLLs into game processes, hook DirectX/Vulkan graphics pipelines, read process memory (`OpenProcess`), or install low-level input hooks (`SetWindowsHookEx`). Frame counts are observed passively through standard Windows ETW providers—the same OS telemetry mechanism used by Intel PresentMon and NVIDIA FrameView. Kestrel's FPS algorithm (QPC sliding window, `1000 / average frame time`, integer display) follows the publicly documented PresentMon approach that Steam-style counters approximate.

> **Note on Fullscreen Modes:** Kestrel renders as an external click-through desktop window (`WS_EX_TRANSPARENT | WS_EX_TOPMOST`). It displays over **Windowed** and **Borderless Fullscreen** games (including DirectX 12 and Vulkan games using Windows Flip Model). Games running in legacy **Exclusive Fullscreen** bypass desktop overlays; ETW will continue logging FPS in the background, but the HUD will only be visible in Windowed or Borderless mode.

---

## Project Architecture

Kestrel follows MVVM and SOLID principles using `CommunityToolkit.Mvvm` and `Microsoft.Extensions.DependencyInjection`:

```text
Kestrel/
├── Assets/
│   └── appicon.ico                  # Multi-resolution application and tray icon
├── Core/
│   ├── Interfaces/
│   │   └── IMetricProvider.cs       # Extensible telemetry provider abstraction
│   └── Models/
│       ├── AppSettings.cs           # Strongly-typed user configuration & defaults
│       └── MonitorInfo.cs           # Display enumeration & process selector DTOs
├── Interop/
│   └── Win32Native.cs               # P/Invoke declarations (Window styles, Hotkeys, Foreground PID, QPC)
├── Metrics/
│   ├── FpsMetricProvider.cs         # Real-time ETW DXGI Present frame counter (PresentMon-style)
│   └── FrameRateWindow.cs           # QPC sliding-window FPS estimator (1000 / avg frame time)
├── Services/
│   ├── TelemetryEngine.cs           # 1000ms PeriodicTimer background polling loop
│   ├── SettingsService.cs           # JSON persistence (%AppData%\Kestrel\settings.json)
│   ├── StartupService.cs            # Task Scheduler management for elevated startup
│   └── HotkeyService.cs             # HwndSource global hotkey listener
├── ViewModels/
│   ├── MainViewModel.cs             # Settings UI state and commands
│   └── OverlayViewModel.cs          # Live HUD bindings, dynamic color, and pixel-shift state
├── Views/
│   ├── MainWindow.xaml(.cs)         # Fluent Design configuration window
│   └── OverlayWindow.xaml(.cs)      # Borderless click-through HUD window
├── App.xaml(.cs)                    # DI container, theme setup, and tray icon lifecycle
└── app.manifest                     # Requests requireAdministrator for ETW access
```

---

## Prerequisites

- **OS:** Windows 11 (or Windows 10 version 19041 / build 19041 or later)
- **SDK:** [.NET 11 SDK](https://dotnet.microsoft.com/) (`net11.0-windows10.0.19041.0`)
- **Privileges:** Administrator rights (required by Windows to open real-time DXGI/kernel ETW sessions)

---

## Building from Source

### 1. Clone and Build
```powershell
git clone https://github.com/danieledwardharrington/kestrel.git
cd kestrel
dotnet restore
dotnet build -c Release
```

For local testing builds (framework-dependent, matching `AGENTS.md`):

```powershell
dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish
```

### 2. Publish a Standalone Single-File Executable
Because `Microsoft.Diagnostics.Tracing.TraceEvent` bundles native libraries, include native extraction flags when publishing a self-contained binary:

```powershell
dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true
```

The standalone executable will be generated at:
```text
bin\Release\net11.0-windows10.0.19041.0\win-x64\publish\Kestrel.exe
```

### 3. Build a Windows Installer (Optional)
Package Kestrel into a Windows installer (`Output\Kestrel-Setup-<version>-win-x64.exe`) using [Inno Setup](https://jrsoftware.org/isinfo.php) and the included [`Kestrel.iss`](Kestrel.iss) script:

```powershell
dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -o artifacts/publish
& "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DMyAppVersion=1.0.0 /DMyAppNumericVersion=1.0.0.0 .\Kestrel.iss
```

The installer offers an unchecked option to create a desktop shortcut. If you choose to launch Kestrel from the setup completion page, it runs with administrator privileges.

To build and publish an installer to GitHub Releases automatically via [`.github/workflows/release.yml`](.github/workflows/release.yml), push a version tag:

```powershell
git tag v1.0.0
git push origin v1.0.0
```

Tags with a prerelease suffix (e.g., `v0.1.0-beta.1`) are automatically marked as prereleases. You can also trigger the workflow manually from the **Actions** tab (`workflow_dispatch`) to build and download the installer artifact without publishing a release.

---

## Default Controls & Configuration Paths

| Item | Default / Location |
| :--- | :--- |
| **Toggle Overlay Hotkey** | `Ctrl + Shift + F` |
| **Exit Overlay Drag Mode** | `Escape` (locks position and saves coordinates) |
| **Configuration File** | `%AppData%\Kestrel\settings.json` |
| **Startup Scheduled Task** | `Kestrel` (created in Windows Task Scheduler when enabled) |

---

## Roadmap

Planned features are organized in phases to keep Kestrel lightweight and anti-cheat-safe as capabilities grow:

1. **Test Foundation, Polling & Settings Schema**
   - Automated `Kestrel.Tests` (xUnit) suite covering window math, settings migration, and style resolution
   - Configurable polling interval (`250 ms` / `500 ms` / `1000 ms`) with zero-CPU gating when metrics are disabled
   - Hierarchical appearance and color-threshold settings with seamless migration from legacy `settings.json`

2. **Expanded FPS & Frame Telemetry**
   - **Session-Wide Max FPS** (auto-reset on target change plus manual reset), **1% Low**, **0.1% Low**, and **Frametime (`ms`)** derived from the single existing ETW session
   - Optional compact frame-time sparkline graph
   - Persistent manual target matching by process name, UWP / Microsoft Store (`ApplicationFrameHost.exe`) child-window resolution, and non-DXGI (`DxgKrnl`) fallback

3. **Modular Overlay & Sectioned Fluent Customization**
   - Data-driven overlay supporting horizontal and vertical layouts
   - Collapsible Fluent `Expander` sections for **FPS**, **CPU**, **GPU**, and **Memory (VRAM + System RAM)**
   - Three-tier customization cascade: a **Master** toggle (*control all sections together*), per-section toggles (*control entire section together*), and per-metric overrides for background color, text color, opacities, and custom color-coded thresholds

4. **Hardware Metric Providers (`CPU`, `GPU`, `VRAM + System RAM`)**
   - **CPU Load (`%`)**, **System RAM**, **Dedicated GPU VRAM**, and **GPU 3D Utilization (`%`)** via driverless native Windows APIs
   - **GPU Temperature** via user-mode vendor APIs (`nvml.dll`, ADL, IGCL)
   - **CPU Temperature (Opt-In):** Checks driverless OS sources first; any kernel-driver-backed temperature option stays disabled by default with an explicit anti-cheat warning

5. **Smart Ergonomics & Benchmarking**
   - Optional auto-hide when idle on the desktop or over non-game windows
   - Hotkey-triggered CSV frame-time benchmark capture with session summary (`Avg`, `Max`, `1% Low`, `0.1% Low`)

6. **Display Resilience & Presets**
   - Runtime display hotplug and `WM_DPICHANGED` overlay repositioning
   - One-click HUD presets and settings import/export

---

## AI Disclosure

Portions of Kestrel's codebase and documentation were drafted with the assistance of AI coding tools and reviewed by the project maintainer.

---

## License

Distributed under the MIT License. See [LICENSE](LICENSE) for details, and [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) for third-party dependency notices.
