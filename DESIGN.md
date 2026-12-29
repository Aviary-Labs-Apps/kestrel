# DESIGN.md — Kestrel

This document defines the visual design system, color palette, typography, and component tokens for **Kestrel**. AI agents implementing or modifying UI code (C# / .NET 11 / **WPF-UI**, `*.xaml`, `Themes/*.xaml`) must treat this file as the single source of truth.

## Brand Icon Assets

| File | Background Surface | Where Used |
|---|---|---|
| `Assets/kestrel.png` | Dark (`#111214`, `#18191C`, dark OS panels) & Light (`#F7F7F8`, `#FFFFFF`, light OS panels) | App window icon, About view logo, system tray |

Do not invent, redraw, or replace this file with inline SVG/Path geometries or emoji. Always preserve aspect ratio.

## 1. Visual Direction

* **Palette Family:** Neutral **graphite/charcoal** surfaces (no blue/navy tint in backgrounds) paired with restrained accents pulled from the Kestrel logo: a **muted steel-cerulean** primary accent, plus **soft cyan**, **dusty indigo**, and **warm amber** reserved strictly for small semantic indicators and status states.
* **Mood:** Calm, native to Windows 11 (Mica/Fluent neutral feel), zero neon glow, zero "blue-on-blue" wash. The UI chrome should stay quiet so content and the logo stand out.
* **Default Theme:** **Dark mode** (`ApplicationTheme.Dark`), with full support for **Light** (`ApplicationTheme.Light`) and **Follow System** via WPF-UI's `ApplicationThemeManager`.
* **Contrast:** All foreground/background and accent/text pairings meet **WCAG AA** contrast requirements in both themes.
* **Layout Constraint:** Preserve the existing application layout, spacing, navigation structure, and control hierarchy. Theme updates should only modify color resources, brushes, and theme dictionaries.

## 2. Color Tokens

| Token (WPF Resource Key) | CSS / Doc Token | Dark *(Default)* | Light | Usage |
|---|---|---|---|---|
| `KestrelBgCanvasBrush` | `bg-canvas` | `#111214` | `#F7F7F8` | Window background (true neutral charcoal in dark) |
| `KestrelBgSurfaceBrush` | `bg-surface` | `#18191C` | `#FFFFFF` | Cards, panels, and grouped settings sections |
| `KestrelBgElevatedBrush` | `bg-elevated` | `#222428` | `#ECEEF0` | Hover states, flyouts, dropdown menus, input tracks |
| `KestrelBorderSubtleBrush` | `border-subtle` | `#2D3035` | `#D8DCE0` | 1px hairlines, card borders, dividers |
| `KestrelTextPrimaryBrush` | `text-primary` | `#EBECEF` | `#181A1D` | Headings, primary values, active labels |
| `KestrelTextSecondaryBrush` | `text-secondary` | `#969BA3` | `#596068` | Helper text, subtitles, inactive labels |
| `KestrelAccentPrimaryBrush` | `accent-primary` | `#4A90D9` | `#1D64B2` | Primary buttons, active toggles, slider fills, selected indicators (restrained cerulean) |
| `KestrelAccentHoverBrush` | `accent-hover` | `#63A3E5` | `#175294` | Interactive hover state on primary accents |
| `KestrelOnAccentBrush` | `on-accent` | `#0B1118` | `#FFFFFF` | Text/icons placed on primary accent fills |
| `KestrelAccentCyanBrush` | `accent-cyan` | `#3BB3B0` | `#0E7C7A` | Small highlight badges or active secondary status (logo wingtip) |
| `KestrelStatusVioletBrush` | `status-violet` | `#7E78C9` | `#554DA6` | Secondary/alternate state indicator (logo lower wing) |
| `KestrelStatusAmberBrush` | `status-amber` | `#D99A4E` | `#9C6214` | Warning, armed threshold, attention indicator (logo beak/crest) |

### Semantic Status Usage
* **Primary / Active / Connected:** `KestrelAccentPrimaryBrush`
* **Secondary / Live / Highlight:** `KestrelAccentCyanBrush`
* **Alternate / Special Mode:** `KestrelStatusVioletBrush`
* **Warning / Threshold / Attention:** `KestrelStatusAmberBrush`

Keep accent colors **sparingly applied** (toggles, primary CTA buttons, active tab underlines, small status dots). Surfaces, cards, headers, and borders must always use neutral tokens.

## 3. WPF-UI Implementation Notes (.NET 11)

1. **Resource Dictionaries:** Define all color and `SolidColorBrush` tokens in dedicated theme dictionaries:
   * `Themes/Colors.Dark.xaml`
   * `Themes/Colors.Light.xaml`
   Keep every hex value centralized in these two files—**never hardcode hex colors** in views (`*.xaml`) or view models (`*.cs`).
2. **DynamicResource Binding:** Always reference Kestrel tokens using `{DynamicResource Kestrel...Brush}` (never `{StaticResource ...}`) so live switching between **Dark**, **Light**, and **System** themes updates immediately without restarting the app.
3. **WPF-UI Accent Override:** Map WPF-UI's built-in accent resources (`SystemAccentColor`, `SystemAccentColorPrimary`, `SystemAccentColorSecondary`, `SystemAccentColorTertiary`, and `AccentFillColorDefaultBrush`) to `KestrelAccentPrimaryBrush`'s color (`#4A90D9` Dark / `#1D64B2` Light) via `ApplicationAccentColorManager.Apply(...)` or merged theme dictionaries so native WPF-UI controls inherit the restrained cerulean accent without tinting window or card surfaces.
4. **Preserve Layout:** Do not alter existing margins, paddings, grid/stack layouts, corner radii, window dimensions, or navigation structure when applying this theme.
5. **Typography:** Retain the app's existing typography hierarchy (system `Segoe UI Variable` on Windows 11). Ensure primary and secondary text elements bind to `KestrelTextPrimaryBrush` and `KestrelTextSecondaryBrush`.