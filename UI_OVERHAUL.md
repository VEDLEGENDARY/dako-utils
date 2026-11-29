# Dako UI/UX Overhaul — Implementation Blueprint

Audience: a coding agent (Codex). Scope: UI/UX only; keep feature logic. Stack: C# / .NET 8 / WPF + WinForms tray, CsWin32, WinRT projections (TFM `net8.0-windows10.0.19041.0`).
Reference: `vorssaint/vorssaint-utils` @ `0f0fdd91eb80` (Swift sources cited as `V:path`). Dako code cited as `D:file`.

> **Convention.** Numbers marked **[src]** are copied from Vorssaint source or Dako code and are authoritative. Numbers marked **[proposed]** are my targets for native-macOS fidelity (no Mac capture was available); tune them against paired captures (§11) and record the final value in `Tokens`.

---

## 0. Inputs and repo state (read first)

- Both repos cloned successfully. `VEDLEGENDARY/dako-utils` remote HEAD = `68286c5` (2026-11-28, *one* commit: "Add Windows installer and release packaging"). 27.7 k lines in `src/Dako`.
- **Not in the pushed repo:** `README.md`/`ROADMAP.md`/`PARITY.md` (used from your uploads), `artifacts/desktop-parity/*`, and any test project. ROADMAP cites "hosted checks" (13–49 per surface) that do not exist in the pushed tree. **Push them**; Task F-9 recreates a minimal harness if they stay local.
- Progress per uploaded PARITY.md: 80 IDs = 61 partial, 11 open, 6 platform, 2 excluded. UI-relevant open IDs: `wallpaper`, `notchAccessories`, `notchLyrics`, `notchQueue`, `notchWatch`, `notchMascot`, `connectedDevices`. Their UI is specified in §6.9/§6.10.
- The 41 PNG/MP4 captures show the *current Dako* UI only (no Mac captures). Findings in §1 are from them plus code.

---

## 1. Audit — what is wrong today

### 1.1 Already good (do not rewrite)
| Area | Evidence |
|---|---|
| Island outline with concave shoulders + bottom radius | `D:DynamicIslandFeature.cs` `AttachedNotchOutline` = port of `V:UI/Notch/NotchView.swift` `NotchShape` (shoulder `min(14,h*.19)`, radius `min(28,h*.34)`, tangent `.55228475`) |
| Island resize springs (width .44/.25 up, .30/0 down; height .38/.22, .26/0; overshoot cap 12) | `D:IslandResizeMotion.cs` ↔ `V:Services/Notch/NotchSupport.swift` `NotchMotion` |
| Spring button lift (hover 1.022, press .965; response .32/.28, damping .75/.70) | `D:IslandButtonMotion.cs` ↔ `V:UI/Notch/NotchComponents.swift` `NotchButtonStyle` |
| PerMonitorV2 DPI, reduce-motion read via `SystemParameters.ClientAreaAnimation` | `app.manifest`, several call sites |
| Appbar reservation, native HMENU menu bridge, Windows-key tap routing | `D:IslandTopBar.cs`, `NativeAppMenu.cs`, `WindowsMenuTap.cs` |

### 1.2 Systemic shortcomings (root causes)
1. **No material.** Zero uses of DWM backdrop / acrylic / Mica (`grep DWMWA|SystemBackdrop|Acrylic` → none). Every panel is flat opaque navy (`#191F2A`/`#F5191F2A`). macOS fidelity is impossible without translucency + blur + specular edge.
2. **Dark-only, static theme.** `ShellTheme.xaml` is one set of `StaticResource` brushes (single `ShellWindow` key; no light dictionary). Windows light/dark, accent color, **Transparency effects off**, **High contrast** are not honored (only `ClientAreaAnimation` and one `HighContrast` check exist).
3. **Palette is blue-navy** (`#11151D…#333E64`). macOS glass is neutral with wallpaper tint; navy makes every surface read as "web app", and selection uses a bespoke lavender (`#B1BFFF`) instead of the system accent.
4. **Menus are WPF `ContextMenu`.** They steal activation (breaks "foreground app keeps focus"), cannot hover-slide between menu-bar menus, have no submenu safe-triangle, no selection blink/fade-out, no shortcut column styling.
5. **Control Center = text-only buttons** (no glyphs, accent-outlined tile, mismatched default-blue slider with off-theme thumb, "Mute" pill). Capture: `control-center-network-and-audio-full-display.png`.
6. **Tray panel = settings form** (checkbox list, three combo boxes, 4 stacked buttons). Vorssaint's panel is a glanceable stack of section cards (`V:UI/MenuPanel/*`: keepAwake, brightness, mixer, system, network, disk, power, fanControl, utilities, controls, toggles, wallpaper). Capture: `tray-panel-utilities-and-footer-close-up.png`.
7. **Switcher** (`D:AppSwitcherFeature.cs` `Create(..., 332, 215)`) renders square-cornered opaque panel, no app-icon badges on cards, no hover close button, selection ring not spring-driven. Reference: panel radius 24, card radius 16, badge 32, selection spring (response .24, damping .82) `V:UI/Switcher/SwitcherView.swift`.
8. **Settings** uses checkboxes and pill buttons; macOS System Settings uses switches, colored-squircle sidebar icons, inset grouped rows, search. Opaque card-on-card look.
9. **Typography/iconography inconsistent**: Segoe UI 13 mixed with `Segoe UI Symbol` and hand-written `Geometry.Parse` icons scattered across 3.8 k-line `DynamicIslandFeature.cs`; no icon registry, no optical sizing.
10. **Layered-window cost.** `OverlayHost.Create(layered:true)` → `AllowsTransparency` (CPU readback per frame, scales with window area). Island window is `ExpandedWidth+108 × ExpandedHeight+64`; command bar/utility windows also layered. Needs a budget + fallback (§9).
11. **God class**: `DynamicIslandFeature.cs` 3827 lines; `IslandTopBar.cs` 1060; `ShellTheme.xaml` 1230. Hard to maintain/theme.
12. **Missing macOS menu-bar ecosystem pieces**: app-menu semantics (Hide/Hide Others/Show All/Quit), Window menu, Help search, status-item model (ordering/hiding/spacing), clock popover/Notification Center, hover-slide between menus, full-screen auto-reveal, Apple-menu power split (Sleep/Restart/Shut Down/Log Out), Force Quit entry.

### 1.3 Opportunities beyond parity
Adaptive bar text from wallpaper luminance; sliding single selection highlight in switcher; inline-expanding Control Center modules; "Help" menu that searches every menu item; screenshot floating thumbnail; hot corners; menu-extra sparklines; theme-aware accent. See §8.

---

## 2. Architecture decisions

| # | Decision | Rationale | Fallback |
|---|---|---|---|
| A1 | **Two window hosts.** `GlassWindow` (non-layered, DWM backdrop, no `AllowsTransparency`) for every rectangular-ish surface; `LayeredWindow` only for Island, radial wheel, shelf drop zone, transparent bar. | Real blur + system shadow at near-zero CPU; layered only where per-pixel alpha shape is unavoidable. | `GlassKind.None` solid plate if Win10 / transparency off / high contrast. |
| A2 | **Corner tiers.** T1 = DWM `ROUND` (fixed 8 px, AA, shadow) for Settings, editors, recorder. T2 = "Rounded glass": DWM `DONOTROUND` + `SetWindowRgn` rounded region (r up to 22) + inner 1 px specular stroke to hide aliasing, used for menus, Control Center, Command Bar, Switcher, tray panel. **Spike S-1 gates T2** (edge quality 125/150/200 %, shadow shape, resize cost). | DWM corner radius cannot be changed; macOS popovers use ~16–22. | If S-1 fails, T2 surfaces use T1 (8 px) with larger inner content radii; no region. |
| A3 | **Tokens-first theme**: `Tokens.xaml` (colors) → brushes via `DynamicResource` only; `ThemeService` swaps values on `UISettings.ColorValuesChanged`, `WM_SETTINGCHANGE("ImmersiveColorSet")`, accessibility changes. Kill `StaticResource` for brushes. | Live light/dark/accent/contrast. | — |
| A4 | **One motion engine** (`Spring`, `SpringDriver`) shared by Island resize, button lift, menus, switcher highlight, Control Center expansion, radial. Velocity-preserving retarget. | Fluidity = interruptibility. Replaces three ad-hoc spring copies. | `ClientAreaAnimation == false` → snap. |
| A5 | **Icons**: `IconRegistry` of frozen `StreamGeometry` (24-grid, 1.5 stroke, round caps), keyed enum; no font glyphs except `Segoe Fluent Icons` for system-standard (chevron, caption buttons). Do **not** ship SF Symbols (license). Source: author or MIT-licensed set (Lucide/Phosphor) converted by script `tools/Icons.ps1`. | Crisp at any DPI, theme-tintable, consistent. | — |
| A6 | **Type**: `Segoe UI Variable Text` ≤ 19 px, `Segoe UI Variable Display` ≥ 20; fallback `Segoe UI`. `TextOptions.TextRenderingMode=Grayscale` + `TextFormattingMode=Ideal` on all glass/layered surfaces (ClearType fringes on translucent backgrounds). | Closest metric match to SF Pro available on Windows. | — |
| A7 | **Menus**: custom `MenuHost` (non-activating, mouse + keyboard via existing `InputHookService`), replacing `ContextMenu` for system menu, app menus, status-item menus. | Needed for hover-slide, safe-triangle, blink, focus retention. | Keep `ContextMenu` for rarely used dialogs. |
| A8 | **Split god classes** under `UI/` folders (§10, F-7). | Maintainability; enables Codex to edit surfaces independently. | — |
| A9 | **Island host spike S-2**: measure layered-window cost on 2560×1600/120 Hz; if p95 frame > 8 ms, evaluate `Windows.UI.Composition` (via `CompositionTarget` in a `WS_EX_NOREDIRECTIONBITMAP` HWND) for the Island shape + content cache. Default stays WPF layered. | Island is the signature surface; protect its fluidity. | Reduce window area (already shrinks after settle) + `BitmapCache` on static content during resize. |

---

## 3. Design system

### 3.1 Color tokens (`Theme/Tokens.Dark.xaml`, `Tokens.Light.xaml`)
Alpha-based, neutral. Values **[proposed]** (tune on captures).

| Token | Dark | Light |
|---|---|---|
| `Glass.Plate` (over acrylic) | `#1C1C1E` @ 0.46 | `#F5F5F7` @ 0.50 |
| `Glass.PlateSolid` (no transparency / high contrast) | `#242426` | `#F2F2F4` |
| `Glass.Edge` (1 px inner specular, top-weighted gradient) | `#FFFFFF` 22 % → 6 % | `#FFFFFF` 70 % → 20 % |
| `Glass.Outline` (outer hairline) | `#000000` 45 % | `#000000` 12 % |
| `Label.Primary` | `#FFFFFF` 90 % | `#000000` 85 % |
| `Label.Secondary` | `#FFFFFF` 55 % | `#000000` 50 % |
| `Label.Tertiary` | `#FFFFFF` 28 % | `#000000` 26 % |
| `Separator` | `#FFFFFF` 12 % | `#000000` 10 % |
| `Fill.Hover` / `Fill.Pressed` / `Fill.Control` | `#FFFFFF` 8 / 14 / 10 % | `#000000` 6 / 11 / 7 % |
| `Accent` | `UISettings` Accent (fallback `#0A84FF`) | same (fallback `#007AFF`) |
| `Accent.Text` | `#FFFFFF` | `#FFFFFF` |
| `Selection.Menu` | `Accent` | `Accent` |
| `Danger/Success/Warning` | `#FF453A/#30D158/#FF9F0A` | `#FF3B30/#34C759/#FF9500` |
| `Island.Body` **[src]** | `#000000` | `#000000` (always) |
| `Island.Tile` **[src]** | white 5–9 % (`NotchControlSurface`) | same |

Accent mode setting: *Windows accent* (default) | *macOS blue*. Menus highlight with solid `Accent` + white text (macOS behavior); selection in lists uses `Accent` @ 22 % fill + 1 px `Accent` @ 60 % stroke.

### 3.2 Geometry, spacing, type
| Token | Value |
|---|---|
| Spacing grid | 2, 4, 6, 8, 12, 16, 20, 24 DIP |
| `Radius.Menu` / `MenuItem` / `Popover` / `Card` / `Control` | 12 / 6 / 20 / 14 / 10 **[proposed]** (Vorssaint uses 9–18 inside the notch **[src]**; Switcher panel 24, card 16, search chip h/2 **[src]**) |
| Continuous corners | Use `Squircle.Create(w,h,r,smoothing:0.6)` (§4.4) for ≥ Card; plain `CornerRadius` for ≤ 8 |
| Bar height | 28 DIP default **[src]**, optional Compact 24 (Island shoulders scale with bar) |
| Type scale (px) | Caption 11 · Body 13 (menu bar, menu items, rows) · Subhead 14 · Title 15 SemiBold · Header 20 Display · Island numerals use tabular figures (`Typography.NumeralAlignment=Tabular`) |
| Icon sizes | 14 (bar/menu), 16 (rows), 20 (tiles), 28–32 (module circles) |
| Hit target | ≥ 28 DIP pointer, ≥ 32 DIP touch |

### 3.3 Motion catalog (`Motion/Springs.cs`)
SwiftUI `Spring(duration:bounce:)` ⇒ `Response = duration`, `Damping = 1 − bounce`. `spring(response:dampingFraction:)` maps 1:1.

| Name | Response / Damping | Use | Source |
|---|---|---|---|
| `IslandGrowW/H` | .44/.75 · .38/.78 | Island grow | **[src]** |
| `IslandShrinkW/H` | .30/1 · .26/1 | Island shrink | **[src]** |
| `IslandSteady` | .50/1 | width fits reading | **[src]** |
| `Press` / `Hover` | .28/.70 · .32/.75 | lift scale .965 / 1.022 | **[src]** |
| `Select` | .24/.82 (switcher), .25/.80 (icon-row) | selection highlight | **[src]** |
| `RadialOpen` | .36/.75 | wheel ring expand, delay | **[src]** |
| `RadialHover` / `RadialWedge` | .24/.72 · .20/.86 | slot highlight / wedge | **[src]** |
| `RadialClose` | easeIn .13 s | | **[src]** |
| `Expand` | .34/.86 | CC module / panel section height | [proposed] |
| `PanelIn` | .30/.88 (+ 8 DIP rise, opacity 0→1 in 90 ms) | popovers | [proposed] |
| Fades | content reveal 450 ms ease-out + 157.5 ms hold (200 ms fade / 50 ms hold on snap) **[src: roadmap]**; category scroll 120 ms; grid scroll 150 ms | | **[src]** |
| Menu open | 90 ms fade + 4 DIP settle, ease-out | | [proposed] |
| Menu select | highlight off 50 ms → on 50 ms → fade 150 ms | macOS blink | [proposed] |

Rules: never animate layout-affecting properties on the UI thread per-frame if a `RenderTransform`/`Opacity` achieves it; Reduce Motion ⇒ replace springs with ≤ 120 ms opacity cross-fades (never zero for state changes).

### 3.4 Accessibility environment (`Theme/Environment.cs`)
Single observable exposing: `IsDark`, `Accent`, `TransparencyOn` (`UISettings.AdvancedEffectsEnabled`), `MotionOn` (`UISettings.AnimationsEnabled` & `SystemParameters.ClientAreaAnimation`), `HighContrast` (`SystemParameters.HighContrast` → use `SystemColors` brushes, 2 px outlines, no glass), `TextScale` (`UISettings.TextScaleFactor`). All components subscribe; no component reads system parameters directly.

---

## 4. Foundation code (critical, implement verbatim then adapt)

### 4.1 `Material/GlassHost.cs`
```csharp
internal enum GlassKind { None, Acrylic, Mica }
internal enum CornerTier { Dwm8, DwmSmall, Region }   // T1, T1-small, T2

internal static class GlassHost
{
    const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33,
              DWMWA_BORDER_COLOR = 34, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    const int SBT_NONE = 1, SBT_MICA = 2, SBT_ACRYLIC = 3 /*transient*/, CORNER_DONOTROUND = 1, CORNER_ROUND = 2, CORNER_SMALL = 3;

    internal static void Apply(Window w, GlassKind kind, CornerTier tier, double radiusDip = 20)
    {
        w.AllowsTransparency = false;              // MUST be set before the HWND exists
        w.WindowStyle = WindowStyle.None; w.Background = Brushes.Transparent;
        w.SourceInitialized += (_, _) => Attach(w, kind, tier, radiusDip);
        if (new WindowInteropHelper(w).Handle != IntPtr.Zero) Attach(w, kind, tier, radiusDip);
    }

    static void Attach(Window w, GlassKind kind, CornerTier tier, double radiusDip)
    {
        var h = new WindowInteropHelper(w).EnsureHandle();
        HwndSource.FromHwnd(h)!.CompositionTarget.BackgroundColor = Colors.Transparent;
        Refresh(w, h, kind, tier);
        // re-apply on theme/transparency change and on size/DPI change (region)
        Environment.Changed += () => w.Dispatcher.BeginInvoke(() => Refresh(w, h, kind, tier));
        if (tier == CornerTier.Region)
            w.SizeChanged += (_, _) => ApplyRegion(w, h, radiusDip);
        w.DpiChanged += (_, _) => ApplyRegion(w, h, radiusDip);
    }

    static void Refresh(Window w, IntPtr h, GlassKind kind, CornerTier tier)
    {
        int dark = Environment.IsDark ? 1 : 0;                   Dwm(h, DWMWA_USE_IMMERSIVE_DARK_MODE, dark);
        var m = new MARGINS { cxLeftWidth = -1, cxRightWidth = -1, cyTopHeight = -1, cyBottomHeight = -1 };
        DwmExtendFrameIntoClientArea(h, ref m);                  // already P/Invoked in IslandTopBar.cs
        bool glass = kind != GlassKind.None && Environment.TransparencyOn && !Environment.HighContrast;
        Dwm(h, DWMWA_SYSTEMBACKDROP_TYPE, glass ? (kind == GlassKind.Mica ? SBT_MICA : SBT_ACRYLIC) : SBT_NONE);
        Dwm(h, DWMWA_WINDOW_CORNER_PREFERENCE, tier switch { CornerTier.Dwm8 => CORNER_ROUND, CornerTier.DwmSmall => CORNER_SMALL, _ => CORNER_DONOTROUND });
        Dwm(h, DWMWA_BORDER_COLOR, unchecked((int)0xFFFFFFFE));  // DWMWA_COLOR_NONE: we draw our own hairline
        w.Resources["Glass.Active"] = glass;                     // templates pick Plate vs PlateSolid
    }

    static void ApplyRegion(Window w, IntPtr h, double radiusDip)
    {
        double s = VisualTreeHelper.GetDpi(w).DpiScaleX;
        int pw = (int)Math.Ceiling(w.ActualWidth * s), ph = (int)Math.Ceiling(w.ActualHeight * s), d = (int)Math.Round(radiusDip * 2 * s);
        SetWindowRgn(h, CreateRoundRectRgn(0, 0, pw + 1, ph + 1, d, d), true);
    }
    // add DwmSetWindowAttribute, DwmExtendFrameIntoClientArea, SetWindowRgn, CreateRoundRectRgn to NativeMethods.txt
}
```
Notes: Acrylic tint is system-controlled — compose `Glass.Plate` as a `Border` fill **above** the backdrop to reach macOS contrast. `DWMSBT_TRANSIENTWINDOW` is required for flyouts and needs Win11 22H2+ (build ≥ 22621); target machine is 26300. On older builds → `GlassKind.None`. Verify the backdrop survives window deactivation for non-activating windows (spike S-1); if it falls back to solid, call `SetForegroundWindow`-free repaint via `DwmFlush` or switch to `ACCENT_ENABLE_ACRYLICBLURBEHIND` through `SetWindowCompositionAttribute` as second path.

`GlassSurface` control (XAML): `Border` stack = backdrop (window) → `Plate` fill (`Glass.Active ? Plate : PlateSolid`) → content → `Edge` stroke (1 px inner, `LinearGradientBrush` top→bottom) → `Outline` (1 px outer). One `ControlTemplate`, reused everywhere.

### 4.2 `Motion/Spring.cs` + `SpringDriver.cs`
```csharp
internal readonly record struct Spring(double Response, double Damping)
{
    public static Spring FromBounce(double duration, double bounce) => new(duration, 1 - bounce);
    public void Advance(ref double x, ref double v, double target, double dt)
    {
        double w = 2 * Math.PI / Response, k = w * w, c = 2 * Damping * w;
        for (double t = 0; t < dt;) { double h = Math.Min(1.0 / 240, dt - t);
            v += (k * (target - x) - c * v) * h; x += v * h; t += h; }     // semi-implicit Euler, stable at w<=~60
    }
}

internal sealed class SpringDriver                     // one per animated scalar
{
    readonly Action<double> apply; readonly Spring spring;
    double x, v, target; bool running; TimeSpan last;
    public SpringDriver(double initial, Spring s, Action<double> apply) { x = target = initial; spring = s; this.apply = apply; }
    public double Value => x;
    public void To(double value, double? velocity = null)           // retarget keeps velocity -> interruptible
    {
        target = value; if (velocity is { } vv) v = vv;
        if (!Environment.MotionOn) { x = value; v = 0; apply(x); return; }
        if (!running) { running = true; last = default; CompositionTarget.Rendering += Tick; }
    }
    void Tick(object? s, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime; double dt = last == default ? 1.0 / 120 : Math.Min((now - last).TotalSeconds, 1.0 / 20); last = now;
        spring.Advance(ref x, ref v, target, dt); apply(x);
        if (Math.Abs(x - target) < .01 && Math.Abs(v) < .05) { x = target; apply(x); running = false; CompositionTarget.Rendering -= Tick; }
    }
}
```
Rules: subscribe to `Rendering` only while active (idle = zero frames); apply through `RenderTransform`/`Opacity`/`Clip` where possible; `Freeze()` all static brushes/geometries. Refactor `IslandButtonMotion.Spring` and `IslandResizeMotion` to consume this (Island keeps its per-axis spring table, but via `SpringDriver`s + shared `ClockGroup` removal; keep its keyframe pre-baking only if S-2 shows driver cost > keyframes).

### 4.3 `Theme/Environment.cs` (skeleton)
```csharp
internal static class Environment {
    static readonly UISettings ui = new();
    public static event Action? Changed;
    public static bool IsDark => !IsLight(ui.GetColorValue(UIColorType.Background));
    public static Color Accent => ui.GetColorValue(UIColorType.Accent) is var c ? Color.FromRgb(c.R, c.G, c.B) : Color.FromRgb(0x0A,0x84,0xFF);
    public static bool TransparencyOn => ui.AdvancedEffectsEnabled;
    public static bool MotionOn => ui.AnimationsEnabled && SystemParameters.ClientAreaAnimation;
    public static bool HighContrast => SystemParameters.HighContrast;
    static Environment() { ui.ColorValuesChanged += (_, _) => Raise(); SystemEvents.UserPreferenceChanged += (_, _) => Raise(); }
    static void Raise() => Application.Current.Dispatcher.BeginInvoke(() => { ThemeService.Rebuild(); Changed?.Invoke(); });
}
```
`ThemeService.Rebuild()` rewrites `Application.Current.Resources[...]` brush entries (new unfrozen `SolidColorBrush` per token, then `Freeze()` — consumers use `DynamicResource`, so replacement propagates). `OverlayHost.ShellBrush(key)` must read `Application.Current.Resources`, not a private dictionary.

### 4.4 `Controls/Squircle.cs`
Continuous-corner rounded rect as `StreamGeometry` (Figma-style smoothing). For each corner with radius `r` and smoothing `s∈[0,1]`: extended arc start offset `p = min((1+s)·r, min(w,h)/2)`; cubic from `(p,0)` with control points `(p·(1−k1),0)`, `(p·(1−k2),0)` toward the arc join point at angle 45° ± … Implement using constants `k1 = 0.1284, k2 = 0.0516` (scaled by `r(1+s)`), arc of radius `r` bridging. Provide `Geometry Create(double w,double h,double r,double s=.6)`; cache by `(w,h,r)`; use for `Clip` on glass surfaces only when T2 region radius ≥ 16 (region itself stays circular).

### 4.5 `Controls/HoverLift` (attached behavior)
Generalize `IslandButtonMotion` → `Motion.Lift.Enabled/Scale/Wash` usable on any `FrameworkElement`: hover scale 1.022 (`Hover` spring), press .965 + opacity .8 (`Press` spring), hover wash `Fill.Hover` radius = element corner radius, disabled opacity .4, keyboard focus ring = 2 px `Accent` @ 70 % outside 1 px gap (macOS full-keyboard-access style). Lift disabled in menus and lists (`Lift.Enabled=false`) — macOS menus never scale.

---

## 5. Component library (`UI/Controls/`)

Every control: states `Rest, Hover, Pressed, Focused(keyboard), Disabled, Selected, HighContrast`; templates use only tokens.

| Control | Spec |
|---|---|
| `GlassSurface` | §4.1; props `Radius`, `Tier`, `Elevation(0–3)` |
| `MenuHost` / `MenuItemView` | §6.2 |
| `IconButton` | 28×28, icon 14, radius 6 (bar) / round 28 (modules); `Lift` optional |
| `Toggle` (switch) | 38×22, knob 18, track Off `Fill.Control` / On `Accent`; knob spring `Press`; label left, switch right |
| `SegmentedControl` | h 24, radius 7, selected thumb slides (spring `Select`) |
| `PopUpButton` | h 24, radius 6, chevron-up-down glyph, opens `MenuHost` list (replaces `ComboBox` styling) |
| `Slider` (macOS "module slider") | track h 22, radius 11, fill white/accent, leading icon inside track, thumb hidden until hover (then 8 px notch), value tooltip; keyboard ±5 %, Shift ±1 %; `IslandLevelSlider`/`MixerSlider` map to this |
| `ModuleTile` | CC tile: 44 circle icon button + title (13 SemiBold) + subtitle (11 secondary); toggled = `Accent` circle, white glyph |
| `Card` / `InsetGroup` | radius 14, rows min-h 36, 1 px separators inset 12; section header 11 caps secondary |
| `Sparkline` | `StreamGeometry` polyline, 1.5 px, last-point dot, gradient fill 12 % → 0, redraw only on sample (1 Hz) |
| `SearchField` | h 28 (Settings) / 50 (Command Bar **[src]**), magnifier, clear button, `Esc` clears then closes |
| `Badge`/`KeyCap` | shortcut glyph chips (`Ctrl`, `Alt`, `⇧`→`Shift`); render Windows names, not mac glyphs, except in Vorssaint-parity presets |
| `Hairline` | 1 *device* pixel via `SnapsToDevicePixels` + `UseLayoutRounding` |

---

## 6. Surface specifications (menu-bar ecosystem first)

For each: Reference → Windows spec → States → Motion → Files → Acceptance IDs (see §11).

### 6.1 Menu bar (top bar) — `D:IslandTopBar.cs` → split `UI/MenuBar/*`
Reference: macOS menu bar (left: system + app menus; right: status items; center: notch/Island).
- **Styles** (`Settings ▸ Desktop ▸ Menu bar`): *Glass* (acrylic + plate, default), *Transparent* (layered, near-zero alpha `#01000000` for hit-testing, adaptive text), *Solid*.
- **Adaptive text (Transparent):** on wallpaper/display change, sample the bar rect of the wallpaper (`IDesktopWallpaper::GetWallpaper` → decode strip → mean relative luminance, 256-sample grid). L > 0.55 ⇒ dark text, else light; crossfade 200 ms. Recompute on `WM_SETTINGCHANGE(SPI_SETDESKWALLPAPER)`, `WM_DISPLAYCHANGE`, slideshow tick. Also exposes `Environment.BarIsLight` for status glyphs.
- **Layout:** height 28 **[src]** (Compact 24); left padding 10; items 13 px; each menu title button padding `8,0`, hover/open fill rounded rect radius 5 `Fill.Pressed` (menu open: `Accent`-tinted 24 %) — **no per-item border**. App name SemiBold. Gap between status items 10; glyph 16.
- **Right status items (ordered, user-reorderable with Alt-drag, hide via context menu):** Control Center, Wi-Fi/Network, Battery (+% option), Volume, Bluetooth(opt), Keyboard layout(opt), Dako monitors (CPU/GPU/Mem/Net/Disk/Power as 28-px sparkline or numeric, from `SystemMonitorFeature`), Search (opens Command Bar), Clock. Spec: `StatusItem { Id, Order, Visible, Glyph, Text, Tooltip, Click→Popover/Menu }`; persisted in `SettingsStore`.
- **Clock:** `ddd MMM d  h:mm tt` (locale pattern from `CultureInfo`; setting for seconds, 24 h, day-of-week, flashing separators off). Click → Notification Center (§6.6).
- **Hover-slide:** while any bar menu is open, moving over another menu title opens it instantly (no animation on the old one) — requirement for `MenuHost`.
- **Fullscreen:** hide when foreground is true fullscreen (existing bounds rule); reveal when pointer rests on top edge 250 ms: bar slides 28 DIP down with `PanelIn`; hides 600 ms after leave. Appbar reservation released while hidden.
- **Reserve/restore:** unchanged contract (see ROADMAP #6); add monitor-reconnect re-register.
- **A11y:** UIA `ToolBar` with `MenuItem` children; `F10`/`Alt` focus bar; arrow traversal; Narrator names "System menu", "<App> menu".
Acceptance: MB-1…MB-8.

### 6.2 `MenuHost` — the shared menu engine (`UI/Menus/`)
Model:
```csharp
record MenuEntry(string? Title, MenuKind Kind /*Item|Separator|Header|Check|Radio*/, IconKey? Icon, string? Shortcut,
                 bool Enabled, bool Checked, IReadOnlyList<MenuEntry>? Submenu, Action? Invoke, Func<bool>? StillValid);
```
Behavior (all **[proposed]** except where noted):
- Window: `GlassSurface` T2, radius 12, padding 5 vertical / 5 horizontal; non-activating (`WS_EX_NOACTIVATE|TOOLWINDOW`), never takes foreground → `NativeAppMenu.Invoke(owner,…)` keeps working. Input via `InputHookService` (mouse capture + keyboard while open); outside click dismisses (the ROADMAP-noted untested "outside-click" gap is closed here by the mouse hook, not by UI automation).
- Item: h 24, text 13, left check column 18 (✓ glyph), icon column optional 16, right shortcut column (secondary, right-aligned, min gap 24), submenu chevron 10. Highlight = rounded rect radius 6, `Selection.Menu` solid, text/icons/shortcut turn white. Disabled = `Label.Tertiary`.
- Separator: 1 px `Separator`, margin `6,4`. Header: 11 px secondary, h 22.
- Width: content-fit, min 200, max 420, `MiddleEllipsisText` for long titles **[src: D]**.
- Keyboard: ↑/↓ with wrap, Home/End, ←/→ (bar: switch menu; submenu open/close), Enter/Space invoke, Esc close one level, type-ahead (prefix, 700 ms buffer), `Alt+accelerator` underline mnemonics if the native HMENU has `&`.
- Submenu: open after 180 ms hover (immediately on →/Enter); close 250 ms after leaving unless pointer moves inside the **safe triangle** (cone from last pointer position to submenu's near edge); placed right (flip left if no room), overlap 4 DIP.
- Motion: open = 90 ms fade + 4 DIP settle; selection = blink (off 50 / on 50 ms) then 150 ms fade-out; submenus 70 ms fade; Reduce Motion ⇒ none.
- Scroll: when taller than work area − 24, chevron scroll bands at top/bottom (hover auto-scroll 120 DIP/s), mouse wheel supported.
Files: `MenuHost.cs`, `MenuModel.cs`, `MenuItemView.xaml`, `MenuSafeTriangle.cs`; replace `ContextMenu` use in `IslandTopBar.cs` (`ToggleSystemMenu`, `ShowAppMenu`, `CreateNativeMenu`), `ShellTheme.xaml` styles `SystemMenu*` removed.

### 6.3 System (Apple) menu → "Windows menu"
Order (macOS Apple menu parity; groups separated):
1. About This PC (opens Settings ▸ System ▸ About; Dako also shows a compact "About" sheet: device, Windows build, uptime — optional)
2. System Settings… (`ms-settings:`)
3. Microsoft Store… *(new)* (`ms-windows-store:`)
4. — Recent Items ▸ (submenu: Applications / Documents / Folders sections, "Clear Menu") **[src: D tracked Recent]**
5. — Force Quit… (opens Quit Apps picker; `Alt+Ctrl+Esc` hint; Task Manager entry moves into it as last row "Task Manager…")
6. — Sleep · Restart… · Shut Down… *(split, each with confirmation dialog glass card: "Are you sure?" + 1 min countdown only for Shut Down/Restart)*
7. — Lock Screen (`Win+L` hint) · Sign Out <user>…
Plus Dako: "Dako Settings…" **above** Store, accent-free. Disabled states: Sleep hidden if `SetSuspendState` unsupported (modern standby: label "Sleep" still works).
Placement: anchored below button, left-aligned to button, 4 DIP gap; active-display. Captures: `system-menu-*.png` (current rectangular list lacks hover accent, shortcut column, icons-free is correct).
Windows-key tap (`WindowsMenuTap.cs`) opens it with keyboard focus on first item.

### 6.4 App menu & foreground-app menus
- **App menu** (bold name = `ProcessDescription`): About <App> (opens process's `ProductName/Version` in a compact sheet; disabled if no version), Settings… (send `Ctrl+,` — enabled only if the app's HMENU/UIA exposes it; otherwise hidden), Services ▸ (hidden), **Hide <App>** (minimize all top-level windows of process; remembers for **Show All**), **Hide Others** (minimize all other apps' windows except Dako; undo toast), **Show All**, **Quit <App>** (`D:QuitAppsFeature` graceful close; honors `QuitProtection`).
- **Native menus** (File, Edit, …): keep `NativeAppMenu` HMENU path. Gaps to implement:
  1. **UIA fallback** for apps without HMENU (WinUI, UWP, Chromium/Electron when accessibility on): walk `UIA_MenuBarControlTypeId` / `MenuItem` tree with `IUIAutomation` (cache request: Name, ControlType, ExpandCollapseState, AcceleratorKey, IsEnabled); expand lazily on open; invoke via `InvokePattern`. Time budget 150 ms; cache per window handle; invalidate on focus change.
  2. **Custom-chrome apps** (no menu at all): synthesize **Window**, **View** (Zoom In/Out `Ctrl+±`, Full Screen `F11`), **Edit** (Undo/Redo/Cut/Copy/Paste/Select All via `SendInput`) menus with a trailing disabled hint "Standard commands" — clearly marked as generic.
  3. **Window menu** (always present, ours): Minimize, Zoom (maximize/restore), Move to <Display> ▸, Tile Left / Right / Top / Bottom (reuse `WindowLayoutFeature`), Center, Bring All to Front, then window list with ✓ on front window.
  4. **Help menu with search** *(creative)*: first row is a `SearchField`; typing filters **all** menu items of the active app (flattened path "Edit ▸ Find ▸ Find Next") and runs the chosen command — macOS Help-search parity.
- State refresh: `IsCurrent` revalidation before invoke **[src: D]**; disabled/checked state refreshed on menu open (`WM_INITMENUPOPUP` equivalent: send to owner when opening a top-level native menu).
Files: `UI/MenuBar/AppMenuModel.cs`, `UiaMenuProvider.cs`, `WindowMenu.cs`, `HelpSearch.cs`.

### 6.5 Control Center — `D:IslandTopBar.cs` (`Dako Control Center`, line ~643) → `UI/ControlCenter/*`
Window: `GlassSurface` T2, width 336 **[proposed]**, radius 20, padding 12, gap 8; anchored under status item, right-aligned to bar edge − 8; `PanelIn`.
Layout (modules radius 14, fill `Fill.Control`, no border):
```
┌ Connectivity (2 rows, 60% width) ┐ ┌ Focus tile ┐
│ ◉ Wi-Fi        Home-5G           │ ├────────────┤
│ ◉ Bluetooth    On                │ │ Dark Mode | Night Light (2 round tiles)
│ ◉ Hotspot/Airplane  Off          │ └────────────┘
├ Display ─ [☀ ═══════════○     ] (module slider, full width)
├ Sound   ─ [🔊 ═══════○        ] ⌄ (output device chevron)
├ Now Playing (cover 40, title, transport) — shown only when SMTC session active
└ [Keep Awake] [Power Mode] [Capture] [Cast]   (4 small tiles) + footer "Sound Settings…"
```
- Toggle backends: Wi-Fi/Bluetooth/Airplane = `Windows.Devices.Radios` (`Radio.SetStateAsync`; request `RadioAccessStatus`), Hotspot = `NetworkOperatorTetheringManager`, Dark Mode = registry `AppsUseLightTheme`/`SystemUsesLightTheme` + broadcast `WM_SETTINGCHANGE "ImmersiveColorSet"`, Night Light/Focus = **open `ms-settings:nightlight` / `ms-settings:quietmomentshome`** (no stable public API; do not write CloudStore blobs), Power Mode = `PowerSetActiveOverlayScheme` (powrprof), Cast = `ms-settings-connectabledevices:devicediscovery`, Keep Awake = `KeepAwakeFeature`, Display = `DisplaysFeature`/`DisplayBrightness`, Sound = `AudioService`.
- **Inline expansion:** clicking a module's chevron (or the tile title) expands it in place (`Expand` spring on height; other modules push down; panel height animates; max 70 % work-area height with scroll): Wi-Fi → network list (SSID, signal glyph, lock, connect via `WlanClient`… fallback `ms-availablenetworks:`), Bluetooth → paired devices with battery, Sound → output list (`AudioEndpointPolicy`) + input, Display → Night light/resolution shortcuts.
- States: tile `Off` (Fill.Control, glyph primary), `On` (Accent circle, white glyph), `Busy` (spinner), `Unavailable` (tertiary + tooltip "Not supported on this PC"), `Error` (inline row).
- Close: Esc, outside click, losing foreground to another app (200 ms grace).
Acceptance: CC-1…CC-6.

### 6.6 Clock popover / Notification Center — new `UI/NotificationCenter/*`
Right-edge panel 360 DIP wide, full work-area height − 16, slides in from right (`PanelIn`, 8→0 DIP rise replaced by 24 DIP x-slide), T2 glass radius 20.
Content (scroll): **Notifications** grouped per app (collapsed stacks of > 3; swipe/× to clear; source `D:IslandNotifications.cs` — requires packaged identity; empty state "No notifications"), **Calendar widget** (month grid from `IslandCalendarMonthGrid.cs`, event dots, agenda below from `IslandCalendar`), **Widgets row** (Timer, Now Playing, Monitor mini-graphs, Keep Awake) as 2-col grid of `Card`s; **Edit Widgets** later.
Open: clock click or `Win+N` interception (do not hijack `Win+N` by default; setting). Close: Esc/outside/another panel.

### 6.7 Command Bar (Spotlight) — `D:CommandBarView.xaml(.cs)`, `QuickToolsFeature.cs`
Reference: `V:UI/CommandBar/CommandBarView.swift` — width **560**, field **50**, list ceiling **452**, category reveal **120 ms ease-out**.
- Window: `GlassSurface` T2, radius 20; centered horizontally on active display, top at 22 % of work height; `PanelIn` (scale .985→1 + fade 90 ms).
- Collapsed mode = field only (**[src]** "compact 50-DIP field", `Start with just the search field`).
- Row (h 40, radius 10): icon 28 (real shell icon via `IShellItemImageFactory` 56 px for apps/files; glyph tile for commands), title 13, secondary 11 (path/kind) ellipsized, right: kind label + ⏎ hint on selected. Selected = `Accent` @ 22 % + stroke (**not** the lavender `ShellSelection`) *or* solid accent in "macOS menu style" setting.
- Category chips (existing `Chip` style): fix to `Fill.Control`, selected `Accent` text. Footer: result count left; hints `↑↓ Select · ⏎ Run · Esc Back` right as `KeyCap`s **[src: capture]**.
- Additions: *ghost completion* (grey suffix of top app result, Tab accepts), calculator result row large (24 px) with `Ctrl+C` copy + unit/currency parsing from `CommandMath.cs`, quick actions row for selected app (Open, Reveal, Run as admin `Ctrl+Shift+⏎`), result list virtualization (`VirtualizingStackPanel`, recycle), icons loaded async with 300-item LRU cache, debounce 60 ms, cancel stale queries.
- Keyboard selection persists under a stationary pointer **[src: ROADMAP]**; pointer must move > 2 DIP to take selection.
Acceptance: CB-1…CB-6.

### 6.8 App Switcher — `D:AppSwitcherFeature.cs`, `SwitcherCard.cs`, `WindowPreview.cs`, `SwitcherList.cs`
Reference: `V:UI/Switcher/SwitcherView.swift`.
- Panel: `GlassSurface` T2 radius **24**; padding 16; search chip h 32 (radius h/2) + display filter chip; grid cards **288×214 DIP, spacing 12, balanced columns** **[src: ROADMAP]**; max width 90 % of display, rows scroll with **150 ms** ease-out.
- Card: radius **16**, preview via DWM thumbnail (`D:WindowPreview.cs`) clipped to radius 10 with 1 px inner hairline; **app icon badge 32 DIP** bottom-left overlapping preview by 8 **[src: appBadgeSize 32, inset 9.4 %]**; title 13 SemiBold + subtitle 11 (process/desktop); hover shows **close button** (18 DIP, top-left, fade 120 ms) and `Q`/middle-click quits; minimized windows dimmed 70 %.
- Selection: a **single sliding highlight** (Border, radius 18, `Accent` 2 px stroke + 16 % fill) driven by `SpringDriver` `Select` (.24/.82) over card rects; shows on pointer hover only after pointer motion. Wraparound uses the shorter direction with a 60 ms fade on teleport.
- Icon-only mode **[src]**: row of 64 DIP squircle icons (`side = 64`), radius 18/15/22 per state, hint pill.
- Behavior: Alt release activates; `Tab/Shift+Tab/←/→/↑/↓`, `` ` `` cycles windows of the same app, `Esc` cancels, typing searches. Foreground handoff verified per ROADMAP #2.
- Position: centered on active display (fix: current capture sits right/low of center).
Acceptance: SW-1…SW-6.

### 6.9 Dynamic Island — `D:DynamicIslandFeature.cs` (+ `Island*.cs`)
Reference: `V:UI/Notch/*`, `NotchLayout` constants **[src]** (header 36, content 180/264/320, card 80/68, shortcut 76×74, tool 76×72, section tile 92×86, music width 344, timer ruler 82, clipboard card 104/52).
Keep geometry/motion. Deltas:
1. **Arrival blur + scale** (ROADMAP #4): content enters with `ScaleTransform .96→1` + `BlurEffect` 8→0 px over the 450 ms reveal; apply `BlurEffect` only during the first 180 ms (GPU-cost), snap states use 200 ms fade.
2. **Surface fidelity:** `Island.Body` pure black, tiles `NotchControlSurface` (fill white 5 %, hover 9 %, stroke white 6 %, radius per table), 1 px top edge removed so shoulders merge with the bar in all bar styles; optional outline 2 px **[src]**.
3. **Capsule mode** exists in code (`capsule` hits in `DynamicIslandFeature.cs`) — verify it matches `NotchLayout.capsulePath` (20-DIP bar, margin 2 **[src]**) when the display has no camera/notch (all PCs): make Capsule the *default* for non-notch hardware and document in Settings.
4. **Section views:** consolidate repeated tile/button styles into `IslandTile` (radius 14) / `IslandButton` (radius 9–10) / `IslandRow` (radius 11) using tokens; remove ~30 inline `Geometry.Parse` icons into `IconRegistry`.
5. **Missing modules (PARITY open):**
   - `notchAccessories` — compact notice 36 DIP strip: device glyph + name + battery ring; sources: `Windows.Devices.Enumeration.DeviceWatcher` (Bluetooth/HID containers) for connect/disconnect, battery from device property `{104EA319-6EE2-4701-BD47-8DDBF425BBE5} 2` (Bluetooth battery %; verify per device) and HID battery via `Windows.Devices.Power`/`GATT Battery Service 0x180F`. Low battery (≤ 20 %) red ring + 6 s notice, charging bolt.
   - `notchLyrics` — synced lyrics view under Now Playing using LRC from **LRCLIB** (open API, no key; cache by artist/title/duration in `%LOCALAPPDATA%`), 3-line window with active line 17 px / others 13 px 45 %, scroll spring `Expand`; opt-in network toggle.
   - `notchQueue` — SMTC has no queue; implement for providers exposing one (Spotify Web API opt-in); otherwise hide control. Mark deferred.
   - `notchMascot` — see §8 item 10 (optional, after P3).
   - `notchWatch` — region watcher with `Windows.Graphics.Capture` + 4×4 downsample diff at 2 Hz; island compact shows eye glyph + state (idle/changed/settled); P3.
   - `connectedDevices` — `System` section "Devices" card list (audio, camera, displays, BT, USB storage) with eject action; shares code with accessories.
6. **Hover/open**: pointer must enter the notch rect **or** the 1 px top-edge strip; open delay 250 ms, close 180 ms **[src: settings defaults]**; mouse-leave while dragging disabled.
7. **Fullscreen/mixed-display suppression** per ROADMAP #4; interruption: reversal must continue from drawn size + velocity (already so).
8. **Perf:** shrink window after settle **[src]**; `CacheMode=BitmapCache` on static sections during resize; stop `Rendering` handlers when collapsed.
Acceptance: IS-1…IS-8.

### 6.10 Tray "Menu Panel" — `D:TrayApp.cs` → `UI/MenuPanel/*`
Reference: `V:UI/MenuPanel/*` (sections list in §1.2-6). Replace the settings-form with glanceable sections.
- Window: `GlassSurface` T2 radius 20, width 332 **[src: D]** (compact 296), max height 80 % work area, anchored to tray icon (existing centered-at-anchor logic) with `PanelIn`.
- Header: title "Dako" 15 SemiBold left; right: Settings gear `IconButton`, Quit (⏻) `IconButton`; tab strip → **icon segmented control** only if > 1 page (Utilities | Monitor | Controls) — keep current selected-tab focus & per-section scroll **[src: ROADMAP]**.
- Sections (order persisted, `FeatureRegistry`-driven, built on demand **[src]**): each a `Card` with header (icon 16 + title 13 SemiBold + collapse chevron, `Expand` spring) and content:
  - **Keep Awake**: segmented durations (Off/30m/1h/2h/∞) + end-time picker.
  - **Brightness**: module slider per display.
  - **Mixer**: master slider + app rows (icon 20, name, slider 96, mute) with output `PopUpButton`.
  - **System/Network/Disk/Power**: sparkline cards 2-col (CPU/GPU, Mem/Net, Disk/Power), tap → detail (`IslandMetricDetailView` reused), per-process rows.
  - **Utilities**: 4-col icon tile grid (Capture, Media Tools, Disk Images, Clipboard, Snippets, Scratchpad, Port Manager, Cleaner…) 64×64 tiles radius 14, label 11.
  - **Quick toggles**: round tiles (Dark mode, Desktop icons, Hidden files, …) accent when on.
  - **Wallpaper** (open ID `wallpaper`): thumbnail strip of `%WINDIR%\Web\Wallpaper` + user folder (`IDesktopWallpaper::SetWallpaper` per monitor), 72×44 thumbs radius 8, hover zoom 1.04, click applies with 200 ms cross-fade preview.
- **Move the toggles currently shown** (compact island, show top bar, "Show recent Codex activity" etc.) **to Settings ▸ Desktop**; the panel never shows form checkboxes.
Acceptance: TP-1…TP-5.

### 6.11 Quick Panel & Radial Menu — `D:QuickToolsFeature.cs`, `RadialProfiles.cs`
- **Quick Panel**: glass 560×(auto ≤ 452), search field 50 **[src]**, favorites as 76×76 tiles (radius 14), clipboard/launcher segments; same engine as Command Bar.
- **Radial** **[src]**: wheel diameter 300, ring radius 112, dead zone 40; slots 56 DIP circles radius via `Fill.Control` + glass ring; wedge highlight (`RadialWedge` spring) between inner `deadZone` and outer `ø/2−4`; hub shows label with 140 ms cross-fade; pagination dots below (close-up capture shows buttons; use 6 DIP dots, active = accent). Open: ring scales from `deadZone·0.2` to `ringRadius` with `RadialOpen` (.36/.75, delay), close easeIn .13 s. Layered window, click-through except slots; wheel placed under pointer, clamped to work area (± 8 DIP).

### 6.12 Settings — `D:TrayApp.cs` (settings window), `UtilityUi.cs`
Reference: macOS System Settings.
- Window: T1 + `GlassKind.Mica`, 880×620 default, min 720×520, custom caption (WindowChrome, 32 DIP caption buttons with Windows hover/pressed colors, close hover `#C42B1C`).
- Sidebar 232: top `SearchField` (searches rows across pages; results highlight the row with accent flash 600 ms), items h 32 radius 8 with **colored squircle icon 22 DIP (radius 6)** (General gray, Features blue, Permissions green, Shortcuts orange, Displays/Island purple, Sound red, Input teal…), selected = `Accent` @ 22 %.
- Page: title Header 20 at top (non-scrolling), content `InsetGroup`s, rows h 36–44: label left, detail secondary below label (11), control right (`Toggle`, `PopUpButton`, `SegmentedControl`, `Slider`, button). Replace `CheckBox` styles (`ShellCheck`) with `Toggle` except multi-select lists.
- Feature catalog page: presets as `SegmentedControl`; rows with module icon, name, ID-based status badge (Partial/Open per PARITY is **dev-only**, hidden in release), toggle at right; filters as pill chips; empty state illustration (glyph 48, secondary text).
- Shortcuts page: row = name + `KeyCap` combination + "Record…" button; record mode shows pulsing accent ring; conflict inline warning; "Reset" per row and global.
- Permissions page: status dot (green/amber/red) + action button deep-linking `ms-settings:`.
- All four languages (`Strings*.resx`) must not clip at +30 % length; use `TextTrimming` with tooltip and wrap in rows.

### 6.13 Capture & editor — `D:CaptureFeature.cs`, `ScreenshotEditor.cs`, `ScreenSelection.cs`, `DesktopRecording.cs`
- **Capture toolbar** (macOS ⇧⌘5 parity): floating glass pill bottom-center (h 44, radius 22): [Entire Screen][Window][Selection] | [Record Screen][Record Selection] | **Options ▾** (timer 0/5/10, save-to, mouse pointer, microphone) | **Capture** (accent button). Region selection overlay: dim 35 %, crosshair, live size label chip, 8 resize handles 10 DIP, move by drag inside, `Space` toggles move, `Shift` square, magnifier loupe for color picker (existing).
- **Floating thumbnail** *(macOS microinteraction)*: after capture, 160×100 card slides in from bottom-right (`PanelIn` x-slide 40 DIP, 250 ms), holds 5 s (pause on hover), swipe-right/× dismisses, click opens editor, drag exports file, context menu (Copy, Save, Edit, Delete). Stack up to 3.
- **Editor**: Mica window; top glass toolbar pill (radius 16, h 40): select, rect, ellipse, arrow, line, pen, highlighter, text, blur/pixelate, number, crop | stroke/color popover (8 swatches + system picker) | undo/redo | share/copy/save. Canvas on `Glass.PlateSolid` darker, checker for transparency, zoom (Ctrl+wheel, spring-eased 120 ms), shapes snap to 45° with Shift. Close with unsaved edits → confirmation sheet (ROADMAP #5 gap).
- **Recorder chrome**: pill with timer (tabular), pause/stop, region frame with 2 px accent border (excluded from capture via `SetWindowDisplayAffinity` **[src: D]**).

### 6.14 Overlays & HUDs
- **Volume/Brightness/Mic/Keep-Awake HUD** via Island alert (`V:UI/Notch/NotchIslandAlert.swift`) — compact level bar 120×4 + glyph, 1.6 s; coexists with native OSD (do not suppress native).
- **Quit protection** confirmation (`D:QuitProtectionFeature.cs` 270×57): glass pill with progress ring around ⌘Q-style label, 1 DIP accent stroke fills over hold duration.
- **Toasts** inside Island only; no custom Windows toast clones.

---

## 7. Windows limitations and best-feasible alternatives

| macOS feature | Limitation on Windows | Alternative in this blueprint |
|---|---|---|
| Global menu bar owned by OS | Apps own their windows' menus | Appbar reservation + HMENU/UIA bridge + generic menus (§6.4) |
| Liquid Glass / vibrancy | No public API for refraction; DWM acrylic tint not adjustable | DWM acrylic + token plate + specular edge (§4.1); user toggle for opacity plate |
| Continuous corner radius on windows | DWM radius fixed 8 px | Tier T2 region (spike S-1), else 8 px |
| Per-pixel alpha + blur together | Layered windows don't get DWM backdrop | Layered only for solid-black Island / radial; glass uses non-layered |
| Menu extras from other apps | Tray overflow not enumerable reliably | Not mirrored; Dako provides its own status items; document |
| Night Light / Focus toggles | No public API | Deep-link `ms-settings:` (never write CloudStore blobs) |
| Three-finger middle-click, lyrics queue, XDR brightness, fan control | Hardware/provider specific | Stay `Platform`/`Open` per PARITY; no UI placeholder shown |
| Spaces / Mission Control | Virtual desktop APIs undocumented | Use existing `VirtualDesktopService`; no custom overview |
| Hiding the Windows taskbar | Shell owns it | Optional "Auto-hide taskbar" toggle via `SHAppBarMessage(ABM_SETSTATE)` and reservation recompute |
| Spotlight index | Windows Search APIs only | Existing Start Menu/AppsFolder/Windows Search merge |
| Win+N / Win-key hijack | Reserved shortcuts | Only bare Win tap (existing) and opt-in `Win+N`; never block native combos |

---

## 8. Creative improvements (all optional, default off unless stated)
1. **Adaptive bar text** from wallpaper luminance (default on in Transparent style).
2. **Sliding switcher highlight** (default on).
3. **Help-menu search** across all native menu items (default on).
4. **Menu-extra sparklines** for CPU/Net with 1 Hz redraw (opt-in).
5. **Hot corners** (4 corners, 250 ms dwell, actions: Task View, Show Desktop, Command Bar, Lock, Start Screensaver, Quit-protection toggle) — macOS parity feature; corner glyph pulse feedback.
6. **Accent-aware wallpaper tint**: Island *capsule* optional 1 px edge tinted with album-art dominant color while playing (existing `IslandColorTransition`).
7. **Menu preview pane** in Recent Items (thumbnail of document/folder on hover, 160 DIP card).
8. **Per-monitor bars** (secondary displays show bar with clock + app menus only, mirrors macOS "Displays have separate Spaces").
9. **Live Settings search with row flash** (6.12).
10. **Mascot** (`notchMascot`): 24-DIP vector companion in compact Island: idle breathing (3 s sine, 1.5 % scale), blink every 4–7 s, reacts to downloads/timer/low battery; Reduce Motion ⇒ static pose. Ship last.
11. **Command Bar "Ask"** row (if Claude/LLM provider configured) — out of scope here; reserve row kind.
12. **Haptic-like sound cues** (optional, off): subtle 20 ms click on toggle (system sound only), never custom audio files.

---

## 9. Performance and resource budget (enforced in QA)
| Metric | Budget |
|---|---|
| Idle CPU (all features enabled, nothing visible) | ≤ 0.5 % of one core; **zero** `CompositionTarget.Rendering` subscribers; sampler timers ≥ 1 s, paused on lock/sleep |
| Private bytes idle | ≤ 160 MB; working set growth after 50 open/close cycles of every surface ≤ 10 MB |
| Island expand/collapse @ 120 Hz, 2560×1600 | p95 frame time ≤ 8.3 ms, ≤ 2 % dropped; @ 60 Hz p95 ≤ 16.6 ms |
| Menu/popover open | first frame ≤ 50 ms after trigger (pre-warm windows: create hidden, `Show()` only; keep 1 pooled `MenuHost` window) |
| Command Bar keystroke → result update | ≤ 80 ms p95 over 5 k indexed items |
| Switcher open (10 windows) | ≤ 120 ms to first paint, thumbnails fill ≤ 250 ms |
| Layered window area | ≤ content + 64 DIP; shrink within 50 ms after settle |
Techniques: freeze Freezables; `RenderOptions.BitmapScalingMode=HighQuality` only on cover art; `BitmapCache` (`RenderAtScale=1`) for static Island sections during resize; virtualize lists; async icon/thumbnail loading with LRU; avoid `DropShadowEffect` on animated elements (use pre-rendered shadow `Border` with blur radius baked via `DrawingBrush`); avoid per-frame allocations in `SpringDriver`; `UseLayoutRounding`/`SnapsToDevicePixels` on hairlines.

---

## 10. Prioritized task plan (file-specific)

Legend: **P0** foundation/blocking, **P1** menu-bar ecosystem, **P2** search/switch/panel, **P3** utilities/polish. Each task = one PR-sized unit; `Done when` references §11 IDs.

### P0 — Foundation
| ID | Task | Files | Done when |
|---|---|---|---|
| F-1 | Add `Environment` + `ThemeService`; convert all brush `StaticResource` → `DynamicResource`; create `Tokens.Dark/Light.xaml`; make `OverlayHost.ShellBrush` read Application resources; delete navy palette keys | `Theme/*`, `ShellTheme.xaml`, `OverlayHost.cs` | TH-1…TH-4 |
| F-2 | `GlassHost` + `GlassSurface`; **Spike S-1** (T2 region quality; backdrop when inactive; shadow) → write decision in `docs/spike-s1.md` | `Material/*`, `NativeMethods.txt` (+`DwmSetWindowAttribute`, `DwmExtendFrameIntoClientArea`, `SetWindowRgn`, `CreateRoundRectRgn`) | GL-1…GL-4 |
| F-3 | `Spring`/`SpringDriver`; migrate `IslandButtonMotion` and radial/switcher selection; keep Island resize keyframes unless S-2 says otherwise | `Motion/*`, `IslandButtonMotion.cs` | MO-1, MO-2 |
| F-4 | `IconRegistry` + `tools/Icons.ps1`; migrate Island/top-bar/tray icons off inline `Geometry.Parse` | `Icons/*`, `DynamicIslandFeature.cs`, `IslandTopBar.cs` | IC-1 |
| F-5 | Controls: `Toggle`, `SegmentedControl`, `PopUpButton`, `Slider`, `ModuleTile`, `Card`, `KeyCap`, `SearchField`, `Sparkline`, `Lift` | `UI/Controls/*` | CT-1…CT-3 |
| F-6 | `MenuHost` + model + safe-triangle + keyboard (6.2); swap system menu to it | `UI/Menus/*`, `IslandTopBar.cs` | MN-1…MN-8 |
| F-7 | Split `DynamicIslandFeature.cs` into `UI/Island/{Host,Shape,Sections/*,Compact/*}.cs` (pure move, no behavior change, build green each step); split `IslandTopBar.cs` into `UI/MenuBar/*` | listed | build + existing behavior unchanged |
| F-8 | **Spike S-2** Island host cost on 120 Hz; decision doc | harness | numbers in `docs/spike-s2.md` |
| F-9 | Test + capture harness (§11.1): `--fixture <surface>` CLI in `Program.cs`, `tests/Dako.UiTests`, `tools/Capture-Surface.ps1`, `tools/Compare-Paired.ps1` | listed | harness runs in CI-less local mode |

### P1 — Menu-bar ecosystem
| ID | Task | Files | Done when |
|---|---|---|---|
| M-1 | Menu bar restyle: Glass/Transparent/Solid styles, adaptive text, status-item model + reorder/hide, clock format, hover-slide | `UI/MenuBar/*`, `SettingsStore.cs` | MB-1…MB-5 |
| M-2 | System menu parity (6.3) incl. confirmation sheets, Recent Items preview | `UI/MenuBar/SystemMenu.cs` | MN-4, MB-6 |
| M-3 | App menu, Window menu, Help search, UIA fallback, generic menus (6.4) | `UI/MenuBar/AppMenuModel.cs`, `UiaMenuProvider.cs`, `WindowMenu.cs`, `HelpSearch.cs`, `NativeAppMenu.cs`, `WindowMenuCommands.cs` | MB-7 |
| M-4 | Control Center rebuild (6.5) with inline expansion + radio/hotspot/power backends | `UI/ControlCenter/*`, `AudioService.cs`, `DisplayBrightness.cs`, `QuickToggles.cs` | CC-1…CC-6 |
| M-5 | Notification Center panel (6.6) | `UI/NotificationCenter/*`, `IslandNotifications.cs`, `IslandCalendar*.cs` | NC-1…NC-3 |
| M-6 | Fullscreen reveal, monitor reconnect, secondary-display bars | `UI/MenuBar/*`, `WindowEvents.cs` | MB-8 |

### P2 — Search, switch, panel, Island
| ID | Task | Files | Done when |
|---|---|---|---|
| S-1 | Command Bar restyle + shell icons + ghost completion + virtualization (6.7) | `CommandBarView.xaml(.cs)`, `QuickToolsFeature.cs`, `IndexedFiles.cs`, `PackagedApps.cs` | CB-1…CB-6 |
| S-2 | Switcher restyle: glass, badge, close, sliding highlight, centering, icon-only (6.8) | `AppSwitcherFeature.cs`, `SwitcherCard.cs`, `SwitcherList.cs`, `WindowPreview.cs` | SW-1…SW-6 |
| T-1 | Tray Menu Panel rebuild + wallpaper section (6.10) | `TrayApp.cs` → `UI/MenuPanel/*`, new `WallpaperFeature.cs` | TP-1…TP-5 |
| I-1 | Island deltas 1–4, 6–8 (6.9) | `UI/Island/*`, `IslandResizeMotion.cs`, `IslandTiming.cs` | IS-1…IS-8 |
| I-2 | Accessories + Devices + Lyrics modules (6.9-5) | `UI/Island/Sections/*`, `IslandMedia.cs` | IS-9, IS-10 |

### P3 — Utilities & polish
| ID | Task | Files | Done when |
|---|---|---|---|
| U-1 | Settings rebuild (6.12) | `TrayApp.cs` settings → `UI/Settings/*`, `UtilityUi.cs`, `Strings*.resx` | ST-1…ST-5 |
| U-2 | Capture toolbar, thumbnail, editor, recorder chrome (6.13) | `CaptureFeature.cs`, `ScreenshotEditor.cs`, `ScreenSelection.cs`, `DesktopRecording.cs` | CP-1…CP-5 |
| U-3 | Quick Panel + Radial polish (6.11), HUDs (6.14) | `QuickToolsFeature.cs`, `RadialProfiles.cs`, `QuitProtectionFeature.cs` | RD-1, HD-1 |
| U-4 | Creative items 5, 7, 8, 10 | per §8 | feature-specific |
| U-5 | Light theme + high-contrast pass on every surface | all | TH-5, HC-1 |

Dependency graph: F-1 → F-2/F-5 → F-6 → M-*; F-3 → I-1/S-2; F-7 before I-*; F-9 before any "Done when" is claimed.

---

## 11. Acceptance criteria and QA

### 11.1 Harness (F-9)
- `Dako.exe --fixture <surface> [--theme dark|light] [--dpi 125|150|200] [--reduce-motion] [--high-contrast]` shows the surface with deterministic sample data (reuse the sample data behind the existing captures) and exits on `--capture <path>`.
- `tools/Capture-Surface.ps1` → PNG at native pixels + MP4 (60/120 fps) via `Windows.Graphics.Capture`; frame-sampled timing extraction for springs (onset, peak overshoot, settle ≤ 0.5 DIP).
- `tools/Compare-Paired.ps1`: overlays Dako vs reference crop; reports bounds delta (DIP), baseline delta, and pixel-diff %. Reference environment per ROADMAP "Acceptance evidence" (record macOS build, appearance, scale, refresh).
- Unit tests (`xunit`, WPF STA): `Spring` convergence/retarget, `MenuSafeTriangle`, `MenuModel` keyboard nav, `Squircle` bounds, `ThemeService` token swap, `NotchShape` points vs `NotchLayout` formulas.

### 11.2 Global gates (every task)
G1 builds Release x64+ARM64; G2 no new idle timers; G3 foreground never changes when a non-activating surface opens (assert `GetForegroundWindow` unchanged); G4 Narrator/UIA names + keyboard-only operation; G5 reduce-motion, high-contrast, transparency-off render correctly; G6 125/150/200 % and mixed-DPI placement; G7 en/de/es/fr no clipping; G8 pixel-snapped hairlines (no blur at 150 %); G9 geometry delta ≤ 1 reference pixel, timing delta ≤ 1 captured frame before marking **1:1 verified**.

### 11.3 Per-surface checks (condensed; each is a test or capture assertion)
- **TH**: TH-1 light/dark switch updates all open surfaces < 200 ms without reopening · TH-2 accent change propagates · TH-3 transparency off → solid plates · TH-4 no `StaticResource` brush remains (`rg "StaticResource (Shell|Island)"` = 0) · TH-5 light theme contrast ≥ 4.5:1 body text.
- **GL**: GL-1 T1/T2 corners clean at 125/150/200 % (no visible jaggies at 100 % zoom) · GL-2 shadow present · GL-3 backdrop remains while inactive or fallback engages · GL-4 resize/drag ≤ 2 ms CPU/frame.
- **MO**: MO-1 `Spring` converges ≤ 0.5 DIP within 2 s; retarget keeps velocity (C¹ continuity test) · MO-2 no `Rendering` subscriber when settled.
- **MN**: MN-1 non-activating · MN-2 hover-slide between bar menus with no flash · MN-3 safe triangle: diagonal move to submenu does not close · MN-4 all keyboard keys in 6.2 · MN-5 blink+fade timings ±1 frame · MN-6 outside click dismisses (physical) · MN-7 long menu scrolls · MN-8 DPI move keeps size.
- **MB**: MB-1 height 28/24 · MB-2 adaptive text flips within 200 ms of wallpaper change · MB-3 status items reorder + persist · MB-4 clock formats per locale · MB-5 bar menus slide · MB-6 power actions confirm; none run on single click without dialog · MB-7 UIA fallback exposes ≥ 80 % of items for Notepad (Win32), Settings (WinUI), Chrome (a11y on) in ≤ 150 ms · MB-8 fullscreen hide/reveal + reservation restore after exit/monitor change.
- **CC**: CC-1 tile states · CC-2 radio toggles succeed or show "Not supported" · CC-3 inline expansion springs, interruptible · CC-4 sliders keyboard + wheel · CC-5 closes on outside/Esc/foreground change · CC-6 no focus steal.
- **NC**: NC-1 slide-in ≤ 300 ms · NC-2 grouping/clear · NC-3 calendar events match `IslandCalendar`.
- **CB**: CB-1 560/50/452 dims · CB-2 120 ms category reveal · CB-3 stationary-pointer selection rule · CB-4 keystroke latency ≤ 80 ms · CB-5 icons async, no jank · CB-6 Esc clears then closes.
- **SW**: SW-1 288×214 cards/12 spacing balanced · SW-2 badge 32 + close button · SW-3 highlight spring .24/.82 · SW-4 Alt release activates; minimized/restore handoff · SW-5 centered on active display · SW-6 icon-only mode.
- **IS**: IS-1 reveal 450 ms/157.5 ms hold (200/50 snap) · IS-2 blur/scale arrival · IS-3 reversal continuity · IS-4 shoulders merge with bar in all styles · IS-5 fullscreen hide/return · IS-6 reduce-motion fades · IS-7 hover 250/180 ms · IS-8 frame budget (§9) · IS-9 accessories notices · IS-10 devices/lyrics.
- **TP**: TP-1 sections build lazily, scroll preserved · TP-2 sparklines 1 Hz · TP-3 collapse spring · TP-4 wallpaper apply per monitor · TP-5 no form checkboxes remain.
- **ST/CP/RD/HD/HC**: ST-1 switches/segmented/pop-ups · ST-2 sidebar search flash · ST-3 shortcut recorder conflict handling · ST-4 Mica active/inactive · ST-5 +30 % strings fit · CP-1 toolbar actions · CP-2 thumbnail timing 250 ms in/5 s hold · CP-3 editor tools + discard sheet · CP-4 mixed-DPI selection/export · CP-5 recorder excluded from capture · RD-1 wheel 300/112/40 + springs · HD-1 HUD 1.6 s · HC-1 every surface legible with ≥ 3:1 UI contrast and outlines in high contrast.

### 11.4 Risks / open questions for the owner
1. **Mac reference captures** are needed to confirm every **[proposed]** number (menu radius 12, item h 24, CC width 336, plate opacities). Provide paired stills per ROADMAP evidence rules.
2. **S-1 outcome** decides rounded-glass radii; blueprint degrades gracefully to 8 px.
3. **Packaged identity** is required for notification access (existing note); Notification Center content is empty in unpackaged runs.
4. **Repo hygiene:** push `docs/`, `artifacts/`, and the tests referenced by ROADMAP; update PARITY statuses when tasks above land (UI work moves `notch*`/`wallpaper`/`connectedDevices` rows from Open → Partial).
5. Licenses: do not copy Vorssaint *assets/strings*; its code is GPL-3.0-or-later — numbers/behavior are reproduced, but check that porting its Swift verbatim into a differently-licensed repo is compatible with your license choice.