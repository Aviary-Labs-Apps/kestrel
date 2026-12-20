# Kestrel — Phased Future Features Plan

This roadmap expands Kestrel from a single-readout FPS counter into a modular, anti-cheat-safe performance overlay while preserving its MVVM/DI architecture, Fluent Design UI, and lightweight footprint.

> [!IMPORTANT]
> **Designed for Local Agentic Execution (Claude Code + Flint 1.1)**
> Every task below is scoped to **1–4 files** with explicit inputs, codebase constraints, and CLI verification commands, and has a matching standalone prompt file in [`prompts/`](prompts/). Using Claude Code backed locally by Flint 1.1 gives the model file-reading, search, edit, and `dotnet` execution tools—while tight scoping and one-task-per-session keep Flint 1.1 fast, accurate, and well within local context limits.

---

## Architecture Overview

```mermaid
flowchart LR
    P1["Phase 1: Test Harness, Settings Hierarchy & Engine"] --> P2["Phase 2: Expanded FPS & Frame Telemetry"]
    P2 --> P3["Phase 3: Sectioned Overlay & Fluent UI"]
    P3 --> P4["Phase 4: CPU, GPU & Memory Providers"]
    P4 --> P5["Phase 5: Auto-Hide & Benchmarking"]
    P5 --> P6["Phase 6: Display Resilience & Presets"]
    P6 --> P7["Phase 7: Tabbed UI, Layout & Bug Reporting"]
```

### Phase Status

| Phase | Scope | Status |
| :--- | :--- | :--- |
| **Phase 1** | Test Foundation, Settings Schema & Polling Core | Implemented — Undergoing Testing |
| **Phase 2** | Expanded FPS & Frame Telemetry | Implemented — Undergoing Testing |
| **Phase 3** | Modular Overlay & Sectioned Fluent Customization UI | Implemented — Undergoing Testing |
| **Phase 4** | Hardware Metric Providers (CPU, GPU, VRAM + System RAM) | Implemented — Undergoing Testing |
| **Phase 5** | Smart Overlay Ergonomics & Benchmarking | Implemented — Undergoing Testing |
| **Phase 6** | Display Resilience & Presets | Implemented — Undergoing Testing |
| **Phase 7** | UI Refactor, Overlay Layout & In-App Bug Reporting | In Progress |

### Three-Level Appearance & Threshold Cascade
Settings resolve uniformly through one pure helper (`MetricStyleResolver`) with no per-metric `if/else` sprawl:

```mermaid
flowchart TD
    G["Master Overlay Style (Control All Sections)"] -->|"Toggle ON"| R["Effective Metric Style"]
    G -->|"Toggle OFF"| S["Section Style: FPS / CPU / GPU / Memory"]
    S -->|"Section Toggle ON"| R
    S -->|"Section Toggle OFF"| M["Individual Metric Override (Bg, Text, Opacity, Thresholds)"]
    M --> R
```

---

## Local Agentic Execution Protocol (Claude Code + Flint 1.1)

When handing a task from this plan to **Claude Code** running **Flint 1.1** locally:
1. **Start a fresh Claude Code session per task** (`claude` or `/clear`) so Flint 1.1 starts with a clean context window and never carries stale debugging loops across tasks.
2. **Pass the task's markdown prompt file** (e.g., `prompts/P1.1-kestrel-tests.md` or `@prompts/P1.1-kestrel-tests.md`). Each prompt already points to [AGENTS.md](AGENTS.md), lists exact target files, and embeds Kestrel invariants.
3. **Verify incrementally:** Have Claude Code read only the listed files, implement the minimal change, and immediately run `dotnet test` (once `P1.1` creates `Kestrel.Tests`) + `dotnet build -c Release --no-restore`. Follow the `AGENTS.md` rule: stop after **two failed build/test attempts** rather than looping.
4. **Record completion in the task's prompt file:** Before finishing the session, the agent must update that task's markdown file under `prompts/` (`Status: Completed` + `## Completion Notes` with files modified, verification commands run, and any notes for downstream tasks — or delete the file if you prefer a zero-backlog directory).
5. **Publish at the end of each phase** using the canonical command in [AGENTS.md](AGENTS.md):
   ```powershell
   dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish
   ```

---

## Phase 1 — Test Foundation, Settings Schema & Polling Core _(Implemented — Undergoing Testing)_

Establish automated tests and the extensible settings/telemetry contracts first so later UI and metric tasks never break existing persistence or polling.

### Task P1.1 — Add `Kestrel.Tests` xUnit Project
- **Prompt:** [prompts/P1.1-kestrel-tests.md](prompts/P1.1-kestrel-tests.md)
- **Goal:** Give Claude Code + Flint 1.1 fast, deterministic `dotnet test` verification for pure logic without launching the WPF app or elevated ETW sessions.
- **Files:** `[NEW] tests/Kestrel.Tests/Kestrel.Tests.csproj` (`net11.0-windows10.0.19041.0` with `<UseWPF>true</UseWPF>` and `<UseWindowsForms>true</UseWindowsForms>` to match `Kestrel.csproj`), `[NEW] tests/Kestrel.Tests/FrameRateWindowTests.cs`, [Kestrel.csproj](Kestrel.csproj) (add `tests/**` to `<DefaultItemExcludes>`), optionally `Kestrel.sln`.
- **Scope:** Create xUnit tests for `FrameRateWindow` covering sliding 1 s FPS math, ETW timestamp lag anchoring (`receivedTick` vs lagging `timestamp`), 3 s staleness auto-reset, out-of-order/older-than-window timestamps, fewer-than-2-frames edge cases, and `Reset()`.
- **Verify:** `dotnet test tests/Kestrel.Tests/Kestrel.Tests.csproj` passes and `dotnet build Kestrel.csproj -c Release` succeeds cleanly.

### Task P1.2 — Configurable Poll Interval & Provider Lifecycle Gating
- **Prompt:** [prompts/P1.2-poll-interval-and-gating.md](prompts/P1.2-poll-interval-and-gating.md)
- **Goal:** Allow `250 ms` / `500 ms` / `1000 ms` telemetry refresh rates and stop disabled providers so unused metrics consume zero CPU.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Services/TelemetryEngine.cs](Services/TelemetryEngine.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), `[NEW] tests/Kestrel.Tests/TelemetryEngineTests.cs`.
- **Scope:**
  - Add `PollingIntervalMs` (`250`, `500`, `1000`, default `1000`, clamped/validated) to `AppSettings`.
  - Inject `SettingsService` (or a testable interval/change seam) into `TelemetryEngine` so its `PeriodicTimer` updates when `PollingIntervalMs` changes, keeps `TryGetCurrentValue` accurate per provider ID, and supports headless unit tests when `Application.Current` is null.
  - Replace the hardcoded `500 ms` debounce in `FpsMetricProvider.UpdateFps()` with a configurable minimum poll debounce (e.g., `Math.Min(200, pollIntervalMs / 2)`) so `250 ms` polling works without returning stale cached values.
  - Ensure disabled providers (`IsEnabled == false`) are not polled and stopped cleanly.
- **Verify:** Unit tests pass for interval configuration/changes, disabled-provider skipping, and `FpsMetricProvider` debounce behavior.

### Task P1.3 — Hierarchical Appearance & Threshold Data Models + Migration
- **Prompt:** [prompts/P1.3-appearance-models-and-migration.md](prompts/P1.3-appearance-models-and-migration.md)
- **Goal:** Model the 3-level style cascade (Master → Section → Metric) and customizable color-coded thresholds with zero breaking changes to existing `%AppData%\Kestrel\settings.json` files.
- **Files:** `[NEW] Core/Models/MetricAppearanceModels.cs`, [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Services/SettingsService.cs](Services/SettingsService.cs), `[NEW] tests/Kestrel.Tests/SettingsMigrationTests.cs`.
- **Scope:**
  - Define clean models/records:
    - `MetricSectionId` (`Fps`, `Cpu`, `Gpu`, `Memory`)
    - `MetricIds` constants matching stable provider keys (`fps.avg`, `fps.max`, `fps.low1`, `fps.low01`, `fps.frametime`, `cpu.load`, `cpu.temp`, `gpu.load`, `gpu.temp`, `mem.vram`, `mem.ram`)
    - `AppearanceStyle` (`FontColor`, `TextOpacity`, `BackgroundColor`, `BackgroundOpacity`, `ColorMode`, `Thresholds`)
    - `ThresholdPolarity` (`HigherIsBetter`, `LowerIsBetter`), `ThresholdRule` / `ColorThresholdConfig`
    - `MetricAppearanceConfig` (`IsEnabled`, `ShowLabel`, `Style`) and `SectionAppearanceSettings` (`UseMasterStyle`, `OverrideChildMetrics`, `Style`, `Dictionary<string, MetricAppearanceConfig> Metrics`)
  - Add `ControlAllSectionsTogether` (bool, default `true`), `MasterAppearance` (`AppearanceStyle`), and `Sections` dictionary on `AppSettings` (updated in `ResetToDefaults()` too).
  - Add an optional `string? settingsPath = null` constructor parameter on `SettingsService` for isolated unit testing, and migrate legacy `settings.json` files lacking `Sections` by seeding `MasterAppearance` and default sections/metrics from legacy `FontColor`/`BackgroundColor`/opacity properties.
- **Verify:** Unit tests verify loading legacy JSON in a temp directory preserves existing colors/opacities and populates defaults cleanly.

### Task P1.4 — Pure `MetricStyleResolver` & Threshold Color Helpers
- **Prompt:** [prompts/P1.4-style-resolver.md](prompts/P1.4-style-resolver.md)
- **Goal:** Centralize style inheritance and threshold evaluation into pure static/service helpers so ViewModels never duplicate resolution logic.
- **Files:** `[NEW] Services/MetricStyleResolver.cs`, `[NEW] tests/Kestrel.Tests/MetricStyleResolverTests.cs`.
- **Scope:**
  - `ResolveEffectiveStyle(AppSettings settings, MetricSectionId section, string metricId)` implements: Master toggle ON → `MasterAppearance`; Section toggle ON → Section `Style`; else Metric's own `Style` (with safe defaults if a key is missing).
  - `ResolveEffectiveTextColor(AppearanceStyle style, double value, ThresholdPolarity polarity)` handles static hex color vs custom threshold breakpoints (e.g., `< 30` `#FF453A`, `30–59` `#FFD60A`, `>= 60` `#32D74B` for `HigherIsBetter`; inverted polarity for Frame Time / Temps / Usage).
  - Keep return values as pure strings/records (no WPF `Brush` allocations) so resolution stays fast and unit-testable without an STA thread.
- **Verify:** Comprehensive unit tests for all 3 cascade levels, missing-key fallbacks, and both threshold polarities.

---

## Phase 2 — Expanded FPS & Frame Telemetry _(Implemented — Undergoing Testing)_

Build on [FrameRateWindow](Metrics/FrameRateWindow.cs) and [FpsMetricProvider](Metrics/FpsMetricProvider.cs) without adding duplicate ETW sessions.

### Task P2.1 — Frame Statistics Computation (`Avg`, `Max`, `1% Low`, `0.1% Low`, `Frametime ms`)
- **Prompt:** [prompts/P2.1-frame-statistics.md](prompts/P2.1-frame-statistics.md)
- **Goal:** Compute full frame-time metrics from the existing QPC timestamp stream in one pass.
- **Files:** `[NEW] Core/Models/FrameTelemetrySnapshot.cs`, [Metrics/FrameRateWindow.cs](Metrics/FrameRateWindow.cs), [tests/Kestrel.Tests/FrameRateWindowTests.cs](tests/Kestrel.Tests/FrameRateWindowTests.cs).
- **Scope:**
  - Return a `FrameTelemetrySnapshot` (`AverageFps`, `MaxFps`, `OnePercentLowFps`, `PointOnePercentLowFps`, `AverageFrameTimeMs`, `RecentFrameTimesMs`) from `FrameRateWindow.ComputeSnapshot(long now)` while preserving `ComputeFps(long now)`.
  - Compute **Session-Wide Max FPS**: track the highest valid 1 s window FPS across the active target session, automatically resetting when the tracked process changes/exits and exposing `ResetSessionMax()`. Filter sub-millisecond duplicate swapchain bursts (`dt < 0.2 ms`) so they don't produce bogus `9999+ FPS` spikes.
  - Compute **1% Low** and **0.1% Low** FPS via PresentMon-style high-percentile frame time (`P99` / `P99.9` converted via `1000.0 / frametimeMs`) over a larger fixed-capacity ring buffer (e.g., 1,000–2,000 frame deltas) for meaningful `0.1%` depth.
- **Verify:** Deterministic unit tests with synthetic frame-time distributions (steady 60 FPS, steady 240 FPS, 120 FPS with periodic 40 ms stutter spikes, duplicate burst filtering, session max reset).

### Task P2.2 — Multi-Metric Exposure from Single ETW Session
- **Prompt:** [prompts/P2.2-multi-metric-etw-exposure.md](prompts/P2.2-multi-metric-etw-exposure.md)
- **Goal:** Expose `fps.avg`, `fps.max`, `fps.low1`, `fps.low01`, and `fps.frametime` through `IMetricProvider` backed by the single existing `Kestrel-ETW-Session`.
- **Files:** [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), `[NEW] Metrics/FrameDerivedMetricProviders.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/FrameDerivedMetricProvidersTests.cs`.
- **Scope:**
  - Keep **exactly one** `Kestrel-ETW-Session` ETW trace inside `FpsMetricProvider` registered as a singleton; forward `IMetricProvider` registrations in `App.xaml.cs` to that single instance and register lightweight `IMetricProvider` adapter providers (`MaxFpsMetricProvider`, `Low1FpsMetricProvider`, `Low01FpsMetricProvider`, `FrameTimeMetricProvider`) that read from the shared `FrameTelemetrySnapshot` without spawning extra threads or ETW sessions.
  - Keep the ETW session active only if at least one FPS-section metric is enabled; expose `ResetSessionMax()` cleanly.
  - Preserve `"FpsMetricProvider"` compatibility or update `OverlayViewModel` references cleanly if `FpsMetricProvider.Id` transitions to `"fps.avg"` (keep `OverlayViewModel` working cleanly either way until `P3.1`).
- **Verify:** `dotnet build` and unit tests with a snapshot source verifying all 5 metric IDs and ETW lifecycle gating.

### Task P2.3 — Smarter Process Targeting (Process Name Persistence, UWP & Non-DXGI Fallback)
- **Prompt:** [prompts/P2.3-smarter-process-targeting.md](prompts/P2.3-smarter-process-targeting.md)
- **Goal:** Make target tracking survive game restarts, handle Microsoft Store/Game Pass games, and cover OpenGL/legacy APIs safely.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Interop/Win32Native.cs](Interop/Win32Native.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), `[NEW] tests/Kestrel.Tests/ProcessTargetingTests.cs`.
- **Scope:**
  - Store `ManualTargetProcessName` alongside `ManualTargetPid`; in `ResolveTargetPid()`, re-match by process name if the saved PID has exited.
  - For UWP (`ApplicationFrameHost.exe`), enumerate child windows via `EnumChildWindows` in `Win32Native` to locate the hosted `Windows.UI.Core.CoreWindow` PID so Auto mode tracks Store/Game Pass games.
  - Add a `DxgKrnl` (`802EC45A-1E99-4B83-9920-87C98277BA9D`) window dictionary used **only** as a fallback when the active `targetPid` has zero active DXGI events (`_dxgiWindows` missing/stale), avoiding double-counting DXGI games.
  - Isolate target-resolution logic behind a testable helper/seam so unit tests run without live OS windows.
- **Verify:** Unit tests for process-name fallback, UWP child-window selection, and DXGI-before-DxgKrnl precedence; `dotnet build` succeeds cleanly.

### Task P2.4 — Frame-Time Sparkline Data Buffer
- **Prompt:** [prompts/P2.4-frametime-sparkline-buffer.md](prompts/P2.4-frametime-sparkline-buffer.md)
- **Goal:** Prepare a zero-allocation fixed-size ring buffer of normalized frame times for the optional overlay sparkline.
- **Files:** `[NEW] Core/Models/FrameGraphSeries.cs`, [Metrics/FrameRateWindow.cs](Metrics/FrameRateWindow.cs), `[NEW] tests/Kestrel.Tests/FrameGraphSeriesTests.cs`.
- **Scope:** Store the last ~60–120 frame times (in ms) in a reusable ring buffer and emit normalized `(double X, double Y)` coordinates in `[0, 1]` (or target viewport bounds) efficiently without WPF UI dependencies.
- **Verify:** Unit tests verify ring wraparound, empty/single-sample state, and scale clamping (e.g., `0–50 ms` ceiling).

---

## Phase 3 — Modular Overlay & Sectioned Fluent Customization UI _(Implemented — Undergoing Testing)_

Upgrade `OverlayWindow` and `MainWindow` cleanly **before** plugging in CPU/GPU/Memory providers so adding new metrics later requires minimal UI wiring.

### Task P3.1 — Data-Driven Overlay Metric & Section ViewModels
- **Prompt:** [prompts/P3.1-overlay-section-viewmodels.md](prompts/P3.1-overlay-section-viewmodels.md)
- **Goal:** Replace the single hardcoded `FpsText` property in `OverlayViewModel` with observable `OverlaySectionViewModel` and `OverlayMetricItemViewModel` collections.
- **Files:** `[NEW] ViewModels/OverlayMetricItemViewModel.cs`, `[NEW] ViewModels/OverlaySectionViewModel.cs`, [ViewModels/OverlayViewModel.cs](ViewModels/OverlayViewModel.cs), `[NEW] tests/Kestrel.Tests/OverlayViewModelTests.cs`.
- **Scope:**
  - Each `OverlayMetricItemViewModel` binds `MetricId`, `Label`, `FormattedValue`, `Unit`, `IsVisible`, `ShowLabel`, `FontColorBrush`, `BackgroundColorBrush`, `TextOpacityValue`, and `ShowSparkline` / sparkline points.
  - Update only visible metrics whose formatted value or resolved brush changed, keeping frozen WPF brushes and preserving existing `OverlayWindow` properties (`OverlayPadding`, `PixelShiftOffsetX/Y`, `Anchor`, `CustomOffsetX/Y`, `IsPositionUnlocked`, `FontSize`, `FontWeight`).
  - Use `MetricStyleResolver` so Master / Section / Metric overrides apply live.
- **Verify:** STA unit tests confirm toggling `ControlAllSectionsTogether`, section toggles, and individual metric overrides updates `OverlayMetricItemViewModel` brushes/visibility immediately.

### Task P3.2 — Modular `OverlayWindow` Layout (Horizontal / Vertical + Sparkline)
- **Prompt:** [prompts/P3.2-modular-overlay-layout.md](prompts/P3.2-modular-overlay-layout.md)
- **Goal:** Render enabled sections/metrics with per-metric pill backgrounds, text colors, opacities, configurable layout orientation, and optional frametime sparkline.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Views/OverlayWindow.xaml](Views/OverlayWindow.xaml), [Views/OverlayWindow.xaml.cs](Views/OverlayWindow.xaml.cs), `[NEW] tests/Kestrel.Tests/OverlayWindowTests.cs`.
- **Scope:**
  - Add `OverlayLayoutOrientation` (`Horizontal`, `Vertical`) to `AppSettings` and expose it on `OverlayViewModel`.
  - Bind an `ItemsControl` to `OverlayViewModel.Sections` (each section renders enabled `Metrics` as styled `Border` + `TextBlock` pairs in horizontal or vertical stack layout).
  - Add an optional lightweight `Polyline` bound to the frametime sparkline `PointCollection` inside the FPS section.
  - Ensure `SizeChanged` continues calling `UpdatePosition()` without flicker and `OverlayWindow` stays strictly isolated from `MainWindow` Fluent theme switches.
- **Verify:** Build + headless STA WPF test asserting layout orientation switches, per-metric `Background`/`Foreground` isolation, and Light/Dark `MainWindow` theme independence.

### Task P3.3 — Reusable Fluent `StyleAppearanceEditor` Control
- **Prompt:** [prompts/P3.3-style-appearance-editor.md](prompts/P3.3-style-appearance-editor.md)
- **Goal:** Build one reusable Fluent Design `UserControl` for editing Background Color, Text Color, Background Opacity, Text Opacity, Dynamic Color toggle, and Custom Thresholds—avoiding duplicate XAML across 4 sections and 11 metrics.
- **Files:** `[NEW] ViewModels/StyleEditorViewModel.cs`, `[NEW] Views/Controls/StyleAppearanceEditor.xaml`, `[NEW] Views/Controls/StyleAppearanceEditor.xaml.cs`, `[NEW] tests/Kestrel.Tests/StyleAppearanceEditorTests.cs`.
- **Scope:**
  - Match existing [MainWindow.xaml](Views/MainWindow.xaml) Fluent controls (`Button` with `{DynamicResource ControlStrokeColorDefaultBrush}` color swatch, `Slider` + `TextBox` opacity controls, `CheckBox` / `ui:ToggleSwitch`, and a compact threshold editor row for Low / Mid / High values & colors).
  - Support Dark, Light, and System themes strictly via `{DynamicResource ...}` brushes (never hardcoded `#FFFFFF`/`#000000`).
- **Verify:** `dotnet build` cleanly + headless STA test verifying binding updates and Light/Dark theme resource compatibility on `StyleAppearanceEditor`.

### Task P3.4 — Sectioned Customization UI in `MainWindow` (FPS, CPU, GPU, VRAM + System RAM)
- **Prompt:** [prompts/P3.4-sectioned-main-window-ui.md](prompts/P3.4-sectioned-main-window-ui.md)
- **Goal:** Organize `MainWindow.xaml` into clean Fluent sections matching the user's exact customization hierarchy.
- **Files:** [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), `[NEW] tests/Kestrel.Tests/MainViewModelTests.cs`.
- **Scope:**
  - Top-level **Master Appearance** card with a **"Control All Sections Together"** toggle (when ON, activates the global `StyleAppearanceEditor` and disables/collapses per-section/metric style overrides).
  - Dedicated **Section Expanders** (`FPS`, `CPU`, `GPU`, `Memory (VRAM + RAM)`), each containing:
    - Enable/disable checkboxes for each metric in the section (including a **Reset Session Max** button in the FPS section and a **Polling Rate** selector `250 ms` / `500 ms` / `1000 ms`)
    - A **"Control Entire Section Together"** toggle (active when Master toggle is OFF) with the section `StyleAppearanceEditor`
    - Expandable/collapsible per-metric rows with individual `StyleAppearanceEditor` controls when the section toggle is OFF.
  - Keep existing General, Position, OLED Pixel Shift, and Hotkey `Expander` cards on the scrollable `MainWindow` layout (collapsed by default for secondary cards so the page stays fast to scan).
- **Verify:** `dotnet build` + headless STA test checking bindings, toggle enable/disable states, and Light/Dark theme consistency across all sections.

---

## Phase 4 — Hardware Metric Providers (CPU, GPU, VRAM + System RAM) _(Implemented — Undergoing Testing)_

Implement one provider at a time behind [IMetricProvider](Core/Interfaces/IMetricProvider.cs) with zero kernel driver dependencies by default so anti-cheat compatibility remains intact.

### Task P4.1 — `CpuLoadMetricProvider` (`cpu.load`)
- **Prompt:** [prompts/P4.1-cpu-load-provider.md](prompts/P4.1-cpu-load-provider.md)
- **Goal:** Low-overhead system CPU utilization `%` using Win32 `GetSystemTimes`.
- **Files:** [Interop/Win32Native.cs](Interop/Win32Native.cs), `[NEW] Metrics/CpuLoadMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/CpuLoadMetricProviderTests.cs`.
- **Scope:** Compute `(total - idle) / total * 100` across poll deltas; handle first-sample warm-up (`0`), zero-delta protection, and integer wraparound safely via an injectable time-sample delegate for deterministic unit tests.
- **Verify:** Unit test with synthetic kernel/user/idle deltas + `dotnet build`.

### Task P4.2 — `SystemRamMetricProvider` & `GpuVramMetricProvider` (`mem.ram`, `mem.vram`)
- **Prompt:** [prompts/P4.2-ram-and-vram-providers.md](prompts/P4.2-ram-and-vram-providers.md)
- **Goal:** Track System RAM and GPU Dedicated VRAM usage cleanly without kernel drivers.
- **Files:** [Interop/Win32Native.cs](Interop/Win32Native.cs), `[NEW] Metrics/SystemRamMetricProvider.cs`, `[NEW] Metrics/GpuVramMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/MemoryMetricProvidersTests.cs`.
- **Scope:**
  - **System RAM (`mem.ram`):** Win32 `GlobalMemoryStatusEx` (`ullTotalPhys`, `ullAvailPhys`) → report used GB (or configurable `%`).
  - **GPU VRAM (`mem.vram`):** Prefer `IDXGIAdapter3::QueryVideoMemoryInfo` (lightweight COM vtable interop) or PDH `\GPU Adapter Memory(*)\Dedicated Usage` fallback — zero kernel drivers, works across NVIDIA/AMD/Intel.
- **Verify:** `dotnet build` + unit tests for formatting/conversion math and graceful fallback (`0`) when adapter info is unavailable.

### Task P4.3 — `GpuLoadMetricProvider` (`gpu.load`)
- **Prompt:** [prompts/P4.3-gpu-load-provider.md](prompts/P4.3-gpu-load-provider.md)
- **Goal:** Track GPU 3D engine utilization `%` using native Windows telemetry.
- **Files:** [Interop/Win32Native.cs](Interop/Win32Native.cs), `[NEW] Metrics/GpuLoadMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/GpuLoadMetricProviderTests.cs`.
- **Scope:** Use Windows `PDH` (`PdhOpenQuery` / `PdhAddEnglishCounter("\GPU Engine(*engtype_3D)\Utilization Percentage")`) with proper `IDisposable` cleanup. Handle multi-GPU/zero-instance gracefully and clamp `[0, 100]`.
- **Verify:** `dotnet build` + unit test for counter aggregation and disposal.

### Task P4.4 — `GpuTempMetricProvider` (`gpu.temp`)
- **Prompt:** [prompts/P4.4-gpu-temp-provider.md](prompts/P4.4-gpu-temp-provider.md)
- **Goal:** Add GPU temperature safely via user-mode vendor APIs with zero kernel driver requirements.
- **Files:** `[NEW] Metrics/GpuTempMetricProvider.cs`, [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/GpuTempMetricProviderTests.cs`.
- **Scope:** Dynamically probe/load user-mode vendor DLLs if present (`nvml.dll` for NVIDIA via `nvmlInit_v2` / `nvmlDeviceGetHandleByIndex_v2` / `nvmlDeviceGetTemperature`, with clean extensibility for AMD ADL / Intel IGCL) and report `IsSupported == false` / return `0` cleanly when absent, disposing handles properly.
- **Verify:** Unit tests verify graceful behavior when vendor DLLs are absent (`IsSupported == false`, returns `0` without throwing) + `dotnet build`.

### Task P4.5 — Opt-In `CpuTempMetricProvider` (`cpu.temp`) & Anti-Cheat Warning
- **Prompt:** [prompts/P4.5-cpu-temp-opt-in-provider.md](prompts/P4.5-cpu-temp-opt-in-provider.md)
- **Goal:** Add CPU temperature strictly behind an opt-in setting and explicit anti-cheat warning banner.
- **Files:** `[NEW] Metrics/CpuTempMetricProvider.cs`, [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), [App.xaml.cs](App.xaml.cs), `[NEW] tests/Kestrel.Tests/CpuTempMetricProviderTests.cs`.
- **Scope:**
  - Disabled by default (`EnableCpuTemperatureSensor = false`).
  - Only when explicitly opted in, attempt safe driverless OS thermal sources first (e.g., `MSAcpi_ThermalZoneTemperature` via `System.Management` or WMI/CIM if plausible); never install or load a silent kernel driver.
  - Display a prominent warning banner inside the CPU `Expander` in `MainWindow.xaml` noting that driver-backed CPU thermal sensors may be flagged or blocked by kernel anti-cheats and that OS-only thermal zones vary by motherboard.
- **Verify:** Unit tests verify CPU temp provider stays inactive and returns `0` when `EnableCpuTemperatureSensor == false`, and handles unavailable thermal zones cleanly.

---

## Phase 5 — Smart Overlay Ergonomics & Benchmarking _(Implemented — Undergoing Testing)_

### Task P5.1 — Game Auto-Hide & Exclusion List
- **Prompt:** [prompts/P5.1-auto-hide-and-exclusions.md](prompts/P5.1-auto-hide-and-exclusions.md)
- **Goal:** Automatically hide the FPS overlay on the desktop or non-game apps (Explorer, browsers, Kestrel itself) when `AutoHideWhenIdle` is enabled.
- **Files:** [Core/Models/AppSettings.cs](Core/Models/AppSettings.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/OverlayViewModel.cs](ViewModels/OverlayViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), `[NEW] tests/Kestrel.Tests/AutoHideTests.cs`.
- **Scope:**
  - Expose `HasActiveTargetFrames` (whether the current foreground target has recent DXGI/DxgKrnl frames and isn't in a default exclusion list like `explorer`, `kestrel`, `chrome`, `msedge`, `firefox`).
  - Respect manual global hotkey toggle (`Ctrl+Shift+F`) as master override.
- **Verify:** Unit tests for exclusion matching + visibility state transitions.

### Task P5.2 — Hotkey Benchmark Capture (CSV Frame-Time Log + Summary)
- **Prompt:** [prompts/P5.2-hotkey-benchmark-capture.md](prompts/P5.2-hotkey-benchmark-capture.md)
- **Goal:** Let users start/stop a timed frame-time capture via global hotkey and export a clean CSV + summary (`Avg`, `Max`, `1% Low`, `0.1% Low`).
- **Files:** `[NEW] Services/BenchmarkService.cs`, [Services/HotkeyService.cs](Services/HotkeyService.cs), [Metrics/FpsMetricProvider.cs](Metrics/FpsMetricProvider.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), `[NEW] tests/Kestrel.Tests/BenchmarkServiceTests.cs`.
- **Scope:** Support multiple hotkey IDs in `HotkeyService`; record frame deltas while capturing and stream CSV + summary to `%AppData%\Kestrel\Benchmarks\...csv` off the UI thread on capture stop.
- **Verify:** Unit tests for CSV output formatting and summary percentiles.

---

## Phase 6 — Display Resilience & Presets _(Implemented — Undergoing Testing)_

### Task P6.1 — Display Hotplug & DPI Change Handling
- **Prompt:** [prompts/P6.1-display-hotplug-and-dpi.md](prompts/P6.1-display-hotplug-and-dpi.md)
- **Goal:** Keep overlay positioning accurate if monitors are plugged/unplugged or Windows scaling changes at runtime.
- **Files:** [Views/OverlayWindow.xaml.cs](Views/OverlayWindow.xaml.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), `[NEW] tests/Kestrel.Tests/DisplayResilienceTests.cs`.
- **Scope:** Handle `WM_DPICHANGED` (`0x02E0`) in `OverlayWindow.WndProc` and subscribe to `Microsoft.Win32.SystemEvents.DisplaySettingsChanged` (unsubscribing on `OnClosed` / `Dispose`!) to refresh monitor list and call `UpdatePosition()`.
- **Verify:** `dotnet build` cleanly + verify event unsubscribe on `OnClosed` / `Dispose`.

### Task P6.2 — Overlay Presets & Settings Import/Export
- **Prompt:** [prompts/P6.2-presets-and-import-export.md](prompts/P6.2-presets-and-import-export.md)
- **Goal:** Provide one-click presets (*Steam Minimal*, *Esports FPS + Lows*, *Full Hardware HUD*) plus JSON export/import.
- **Files:** [Services/SettingsService.cs](Services/SettingsService.cs), [ViewModels/MainViewModel.cs](ViewModels/MainViewModel.cs), [Views/MainWindow.xaml](Views/MainWindow.xaml), `[NEW] tests/Kestrel.Tests/PresetTests.cs`.
- **Scope:** Implement preset application (preserving monitor, target mode, and hotkey preferences while updating layout/sections/styles cleanly) and safe JSON export/import with schema validation and migration fallback.
- **Verify:** Unit tests verify preset application preserves monitor/hotkey preferences and import/export round-trips cleanly.

---

## Phase 7 — UI Refactor, Overlay Layout & In-App Bug Reporting _(In Progress)_

Improve settings usability, confirm/expand overlay stacking options, and add direct GitHub issue submission from inside Kestrel.

### Task P7.1 — In-App Bug Reporting & Feature Suggestions (Cloudflare Worker Relay)
- **Status:** Implemented — Undergoing Testing *(originally scoped for `Octokit`; switched on `feat/P7.1-feedback-relay` to a zero-dependency Cloudflare Worker relay + repo-scoped GitHub App in `relay/worker.js`, removing `Octokit` from `Kestrel.csproj`, with pre-filled `issues/new` URL fallback)*
- **Goal:** Add clickable text or an icon in the settings window that opens a modal allowing users to report a bug or suggest a feature and automatically create a GitHub Issue in this repository via `Octokit`.
- **Files:** [Kestrel.csproj](Kestrel.csproj) (add `Octokit`), `[NEW] Services/GitHubIssueService.cs`, `[NEW] ViewModels/FeedbackDialogViewModel.cs`, `[NEW] Views/FeedbackDialog.xaml(.cs)`, [Views/MainWindow.xaml](Views/MainWindow.xaml), `[NEW] tests/Kestrel.Tests/FeedbackDialogTests.cs`.
- **Scope:**
  - Add a subtle feedback icon/link in `MainWindow.xaml` (e.g., title bar or footer) that opens a Fluent modal dialog matching the active Light/Dark/System theme (`{DynamicResource ...}`).
  - Provide fields for issue type (**Bug Report** vs. **Feature Suggestion**), title, description, optional repro steps, and opt-in environment metadata (app version, Windows build, enabled metrics — no sensitive user data).
  - Submit issues to the repository via `Octokit` behind an injectable interface for testing, applying appropriate labels (e.g., `bug` / `enhancement`) and showing success (with a link to the created issue) or clear error feedback.
  - **Security note:** Never embed a raw GitHub Personal Access Token in the distributed binary. Decide on the submission auth model before implementation (e.g., GitHub OAuth Device Flow via Octokit, a lightweight relay holding a scoped GitHub App token, or a fallback to opening a pre-filled GitHub issue URL when unauthenticated).
- **Verify:** Unit tests with a fake submission service covering input validation, label mapping, success/failure states, and metadata opt-in; `dotnet build` and `dotnet test`.

### Task P7.2 — Customizable Overlay Layout (Horizontal / Vertical Stacking)
- **Status:** Completed *(audited the existing P3.2 global `OverlayLayoutOrientation` Horizontal/Vertical implementation across all six anchors and multi-metric combinations; surfaced the orientation selector prominently in `Views/MainWindow.xaml` with a clear `Overlay Layout:` label; added MainViewModel propagation, anchor re-anchoring, sparkline, and UnlockBorder/pill margin tests in `tests/Kestrel.Tests/OverlayWindowTests.cs`)*
- **Goal:** Let users choose between horizontal alignment and vertical stacking as more metrics are enabled.
- **Current status note:** Global `OverlayLayoutOrientation` (`Horizontal` / `Vertical`) is already implemented from `P3.2` (in `AppSettings`, `OverlayViewModel`, `OverlayWindow.xaml`, and `MainWindow.xaml`; the orientation selector is surfaced prominently at the top of the settings content as `Overlay Layout:`).
- **Scope:**
  - Verify the existing `Horizontal` / `Vertical` toggle during Phase 1–6 testing across all six anchors, multi-metric combinations, and the frametime sparkline.
  - Surface the orientation control prominently in the refactored tabbed UI (`P7.3`) so it is immediately discoverable.
  - Optionally extend beyond a single global setting (e.g., per-section stacking such as rows stacked vertically, or wrapped/grid layouts) if testing shows the global toggle isn't flexible enough.
- **Verify:** Existing `OverlayWindowTests` pass, plus manual visual verification across anchors and metric counts.

### Task P7.3 — Tabbed Settings UI Refactor
- **Goal:** Replace the cluttered, scroll-heavy stack of collapsible `Expander` sections in `MainWindow.xaml` with a clean tabbed layout.
- **Files:** [Views/MainWindow.xaml](Views/MainWindow.xaml), [ViewModels/MainViewModel.cs](Views/MainViewModel.cs), [tests/Kestrel.Tests/MainViewModelTests.cs](tests/Kestrel.Tests/MainViewModelTests.cs).
- **Scope:**
  - Reorganize settings into clear tabs (e.g., **General**, **Appearance**, **Metrics** with sub-tabs or compact cards for `FPS` / `CPU` / `GPU` / `Memory`, **Presets & Data**, and **Hotkeys & OLED**).
  - Eliminate excessive vertical scrolling and nested expanders while keeping existing MVVM bindings, validation, and the `P7.1` feedback trigger cleanly accessible.
  - Use `{DynamicResource ...}` brushes throughout and keep `OverlayWindow` isolated from `MainWindow` theme switches.
- **Verify:** `dotnet build` cleanly and headless STA tests confirming all tabs render, bindings remain intact, and Light/Dark themes apply consistently.
