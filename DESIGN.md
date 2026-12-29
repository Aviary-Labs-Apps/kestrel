# DESIGN.md — Kestrel

This document defines the visual design system, color palette, typography, and component tokens for **Kestrel**. AI agents implementing or modifying UI code (C# / .NET 11 / **WPF-UI**, `*.xaml`, `Themes/*.xaml`) must treat this file as the single source of truth.

---

## Brand Icon Assets

| File | Background Surface | Where Used |
|---|---|---|
| `Assets/kestrel.png` | Dark (`#0D111A`, `#141A26`, dark OS panels) & Light (`#F5F7FB`, `#FFFFFF`, light OS panels) | App window icon, About view logo, system tray |

Do not invent, redraw, or replace this file with inline SVG/Path geometries or emoji. Always preserve aspect ratio.

---

## 1. Visual Direction

* **Palette Family:** Inspired directly by the Kestrel logo—crisp **cerulean/azure blue** (`#2B8AE8`) as the primary interactive accent, grounded on cool **midnight-navy** (Dark) and **ice-slate** (Light) neutral surfaces. Secondary status accents pull from the logo's **turquoise-cyan** wingtip, **indigo-violet** tail feather, and **amber-orange** beak/crest.
* **Mood:** Sharp, aerodynamic, native to Windows 11, zero harsh neon glow. Clean separation via subtle surface elevation and 1px hairlines rather than heavy drop shadows.
* **Default Theme:** **Dark mode** (`ApplicationTheme.Dark`), with full support for **Light** (`ApplicationTheme.Light`) and **Follow System** via WPF-UI's `ApplicationThemeManager`.
* **Contrast:** All foreground/background and accent/text pairings meet **WCAG AA** contrast requirements in both themes.
* **Layout Constraint:** Preserve the existing application layout, spacing, navigation structure, and control hierarchy. Theme updates should only modify color resources, brushes, and theme dictionaries.

---

## 2. Color Tokens

| Token (WPF Resource Key) | CSS / Doc Token | Dark *(Default)* | Light | Usage |
|---|---|---|---|---|
| `KestrelBgCanvasBrush` | `bg-canvas` | `#0D111A` | `#F5F7FB` | Window background (deep midnight-navy in dark) |
| `KestrelBgSurfaceBrush` | `bg-surface` | `#141A26` | `#FFFFFF` | Cards, panels, and grouped settings sections |
| `KestrelBgElevatedBrush` | `bg-elevated` | `#1D2638` | `#E8EEF7` | Hover states, flyouts, dropdown menus, input tracks |
| `KestrelBorderSubtleBrush` | `border-subtle` | `#2A364F` | `#CED8E8` | 1px hairlines, card borders, dividers |
| `KestrelTextPrimaryBrush` | `text-primary` | `#EBF1FA` | `#111827` | Headings, primary values, active labels |
| `KestrelTextSecondaryBrush` | `text-secondary` | `#91A1BD` | `#4E5D75` | Helper text, subtitles, inactive labels |
| `KestrelAccentPrimaryBrush` | `accent-primary` | `#3B9EFF` | `#0F6AD4` | Primary buttons, active toggles, slider fills, selected indicators (from logo body) |
| `KestrelAccentHoverBrush` | `accent-hover` | `#5FB2FF` | `#0B54AB` | Interactive hover state on primary accents |
| `KestrelOnAccentBrush` | `on-accent` | `#07111F` | `#FFFFFF` | Text/icons placed on primary accent fills |
| `KestrelAccentCyanBrush` | `accent-cyan` | `#22D3CE` | `#0B8582` | Active telemetry, secondary highlight, wingtip accent |
| `KestrelStatusVioletBrush` | `status-violet` | `#7C6EF6` | `#4F42C9` | Secondary/alternate state, info badges (from logo lower wing) |
| `KestrelStatusAmberBrush` | `status-amber` | `#FFAA4C` | `#B8650A` | Warning, armed threshold, attention indicator (from logo beak/crest) |

### Semantic Status Usage
* **Primary / Active / Connected:** `KestrelAccentPrimaryBrush`
* **Secondary / Live / Highlight:** `KestrelAccentCyanBrush`
* **Alternate / Special Mode:** `KestrelStatusVioletBrush`
* **Warning / Threshold / Attention:** `KestrelStatusAmberBrush`

Avoid harsh neon reds for routine state changes; reserve WPF-UI's built-in danger brushes strictly for destructive actions or unrecoverable errors.

---

## 3. WPF-UI Implementation Notes (.NET 11)

1. **Resource Dictionaries:** Define all color and `SolidColorBrush` tokens in dedicated theme dictionaries:
   * `Themes/Colors.Dark.xaml`
   * `Themes/Colors.Light.xaml`
   Keep every hex value centralized in these two files—**never hardcode hex colors** in views (`*.xaml`) or view models (`*.cs`).
2. **DynamicResource Binding:** Always reference Kestrel tokens using `{DynamicResource Kestrel...Brush}` (never `{StaticResource ...}`) so live switching between **Dark**, **Light**, and **System** themes updates immediately without restarting the app.
3. **WPF-UI Accent Override:** Map WPF-UI's built-in accent resources (`SystemAccentColor`, `SystemAccentColorPrimary`, `SystemAccentColorSecondary`, `SystemAccentColorTertiary`, and `AccentFillColorDefaultBrush`) to the Kestrel primary cerulean/azure values in `ApplicationAccentColorManager.Apply(...)` or within the merged theme dictionaries so native WPF-UI controls (`ToggleSwitch`, `Button Appearance="Primary"`, `Slider`, `NavigationView`) automatically inherit the Kestrel palette.
4. **Preserve Layout:** Do not alter existing margins, paddings, grid/stack layouts, corner radii, window dimensions, or navigation structure when applying this theme.
5. **Typography:** Retain the app's existing typography hierarchy (system `Segoe UI Variable` on Windows 11). Ensure primary and secondary text elements bind to `KestrelTextPrimaryBrush` and `KestrelTextSecondaryBrush`.