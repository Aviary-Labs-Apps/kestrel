# Kestrel — Phased Future Features Plan

This roadmap expands Kestrel from a single-readout FPS counter into a modular, anti-cheat-safe performance overlay while preserving its MVVM/DI architecture, Fluent Design UI, and lightweight footprint.

> [!IMPORTANT]
> **Designed for Local AI Execution (Qwen4 / Qwen3.8)**
> Every task below is scoped to **1–3 files** with explicit inputs, outputs, and CLI verification commands so a local model can complete each task in a fresh context without hitting reconsideration loops or overflowing `num_ctx`.

---

## Architecture Overview

```mermaid
flowchart LR
    P1["Phase 1: Test Harness, Settings Hierarchy & Engine"] --> P2["Phase 2: Expanded FPS & Frame Telemetry"]
    P2 --> P3["Phase 3: Sectioned Overlay & Fluent UI"]
    P3 --> P4["Phase 4: CPU, GPU & Memory Providers"]
    P4 --> P5["Phase 5: Auto-Hide & Benchmarking"]
    P5 --> P6["Phase 6: Display Resilience & Presets"]
```

### Three-Level Appearance & Threshold Cascade
Settings resolve uniformly through one pure helper (`StyleResolver`) with no per-metric `if/else` sprawl:

```mermaid
flowchart TD
    G["Master Overlay Style (Control All Sections)"] -->|"Toggle ON"| R["Effective Metric Style"]
    G -->|"Toggle OFF"| S["Section Style: FPS / CPU / GPU / Memory"]
    S -->|"Section Toggle ON"| R
    S -->|"Section Toggle OFF"| M["Individual Metric Override (Bg, Text, Opacity, Thresholds)"]
    M --> R
```

---

## Local-AI Execution Protocol (Per Task)

When handing a task from this plan to Qwen4 or Qwen3.8:
1. **Start a fresh chat per task** (`P2.1`, `P2.2`, etc.) — do not carry failed debugging history across tasks.
2. **Pass only the task block + referenced files** in the prompt; remind it to follow [AGENTS.md](AGENTS.md).
3. **Require passing verification before moving on:** `dotnet test` (once Phase 1 adds `Kestrel.Tests`) + `dotnet build -c Release --no-restore`.
4. **Publish at the end of each phase** using the canonical command in [AGENTS.md](AGENTS.md):
   ```powershell
   dotnet publish -c Release -r win-x64 --self-contained false -o artifacts/publish
   ```

---

## Phase 1 — Test Foundation, Settings Schema & Polling Core

Establish automated tests and the extensible settings/telemetry contracts first so later UI and metric tasks never break existing persistence or polling.

### Task P1.1 — Add `Kestrel.Tests` xUnit Project
- **Goal:** Give local models fast, deterministic `dotnet test` verification for pure logic without launching WPF or elevated ETW sessions.
- **Files:** `[NEW] tests/Kestrel.Tests/Kestrel.Tests.csproj` (`net11.0-windows10.0.19041.0`), `[NEW] tests/Kestrel.Tests/FrameRateWindowTests.cs`, optionally `Kestrel.sln`.
- **Scope:** Port the synthetic `FrameRateWindow` lag/staleness/reset/duplicate checks into xUnit tests. Exclude `tests/**` or `artifacts/**` cleanly if needed in [Kestrel.csproj](Kestrel.csproj).
- **Verify:** `dotnet test tests/Kestrel.Tests/Kestrel.Tests.csproj` passes.

### Task P1.2 — Configurable Poll Interval & Provider Lifecycle Gating
- **Goal:** Allow `250 ms` / `500 ms` / `1000 ms` telemetry refresh rates and stop disabled providers so unused metrics consume zero CPU.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Services/TelemetryEngine.cs](Services/TelemetryEngine.cs), `[NEW] tests/Kestrel.Tests/TelemetryEngineTests.cs`.
- **Scope:**
  - Add `PollingIntervalMs` (`250`, `500`, `1000`, default `1000`) to `AppSettings`.
  - Allow `TelemetryEngine` to restart or reconfigure its `PeriodicTimer` when `PollingIntervalMs` changes, and keep a clean `TryGetCurrentValue` snapshot per provider ID.
  - Keep `FpsMetricProvider`'s `500 ms` debounce guard aligned when poll interval is `250 ms` (make minimum poll debounce `Math.Min(200, pollIntervalMs / 2)` or pass/configure it).
- **Verify:** Unit tests pass for interval changes and disabled-provider skipping.

### Task P1.3 — Hierarchical Appearance & Threshold Data Models + Migration
- **Goal:** Model the 3-level style cascade (Master → Section → Metric) and customizable color-coded thresholds with zero breaking changes to existing `%AppData%\Kestrel\settings.json` files.
- **Files:** `[NEW] Core/Models/MetricAppearanceModels.cs`, [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Services/SettingsService.cs](Services/SettingsService.cs), `[NEW] tests/Kestrel.Tests/SettingsMigrationTests.cs`.
- **Scope:**
  - Define immutable/clean records & classes:
    - `MetricSectionId` (`Fps`, `Cpu`, `Gpu`, `Memory`)
    - `MetricId` (stable string keys matching provider IDs, e.g., `fps.avg`, `fps.max`, `fps.low1`, `fps.low01`, `fps.frametime`, `cpu.load`, `cpu.temp`, `gpu.load`, `gpu.temp`, `mem.vram`, `mem.ram`)
    - `AppearanceStyle` (`FontColor`, `TextOpacity`, `BackgroundColor`, `BackgroundOpacity`, `ColorMode`, `Thresholds`)
    - `ThresholdRule` / `ColorThresholdConfig` (ordered breakpoints + hex colors, e.g., Low/Warn/Good or Normal/Warm/Hot depending on polarity `HigherIsBetter` vs `LowerIsBetter`)
    - `SectionAppearanceSettings` (`UseMasterStyle` bool, `OverrideChildMetrics` bool, `Style`, `Dictionary<string, MetricAppearanceConfig> Metrics`)
  - Add `ControlAllSectionsTogether` (bool, default `true`), `MasterAppearance` (`AppearanceStyle`), and `Sections` dictionary on `AppSettings`.
  - On load in `SettingsService`, if a legacy `settings.json` has no `Sections`, seed `MasterAppearance` and default section/metric definitions from the legacy `FontColor`/`BackgroundColor`/opacity properties automatically.
- **Verify:** Unit tests verify loading legacy JSON preserves existing colors/opacities and populates defaults cleanly.

### Task P1.4 — Pure `StyleResolver` & `ThresholdColorResolver` Helpers
- **Goal:** Centralize style inheritance and threshold evaluation into pure static/service helpers so ViewModels never duplicate resolution logic.
- **Files:** `[NEW] Services/MetricStyleResolver.cs`, `[NEW] tests/Kestrel.Tests/MetricStyleResolverTests.cs`.
- **Scope:**
  - `ResolveEffectiveStyle(AppSettings settings, MetricSectionId section, string metricId)` implements: Master toggle ON → `MasterAppearance`; Section toggle ON → Section `Style`; else Metric's own `Style`.
  - `ResolveEffectiveTextColor(AppearanceStyle style, double value, ThresholdDirection direction)` handles static hex color vs custom threshold breakpoints (e.g., `< 30` Red, `30–59` Yellow, `>= 60` Green for FPS; inverted polarity for Frame Time / Temps / Usage).
- **Verify:** Comprehensive unit tests for all 3 cascade levels and both threshold polarities.

---

## Phase 2 — Expanded FPS & Frame Telemetry (First Feature Focus)

Build on [FrameRateWindow](Metrics/FrameRateWindow.cs) and [FpsMetricProvider](Metrics/FpsMetricProvider.cs) without adding duplicate ETW sessions.

### Task P2.1 — Frame Statistics Computation (`Avg`, `Max`, `1% Low`, `0.1% Low`, `Frametime ms`)
- **Goal:** Compute full frame-time metrics from the existing QPC timestamp stream in one pass.
- **Files:** `[NEW] Core/Models/FrameTelemetrySnapshot.cs`, [Metrics/FrameRateWindow.cs](Metrics/FrameRateWindow.cs), `[NEW] tests/Kestrel.Tests/FrameRateWindowTests.cs`.
- **Scope:**
  - Return a `FrameTelemetrySnapshot` (`AverageFps`, `MaxFps`, `OnePercentLowFps`, `PointOnePercentLowFps`, `AverageFrameTimeMs`, `RecentFrameTimesMs` slice) from `FrameRateWindow`.
  - Compute **Session-Wide Max FPS**: track the highest valid 1 s window / smoothed peak FPS across the active target session, automatically resetting when the tracked process PID changes/exits and exposing a `ResetSessionMax()` method (wired to a reset button/hotkey). *Note: filtering sub-millisecond duplicate swapchain bursts (`dt < 0.2 ms`) avoids bogus `9999+ FPS` spikes.*
  - Compute **1% Low** and **0.1% Low** FPS via standard PresentMon-style percentile of frame times in a larger sample ring buffer (e.g., last 1,000–2,000 frame times or 10 s history so 0.1% low has meaningful sample depth!).
- **Verify:** Deterministic unit tests with synthetic frame-time distributions (steady 60 FPS, steady 240 FPS, 120 FPS with periodic 40 ms stutter spikes).

### Task P2.2 — Multi-Metric Exposure from Single ETW Session
- **Goal:** Expose `fps.avg`, `fps.max`, `fps.low1`, `fps.low01`, and `fps.frametime` through `IMetricProvider` backed by the single existing `FpsMetricProvider` ETW session.
- **Files:** `[NEW] Metrics/FrameTelemetryHub.cs` (or extend `FpsMetricProvider` + lightweight adapter providers in `Metrics/FrameDerivedMetricProviders.cs`), [App.xaml.cs](App.xaml.cs).
- **Scope:**
  - Keep **exactly one** `Kestrel-ETW-Session` ETW trace (`FpsMetricProvider` / `FrameTelemetryHub`) registered as a singleton; lightweight `IMetricProvider` wrappers (`MaxFpsMetricProvider`, `Low1FpsMetricProvider`, `Low01FpsMetricProvider`, `FrameTimeMetricProvider`) read from the latest snapshot without spawning extra threads or ETW sessions.
  - Only keep the ETW session active if at least one FPS-section metric is enabled.
- **Verify:** `dotnet build` and unit test with a mocked/driven snapshot provider verifying all 5 IDs update in one poll cycle.

### Task P2.3 — Smarter Process Targeting (Process Name Persistence, UWP & Non-DXGI Fallback)
- **Goal:** Make target tracking survive game restarts, handle Microsoft Store/Game Pass games, and cover OpenGL/legacy APIs safely.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Interop/Win32Native.cs](Interop/Win32Native.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs).
- **Scope:**
  - Store `ManualTargetProcessName` alongside `ManualTargetPid`; in `ResolveTargetPid()`, re-match by process name if the saved PID exits.
  - For UWP (`ApplicationFrameHost.exe`), enumerate child windows via `EnumChildWindows` in `Win32Native` to find the hosted `CoreWindow` PID (`Windows.UI.Core.CoreWindow`) so Auto mode tracks Store/Game Pass games.
  - Add an opt-in or fallback `DxgKrnl` (`802EC45A-1E99-4B83-9920-87C98277BA9D`) window dictionary used **only** when the active `targetPid` has zero DXGI events (`_dxgiWindows` empty/stale), avoiding double-counting DXGI games.
- **Verify:** Unit tests for process-name resolution fallback and non-DXGI fallback selection logic; `dotnet build` succeeds cleanly.

### Task P2.4 — Frame-Time Sparkline Data Buffer
- **Goal:** Prepare a zero-allocation fixed-size ring buffer of normalized frame times for the optional overlay sparkline.
- **Files:** `[NEW] Core/Models/FrameGraphSeries.cs`, [Metrics/FrameRateWindow.cs](Metrics/FrameRateWindow.cs), `[NEW] tests/Kestrel.Tests/FrameGraphSeriesTests.cs`.
- **Scope:** Store the last ~60–120 frame times (in ms) in a reusable ring buffer and generate normalized `(x, y)` coordinates or WPF `PointCollection` efficiently on update.
- **Verify:** Unit tests verify ring wraparound, empty state, and scale clamping (e.g., `0–50 ms` ceiling).

---

## Phase 3 — Modular Overlay & Sectioned Fluent Customization UI

Upgrade `OverlayWindow` and `MainWindow` cleanly **before** plugging in CPU/GPU/Memory providers so adding new metrics later requires minimal UI wiring.

### Task P3.1 — Data-Driven Overlay Metric & Section ViewModels
- **Goal:** Replace the single hardcoded `FpsText` property in `OverlayViewModel` with observable `OverlaySectionViewModel` and `OverlayMetricItemViewModel` collections.
- **Files:** `[NEW] ViewModels/OverlayMetricItemViewModel.cs`, `[NEW] ViewModels/OverlaySectionViewModel.cs`, [ViewModels/OverlayViewModel.cs](ViewModels/OverlayViewModel.cs), `[NEW] tests/Kestrel.Tests/OverlayViewModelTests.cs`.
- **Scope:**
  - Each `OverlayMetricItemViewModel` binds `Label`, `FormattedValue`, `Unit`, `IsVisible`, `FontColorBrush`, `BackgroundColorBrush`, `TextOpacityValue`, and `ShowSparkline`.
  - Updates marshal cleanly on the Dispatcher only for visible metrics whose value/color changed, avoiding unnecessary allocations or property churn at high FPS.
  - Uses `MetricStyleResolver` from Phase 1 so Master / Section / Metric overrides apply live.
- **Verify:** Unit tests confirm toggling `ControlAllSectionsTogether`, section toggles, and individual metric overrides updates `OverlayMetricItemViewModel` brushes/visibility immediately.

### Task P3.2 — Modular `OverlayWindow` Layout (Horizontal / Vertical + Sparkline)
- **Goal:** Render enabled sections/metrics with per-metric pill backgrounds, text colors, opacities, configurable layout orientation, and optional frametime sparkline.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Views/OverlayWindow.xaml](Views/OverlayWindow.xaml), [Views/OverlayWindow.xaml.cs](Views/OverlayWindow.xaml.cs).
- **Scope:**
  - Bind an `ItemsControl` to `OverlayViewModel.Sections` (each section renders enabled `Metrics` as styled `Border` + `TextBlock` pairs, supporting `Horizontal` and `Vertical` layout modes).
  - Add an optional lightweight `Polyline` / `Path` bound to the frametime sparkline points inside the FPS section.
  - Ensure `SizeChanged` continues calling `UpdatePosition()` without flicker and `OverlayWindow` stays strictly isolated from `MainWindow` Fluent theme switches.
- **Verify:** Build + headless STA WPF test asserting layout orientation switches, per-metric `Background`/`Foreground` isolation, and Light/Dark `MainWindow` theme independence.

### Task P3.3 — Reusable Fluent `StyleAppearanceEditor` Control
- **Goal:** Build one reusable Fluent Design `UserControl` for editing Background Color, Text Color, Background Opacity, Text Opacity, Dynamic Color toggle, and Custom Thresholds—avoiding duplicate XAML across 4 sections and 10+ metrics.
- **Files:** `[NEW] ViewModels/StyleEditorViewModel.cs`, `[NEW] Views/Controls/StyleAppearanceEditor.xaml`, `[NEW] Views/Controls/StyleAppearanceEditor.xaml.cs`.
- **Scope:**
  - Match existing `MainWindow.xaml` Fluent controls (`Button` with `{DynamicResource ControlStrokeColorDefaultBrush}` color swatch, `Slider` + `TextBox` opacity controls, `CheckBox` / `ui:ToggleSwitch`, and a compact threshold editor row for Low / Mid / High values & colors).
  - Supports Dark, Light, and System themes cleanly via `DynamicResource` brushes only.
- **Verify:** `dotnet build` cleanly + visual-tree test verifying Light/Dark switching on `StyleAppearanceEditor`.

### Task P3.4 — Sectioned Customization UI in `MainWindow` (FPS, CPU, GPU, VRAM + System RAM)
- **Goal:** Organize `MainWindow.xaml` into clean Fluent sections matching the user's exact customization hierarchy.
- **Files:** [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml).
- **Scope:**
  - Top-level **Master Appearance** card with a **"Control All Sections Together"** toggle (when ON, expands/activates the global `StyleAppearanceEditor` and dims/collapses per-section/metric style overrides).
  - Dedicated **Section Expanders** (`FPS`, `CPU`, `GPU`, `Memory (VRAM + RAM)`), each containing:
    - Enable/disable checkboxes for each metric in the section (including a **Reset Session Max** action in the FPS section)
    - A **"Control Entire Section Together"** toggle (active when Master toggle is OFF) with the section `StyleAppearanceEditor`
    - Expandable/collapsible per-metric rows with individual `StyleAppearanceEditor` controls when the section toggle is OFF.
  - Keep existing General, Position, OLED Pixel Shift, and Hotkey `Expander` cards on the existing scrollable `MainWindow` layout (collapsed by default for secondary cards so the page stays fast to scan).
- **Verify:** `dotnet build` + headless WPF test checking bindings, toggle enable/disable states, and Light/Dark theme consistency across all sections.

---

## Phase 4 — Hardware Metric Providers (CPU, GPU, VRAM + System RAM)

Implement one provider at a time behind [IMetricProvider](Core/Interfaces/IMetricProvider.cs) with zero kernel driver dependencies so anti-cheat compatibility remains intact.

### Task P4.1 — `CpuLoadMetricProvider` (`cpu.load`)
- **Goal:** Low-overhead system CPU utilization `%` using Win32 `GetSystemTimes`.
- **Files:** [Interop/Win32Native.cs](Interop/Win32Native.cs), `[NEW] Metrics/CpuLoadMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/CpuLoadMetricProviderTests.cs`.
- **Scope:** Compute `(total - idle) / total * 100` across poll deltas; handle first-sample warm-up (`0`) and integer wraparound safely.
- **Verify:** Unit test with synthetic kernel/user/idle deltas + `dotnet build`.

### Task P4.2 — `SystemRamMetricProvider` & `GpuVramMetricProvider` (`mem.ram`, `mem.vram`)
- **Goal:** Track System RAM and GPU Dedicated VRAM usage cleanly.
- **Files:** [Interop/Win32Native.cs](Interop/Win32Native.cs), `[NEW] Metrics/SystemRamMetricProvider.cs`, `[NEW] Metrics/GpuVramMetricProvider.cs`, [App.xaml.cs](App.xaml.cs).
- **Scope:**
  - **System RAM:** Win32 `GlobalMemoryStatusEx` (`ullTotalPhys`, `ullAvailPhys`) → report used GB and/or `%`.
  - **GPU VRAM:** Prefer `IDXGIAdapter3::QueryVideoMemoryInfo` (via lightweight COM vtable interop or Windows PDH `\GPU Adapter Memory(*)\Dedicated Usage` fallback) — zero kernel drivers, works across NVIDIA/AMD/Intel.
- **Verify:** `dotnet build` + unit test for formatting/conversion math and graceful fallback (`0`) when adapter info is unavailable.

### Task P4.3 — `GpuLoadMetricProvider` (`gpu.load`)
- **Goal:** Track GPU 3D engine utilization `%` using native Windows telemetry.
- **Files:** `[NEW] Metrics/GpuLoadMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/GpuLoadMetricProviderTests.cs`.
- **Scope:** Use Windows `PDH` (`PdhOpenQuery` / `PdhAddEnglishCounter("\GPU Engine(*engtype_3D)\Utilization Percentage")` or `D3DKMTQueryStatistics` per adapter) in a background-safe poll with `IDisposable` cleanup. Handle multi-GPU/zero-instance gracefully.
- **Verify:** `dotnet build` + unit test for counter aggregation and disposal.

### Task P4.4 — GPU Temperature (`gpu.temp`) & Opt-In CPU Temperature (`cpu.temp`)
- **Goal:** Add GPU temperature safely via user-mode vendor APIs, and make CPU temperature strictly optional with an explicit anti-cheat warning unless a safe driverless source works on the system.
- **Files:** `[NEW] Metrics/GpuTempMetricProvider.cs`, `[NEW] Metrics/CpuTempMetricProvider.cs`, [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), [App.xaml.cs](App.xaml.cs).
- **Scope:**
  - **GPU Temperature (`gpu.temp`):** Load vendor user-mode DLLs dynamically if present (`nvml.dll` for NVIDIA via `nvmlDeviceGetTemperature`; ADL / Intel IGCL if available) and disable cleanly if unavailable—preserving anti-cheat safety.
  - **CPU Temperature (`cpu.temp`):** Disabled by default (`EnableCpuTemperatureSensor = false`). First check driverless OS sources (`MSAcpi_ThermalZoneTemperature` if exposed and plausible on the host hardware); if any optional kernel-level sensor backend is offered as a fallback, gate it behind an explicit opt-in toggle inside the CPU `Expander` with a prominent warning banner noting that kernel sensor drivers can be flagged or blocked by kernel anti-cheats.
- **Verify:** Graceful behavior when vendor DLLs or thermal sensors are absent (`IsSupported == false` / returns `0` without exceptions), and verify CPU sensor stays unloaded unless explicitly opted in.

---

## Phase 5 — Smart Overlay Ergonomics & Benchmarking

### Task P5.1 — Game Auto-Hide & Exclusion List
- **Goal:** Automatically hide the FPS overlay on the desktop or non-game apps (Explorer, browsers, Kestrel itself) when `AutoHideWhenIdle` is enabled.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/OverlayViewModel.cs](ViewModels/OverlayViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml).
- **Scope:**
  - Expose `HasActiveTargetFrames` (whether the current foreground target has recent DXGI/DxgKrnl frames and isn't in a default exclusion list like `explorer`, `kestrel`, browsers).
  - Respect manual global hotkey toggle (`Ctrl+Shift+F`) as master override.
- **Verify:** Unit tests for exclusion matching + visibility state transitions.

### Task P5.2 — Hotkey Benchmark Capture (CSV Frame-Time Log + Summary)
- **Goal:** Let users start/stop a timed frame-time capture via global hotkey and export a clean CSV + summary (`Avg`, `Max`, `1% Low`, `0.1% Low`).
- **Files:** `[NEW] Services/BenchmarkService.cs`, [Services/HotkeyService.cs](Services/HotkeyService.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs).
- **Scope:** Support multiple hotkey IDs in `HotkeyService`; stream frame deltas on capture stop to `%AppData%\Kestrel\Benchmarks\...csv` off the UI thread.
- **Verify:** Unit tests for CSV output formatting and summary percentiles.

---

## Phase 6 — Display Resilience & Presets

### Task P6.1 — Display Hotplug & DPI Change Handling
- **Goal:** Keep overlay positioning accurate if monitors are plugged/unplugged or Windows scaling changes at runtime.
- **Files:** [Views/OverlayWindow.xaml.cs](Views/OverlayWindow.xaml.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs).
- **Scope:** Handle `WM_DPICHANGED` (`0x02E0`) in `OverlayWindow.WndProc` and subscribe to `Microsoft.Win32.SystemEvents.DisplaySettingsChanged` (unsubscribing on dispose/close!) to refresh monitor list and call `UpdatePosition()`.
- **Verify:** `dotnet build` cleanly + verify event unsubscribe on `OnClosed` / `Dispose`.

### Task P6.2 — Overlay Presets & Settings Import/Export
- **Goal:** Provide one-click presets (*Steam Minimal*, *Esports FPS + Lows*, *Full Hardware HUD*) plus JSON export/import.
- **Files:** [Services/SettingsService.cs](Services/SettingsService.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), `[NEW] tests/Kestrel.Tests/PresetTests.cs`.
- **Verify:** Unit tests verify preset application preserves monitor/hotkey preferences or cleanly resets appearance sections as intended.
