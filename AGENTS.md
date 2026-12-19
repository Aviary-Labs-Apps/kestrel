# AGENTS.md — Kestrel

Guidance for AI agents (and humans) working on this repository.

## Project Overview

Kestrel is a WPF desktop application (.NET 11, `net11.0-windows10.0.19041.0`) built with:

- **WPF** + **Windows Forms** interop (`UseWPF`, `UseWindowsForms`)
- **CommunityToolkit.Mvvm** for MVVM (source-generated observables and commands)
- **Microsoft.Extensions.DependencyInjection** for DI
- **Microsoft.Diagnostics.Tracing.TraceEvent** (ETW) for system metrics
- **WPF-UI.Tray** for tray integration

Phased feature plans (sized for small, local-AI tasks) live in `ROADMAP.md`.

## Build & Test Executable Pattern

**There is exactly one canonical location for test executables: `artifacts/publish/`.**

Never save or copy built exes to ad-hoc paths. When generating a build for testing, always publish into the artifacts folder:

```powershell
dotnet publish Kestrel.csproj -c Release -r win-x64 --self-contained false -o artifacts/publish
```

Rules:

- All test builds go to `artifacts/publish/` (gitignored). Do not create other output folders or copy exes elsewhere.
- Never commit anything under `bin/`, `obj/`, or `artifacts/`. These are build outputs, not source.
- If a stale exe exists outside `artifacts/publish/`, it should be deleted — duplicates cause testing against the wrong binary.
- Quick debug runs may use plain `dotnet build` / `dotnet run` (output lands in `bin/Debug/...`), but anything shared, saved, or handed off for testing belongs in `artifacts/publish/`.
- `Kestrel.csproj` excludes `artifacts/**` via `<DefaultItemExcludes>`; also exclude `tests/**` if a test project is added under the repo root.
- **Known baseline warning:** `WFO0003` (from `app.manifest` high-DPI settings) is preexisting — do not touch it unless explicitly asked.
- **Icon asset:** `Assets/appicon.ico` must stay a multi-resolution `.ico` (`16/24/32/48/64/256`) because `<ApplicationIcon>` and `System.Drawing.Icon` (tray) require `.ico`. `Assets/kestrel.png` is source-only.

## Code Quality Standards

- **Nullable reference types are enabled** (`<Nullable>enable</Nullable>`). Do not introduce nullable warnings; annotate correctly rather than suppressing.
- **ImplicitUsings is enabled.** Don't add redundant `using` directives for framework namespaces already covered.
- Follow existing MVVM structure: view models live in `ViewModels/`, views in `Views/`, platform/native code in `Interop/`, metrics providers in `Metrics/`, and shared services in `Services/`.
- Use CommunityToolkit.Mvvm source generators (`[ObservableProperty]`, `[RelayCommand]`) consistently with the existing view models rather than hand-rolling INotifyPropertyChanged.
- Keep Win32 P/Invoke declarations centralized in `Interop/` (e.g., `Win32Native.cs`) instead of scattering them across files.
- Dispose unmanaged resources and ETW traces properly; use `using`/`await using` patterns consistent with the codebase.

## Architecture Best Practices

- **MVVM discipline:** Views must not contain business logic. View models expose state and commands; views bind to them. Code-behind is limited to what WPF requires (lifecycle, input, interop glue).
- **Dependency injection:** Register services in the DI container (`App.xaml.cs`) and inject via constructors. Avoid static service locators or hidden global state.
- **Separation of concerns:** Metrics collection belongs in `Metrics/` providers behind interfaces; UI consumption belongs in view models. Do not couple ETW/diagnostic code to views.
- **Performance awareness:** Kestrel renders overlays/metrics at high frequency. Avoid allocations and blocking calls on the UI thread; batch updates and marshal to the dispatcher only when required.
- **Target framework stability:** The project targets `net11.0-windows10.0.19041.0`. Do not change the TFM or add platform-specific APIs outside what that SDK version supports without explicit discussion.

## Kestrel Invariants

- **Anti-cheat safety:** No DLL injection, graphics hooking, `OpenProcess` memory reading, `SetWindowsHookEx` input hooks, or silent kernel sensor drivers. Any driver-backed sensor (e.g., opt-in CPU temperature) must stay disabled by default behind an explicit warning.
- **Single ETW session & timestamp anchoring:** Keep exactly one `TraceEventSession` (`Kestrel-ETW-Session`); derived FPS metrics (`Max`, `1%`/`0.1%` lows, frametime) must share that stream/snapshot. Real-time ETW requires elevation (`app.manifest`) and lags wall-clock time — flush explicitly and anchor sliding windows to delivered event timestamps, not raw `Stopwatch.GetTimestamp()`.
- **Theme & window isolation:** Resolve `MainWindow` in `OnStartup` (after `App.InitializeComponent()` loads `App.xaml` dictionaries) and explicitly set `MainWindow = _mainWindow` because DI builds `OverlayWindow` first inside `MainViewModel`. Apply `ApplicationThemeManager` / `WindowBackgroundManager` only to `MainWindow`, never `OverlayWindow` or `Application.Current.Windows`. Use `{DynamicResource ...}` brushes in `MainWindow.xaml` and new settings controls rather than hardcoded `#FFFFFF`/`#000000`.

## Debugging Workflow

- **Commit to one hypothesis:** Pick the single most likely cause from the current error or stack trace and test it with the smallest change or diagnostic output. Do not re-evaluate alternative causes until a run rules the current one out.
- **Verify with runs, not speculation:** After each small edit, run `dotnet build` or `dotnet run` (or a targeted repro) right away instead of reasoning through multiple speculative changes at once.
- **No repeat loops:** Do not re-read files whose relevant code is already in context without a specific new target, and never revert and re-apply the same edit.
- **Stop after two failed attempts:** If two consecutive changes fail or oscillate between two errors, stop editing. Report what was tried, the exact error/output, and ask before continuing.
- **Windows shell safety:** Never redirect with `> nul` / `2> nul` in bash on Windows (creates a literal `nul` file); use `$null` in PowerShell or `/dev/null` in bash.

## Git Hygiene

- Never stage build outputs (`bin/`, `obj/`, `publish/`, `artifacts/`, `Output/`) or local task prompts (`prompts/`) — they are gitignored.
- Keep commits focused; update `README.md` when user-facing behavior changes.
- **Commit message convention:** Follow [Conventional Commits](https://www.conventionalcommits.org/) in imperative mood (`<= 72` chars, no trailing period), using the roadmap phase/task ID as the scope when working on a `ROADMAP.md` task:
  - Format: `<type>(<P#.#|area>): <concise imperative summary>`
  - Common types: `feat`, `fix`, `test`, `refactor`, `docs`, `chore`, `build`
  - Examples:
    - `test(P1.1): add Kestrel.Tests xUnit project and FrameRateWindow tests`
    - `feat(P1.2): add configurable poll interval and provider gating`
    - `fix(overlay): preserve theme isolation on monitor hotplug`
  - Use an optional commit body (separated by a blank line) to explain *why* when the diff is non-obvious.

### Branch Naming Convention

Every task branch must include a branch type, a task identifier, and a short descriptive slug so any branch maps directly back to its task:

- **Format:** `<type>/<task-id>-<short-slug>`
  - **`<type>`:** Align with commit types — `feat`, `fix`, `test`, `refactor`, `docs`, `chore`, or `build` (use `hotfix` only for urgent fixes off `main`).
  - **`<task-id>`:** Required task identifier — use the `ROADMAP.md` / `prompts/` ID (`P#.#`, e.g., `P3.3`) for roadmap work, or an issue/ticket ID (e.g., `gh-42`) for standalone work.
  - **`<short-slug>`:** Concise lowercase kebab-case summary (`2–5` words using `a-z`, `0-9`, and `-` only; no spaces, underscores, or trailing dots/slashes).
- **Examples:**
  - `feat/P3.3-style-appearance-editor`
  - `fix/P3.2-overlay-xaml-layout`
  - `test/P4.1-cpu-load-provider`
  - `fix/gh-42-tray-dpi-scaling`
- **Branch hygiene:**
  - Branch from up-to-date `main` and keep each branch scoped to a single task.
  - Never rely on case-only differences (Windows filesystems are case-insensitive for `.git/refs`).
  - Delete merged task branches (local and remote) once landed into `main`.