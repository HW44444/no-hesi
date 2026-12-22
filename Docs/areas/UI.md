# UI area – HUD, menus, shop, settings (UI Toolkit, built in code)

Owner files: `Assets/Scripts/Core/UI/`, `Assets/Scripts/Runtime/UI/`, `Assets/Tests/EditMode/UI/`,
`Assets/Tests/PlayMode/UI/`. Design sources: `Docs/design.md` §2.5 (run summary), §7.7 (wheelie indicator),
§10.4 (police warnings), §12 (shop data), §13 (HUD layout and menus).

## 1. Design

Everything is UI Toolkit created from C#: no UXML, no USS, no theme dependency. `UiRoot` makes a `PanelSettings`
at runtime (ScaleWithScreenSize, 1920×1080, match 0.5), loads a `ThemeStyleSheet` only if one happens to be in
`Resources`, and gives every element explicit inline styles through `UiStyle` (palette: near-black translucent
panels, white text, cyan/magenta accents, red for danger, amber for caution, police blue). Fonts come from the
engine's built-in `LegacyRuntime.ttf` / `Arial.ttf`, so nothing depends on asset loading.

The reference assemblies the compile check uses are Unity 2021.3, which has no `Painter2D`, so arcs, the
minimap polyline and the gauges are drawn with `generateVisualContent` + `MeshGenerationContext.Allocate`
through a pre-sized `UiMeshBuffer` (quads, discs, ring sectors, polylines with bevelled joints). That API is
identical in Unity 6, and it never allocates after construction.

```
UiRoot (−350)     PanelSettings + UIDocument, layers: hud < menu < toast; font; UiNavigation; optional uGUI EventSystem (reflection)
HudController (400).Update
    every frame : tachometer arc, wheelie gauge (fade + lean), police border/meter, minimap projection, visor opacity, toast alphas
    30 Hz       : speed / gear / rpm / min speed / run + total distance / wallet + animated run money / combo / upcoming strip
    10 Hz       : road centreline + lane-drop hazards re-fetched from IRoadNetwork
PauseMenuController (410)   RunDirector.PauseChanged → overlay; owns pause/cancel keys while shown (director.handlePause off)
RunSummaryController (410)  RunEvents.RunEnded → (delay) overlay with count-up animators, breakdown, bests, Retry/Shop/Menu
MainMenuController (410)    title, Ride/Shop/Settings/Quit, wallet, selected bike card, bests
ShopController (410)        tabs Motorcycles / Upgrades / Rider gear over ShopService; rebuilds on Changed
SettingsController (410)    writes GameSettingsData, debounced Save(), applies to QualitySettings/input/camera/wheelie/audio
UiNavigation (0)            focus-group stack; keys + d-pad/stick move the highlight, Submit/Cancel act; sliders nudge
```

### Core (`NoHesi.Core.UI`, all unit-tested)

| Class | What it decides |
|---|---|
| `HudFormat` | Rounded display speed, distance in tenths (floored), money with thousands separators, deltas, `m:ss` durations, gear labels (cached), rating bars, run-end titles and one-line descriptions. Writes into a thread-static char buffer: one allocation per string, and only when a value changed. |
| `IntStringCache` | 0..N → cached strings so speed, rpm, distances and event distances never allocate. |
| `GaugeMath` | Dial maximum from the redline (next 1000 rpm above redline + 8 %), rpm fraction, angle on a clockwise dial, points on arcs in y-down panel space, segment counts, limiter flash square wave, redline colour blend. |
| `WheelieGaugeMath` | θ/θ_b normalisation (pitch recovered from `BalancePointDeg − BalanceMarginDeg`), marker and balance-tick positions, zones (Safe < 0.85 ≤ Caution < 1.0 ≤ Danger), green→amber→red blend, 0.1 s in / 0.6 s out visibility. Describes only; never feeds back. |
| `MinimapMath` | Heading from a forward vector, speed-scaled extent, px/m, player anchor (look-ahead), rotation+projection of world offsets, inside test, edge clamping, road width from lane count. |
| `CountUpAnimator` | Money/distance tick-up: rate = max(min rate, fraction × remaining), lands exactly, snaps on huge jumps. |
| `ToastQueue` | Fixed-capacity ring of toasts with fade-in / hold / fade-out, merging of identical texts inside a window (`NEAR MISS ×4 +$120`), oldest dropped when full. |
| `PoliceWarningModel` | §10.4 rules: SPEED UP + amber digits while under the minimum, POLICE tag above 0.4, red/blue strobe above 0.7, pulsing border alpha. |
| `UpcomingEventFormat` | `RoadEvent.Kind` string → arrow glyph, label (tight/curve/sweeper by curvature, lane ends, tunnel, bridge), rounded distance, urgency, relevance. All literals. |
| `SettingsMath` | Graphics tier ↔ quality level index, slider snapping, percent/tenths labels, cycle helpers. |

### Runtime (`NoHesi.UI`)

* **`UiRoot`** – `EnsureExists()` finds or creates the document. `HudLayer`, `MenuLayer`, `ToastLayer`, `CreateLayer()`,
  `Font`, `Navigation`. The panel's theme is `Assets/Resources/UnityDefaultRuntimeTheme.tss` (the default runtime theme,
  `@import url("unity-theme://default")`; its `.meta` names the `ThemeStyleSheetImporter`, and `Tools/gen-meta.py` writes
  that importer for `.tss` / `.uss` / `.uxml`). A missing theme logs a warning and the UI still works, because `UiStyle`
  styles the parts of the built-in controls inline. When the saved preset is Ultra and its quality level is active,
  the preset's extras are added once per scene through `DisplaySettingsApplier.ApplyPresetExtras` (`applyPresetExtras`);
  the level, vsync and frame cap are applied by the scene bootstraps. `createLegacyEventSystem` adds a uGUI `EventSystem` + `StandaloneInputModule` **only if**
  `UnityEngine.UI` is present (types resolved by name; the project's compile check has no uGUI). Without it, UI
  Toolkit's own runtime event system handles pointer/keyboard input.
* **`UiStyle`** – palette and builders: `MakeLabel`, `MakeButton` (hover + focus ring; the click action is kept in
  `userData` for gamepad submit), `MakeToggle` (the checkmark box gets an explicit size and border and is filled
  when on), `MakeSlider` (input / drag container stretch, tracker bar and a round dragger with real sizes),
  `MakeScrollView` (viewport `overflow: hidden`, column content that may be taller than the view, slim scroll bar),
  `MakeBar`/`SetBar`, `MakePanel`, `MakeOverlay`, `Absolute`, border/radius/padding helpers.
* **`HudElements.cs`** – `UiMeshBuffer`, `TachometerElement`, `WheelieGaugeElement`, `MinimapElement`.
* **`HudController`** – public: `Bind(IPlayerMotorcycle)`, `BindRunClock(IRunClock)`, `SetUnits(SpeedUnit)`,
  `ForceTextRefresh()`, `SetMinimalHud(bool)`, `Toast(text, kind, amount)`, `SpeedText`, `GearText`, `Minimap`,
  `WheelieGauge`, `Tachometer`, `WheelieGaugeAlpha`, `ToastCount`. Resolves `IPlayerMotorcycle`, `IRunClock`,
  `RunDirector` (min-speed state, combo snapshot), `IRoadNetwork`, `IWeatherState`, `ISaveService`,
  `TrafficManager.Active` and `PoliceSystem.GetVehicle(i)` lazily every 0.5 s and works with any of them missing.
  Subscribes to `RunEvents.Notification / NearMiss / LaneSplit / WheelieEnded / RunStarted`. The visor overlay uses
  `HelmetOverlay.GenerateDroplets` for its texture and is hidden in first person when the camera's overlay exists.
  *Units action* (design §3.1): `RiderInput.UnitsToggle` (U / d-pad down) is seen through the controller's
  `LastInput` in `TelemetryUpdated` (or edge-polled without a controller) and calls `ToggleUnits()`, which flips
  `settings.speedUnit`, writes the save and toasts the new unit. A pending "save was reset" notice of the
  `SaveSystem` is shown as a toast when the player reaches a run before any menu.
* **`PauseMenuController`** – follows `RunDirector.PauseChanged`; without a director it toggles `Time.timeScale`
  itself from `RiderInput.Pause`. While shown it sets `director.handlePause = false` and `Resume()` consumes the
  input latches, so Escape/Start inside the menu or the Settings dialog never double-toggles. Restart and Quit
  require a confirming second press (3 s timeout). `SetPaused`, `Resume`, `Restart`, `OpenSettings`, `QuitToMenu`.
  Quit to menu ends the run through `RunDirector.EndRun(RunEndReason.Quit)` first, so `RunEvents.RunEnded` fires and
  the `SaveSystem` credits the abandoned run (money, distance, bests, `lastRun.cause = "quit"`) before the scene changes.
* **`RunSummaryController`** – `Show(RunSummary)` / `Hide()`; auto-shows `showDelayS` after `RunEnded`.
* **`MainMenuController`** – Ride, Garage, Shop, Stats, Settings, Quit (design §13.2): `Ride`, `OpenGarage`,
  `OpenShop` (loads the Shop scene, or opens the `ShopController` overlay when the scene is not in the build or
  `shopAsOverlay`), `OpenStats`, `OpenSettings`, `Quit`, `Refresh`. When the boot scene had to reset a damaged save,
  the `SaveSystem`'s pending notice is shown here as a dialog with an OK button (`showSaveRecoveryNotice`).
* **`GarageController`** – `Show(onClose)` / `Hide()` / `Step(±1)` / `Focus(bikeId)`. The owned bikes as a carousel
  (◄ / ► and one chip per bike), the focused bike's nine stat bars with measured values (`BikeStatsCalculator`),
  fitted upgrade tiers, equipped gear, Select, and the next-run options (camera, automatic gearbox, ABS, stability,
  wheelie assist). The save is written when the screen closes.
* **`StatsController`** – `Show(onClose)` / `Hide()`: personal bests, lifetime totals and the last run from the save.
* **`ShopController`** – `Show(onClose)` / `Hide()` / `SetTab()`; `startVisible` for the Shop scene. Uses
  `GameServices.Get<ShopService>()` or creates one (which in turn finds/creates the `SaveSystem`). Every bike card
  lists the numeric differences against the selected bike (power, torque, mass, 0–100, top speed, braking, lean
  response; green = better, red = worse, from `BikeStatsCalculator` / `BikeCompareFormat`). Buying a bike takes a
  second press on the same button within `confirmTimeoutS` (`ConfirmLatch`; the button reads "Confirm $…?").
* **`SettingsController`** – `Show(onClose)` / `Hide()` / `ApplyToSystems(GameSettingsData)`; `applySavedOnStart`
  for a boot scene. Gameplay: units, camera, automatic gearbox, ABS, stability, wheelie assist, traction control,
  chill, minimap. Graphics: quality preset Low … Ultra, resolution (the display's modes, or native), fullscreen,
  vsync, frame cap, motion blur, rain quality. Audio: master, engine, environment, effects, UI, ambience.
  Controls: steer sensitivity, weight inversion and the rebinding table: a keyboard button and (where one exists) a
  gamepad button per action. Selecting one starts a capture ("Press a key…" / "Button or axis…"): navigation is
  suspended, the press that opened it must be released, then the first key (keyboard), joystick button or generic
  joystick axis that moves `captureAxisThreshold` from its resting value (`JoyAxis1…10` in the Input Manager; the
  direction is stored as the sign) is bound; Escape or `captureTimeoutS` cancels. A key that was already bound swaps
  with the action that had it. Bindings go into `GameSettingsData.bindings` / `gamepadBindings` and are applied to
  the live `LegacyInputSource` at once.
* **`DisplaySettingsApplier`** – `Apply`: quality level for the preset, vsync, frame cap (the Settings screen, on
  every change). `ApplyPresetExtras`: Ultra is the top quality level with the LOD bias ×1.5 and (built-in pipeline)
  shadow distance ×4/3; the unscaled values are restored before a level change and on quit. `ApplyResolution`:
  resolution / fullscreen, only when the player changes them in Settings (Unity restores the last screen mode at
  launch by itself).
* **`UiNavigation`** – `Push(name, onCancel, columns)`, `Pop(group)`, `Add(group, element)`, `ClearItems`,
  `SetIndex`, `Active`, `Suspended` (set during a rebinding capture). The highlighted element is scrolled into view
  when it sits in a `ScrollView`. Reads arrow/WASD keys, the `Horizontal`/`Vertical` axes (missing axes ignored), gamepad
  A/B/Start, Enter/Space/Escape/Backspace, with key repeat. Suppresses UI Toolkit's own `NavigationMoveEvent`
  while a group is active so a press never moves the highlight twice.
* **`UiScenes`** – `TryLoad` / `SaveAndLoad` / `CanLoad` (checks the build settings, restores the time scale).

### Bootstrap

Add `UiRoot` (optional; created on demand), `HudController`, `PauseMenuController`, `RunSummaryController` to any
object in the gameplay scene; `MainMenuController` (+ `SettingsController`/`ShopController` are added to the same
object on demand) in the menu scene; `ShopController` with `startVisible` in the shop scene. No wiring.

## 2. Tuning guide

**UiRoot**: `referenceResolution` (1920×1080), `match` (0.5), `sortingOrder`, `themeResourcePath`
("UnityDefaultRuntimeTheme"; put a `.tss` in `Resources` to use it), `persistAcrossScenes` (off), fonts,
`createNavigation`, `createLegacyEventSystem`.

**HudController**
| Field | Effect | Typical |
|---|---|---|
| `textRefreshHz` | text coalescing rate | 20–30 |
| `edgeMargin`, `speedFontSize`, `smallFontSize`, `gearFontSize` | layout | 36 / 112 / 24 / 60 |
| `minimalHud` | only speed, police and wheelie gauge | off |
| `useSavedUnits` | read the unit from the save every tick | on |
| `tachSizePx`, `tachThicknessPx`, `tachStartDeg`, `tachSweepDeg`, `tachHeadroom` | dial geometry; −135°/270° is a classic 3/4 dial | 300 / 10 / −135 / 270 / 0.08 |
| `redlineWarnFraction`, `limiterFlashHz` | colour ramp start, limiter flash | 0.9 / 8 |
| `minimapSizePx`, `minimapExtentMinM/MaxM`, `minimapExtentSpeedMs` | map size and speed zoom (max ≈ 1 km ahead) | 240 / 160 / 520 / 70 |
| `minimapLookAhead`, `minimapBehindM`, `minimapStepM`, `minimapRefreshHz` | anchor, tail, sampling, refetch | 0.55 / 120 / 10 / 10 |
| `upcomingLookaheadM`, `upcomingDistanceStepM`, `upcomingUrgentM` | strip range, rounding, highlight | 600 / 10 / 300 |
| `policeTagAbove`, `policeStrobeAbove`, `policePulseHz`, `policeStrobeHz`, `policeBorderPx` | §10.4 thresholds | 0.4 / 0.7 / 1.5 / 4 / 12 |
| `gaugeHeightPx`, `gaugeWidthPx`, `gaugeCautionAt`, `gaugeDangerAt`, `gaugeTop`, `gaugeFadeInS/OutS`, `gaugeLeanFollow` | §7.7 indicator; `gaugeTop` is θ/θ_b at the top of the bar | 80 / 30 / 0.85 / 1.0 / 1.3 / 0.1 / 0.6 / 0.5 |
| `moneyCountFraction`, `moneyMinRate` | tick-up feel (higher = snappier) | 4 / 60 |
| `toastCapacity`, `toastHoldS`, `toastFadeS`, `toastFontSize`, `toastTopFraction`, `showRewardPopups` | toasts (hold + fade = 1.5 s) | 6 / 1.0 / 0.5 / 34 / 0.13 / on |
| `visorOverlay`, `visorMaxAlpha`, `visorThirdPersonOnlyWithHelmetOverlay`, `visorTextureSize`, `visorDropletCount`, `visorSeed` | droplet overlay | on / 0.5 / on / 256 / 180 / 11 |

**PauseMenuController**: `mainMenuSceneName`, `handleInputWithoutDirector`, `confirmDestructive`, `confirmTimeoutS` (3),
`titleFontSize`, `buttonFontSize`.
**RunSummaryController**: scene names, `showDelayS` (0.5), `countFraction` (3), `countMinRate` (40), fonts, `showOnRunEnded`.
**MainMenuController**: scene names, `shopAsOverlay`, `title`, `subtitle`, fonts.
**ShopController**: `menuSceneName`, `startVisible`, `gridColumns` (3), `cardWidth` (400), `fontSize`, `titleFontSize`, `initialTab`.
**SettingsController**: `panelWidth/Height`, fonts, `steerSensitivityMin/Max` (0.5–2), `volumeStep` (0.05), `frameCaps`
(60/120/144/0), `applySavedOnStart`, `saveOnEveryChange` + `saveDebounceS` (0.5), `showBindings`.
**UiNavigation**: axis names, `axisThreshold` (0.6), submit/cancel keys, `repeatDelayS` (0.4), `repeatIntervalS` (0.12),
`defaultColumns`, `suppressBuiltInNavigation`, `sliderStepFraction` (0.05).

## 3. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.UI`, 122 tests): speed rounding per
unit incl. NaN and monotonicity, distance tenths flooring, money separators up to 10¹², deltas, durations, gear
label caching, rating/percent clamps, end-reason titles and descriptions, int cache identity; dial maximum, rpm
fraction monotonicity, dial angles, arc points in all quadrants, segment counts, limiter duty cycle, redline blend;
wheelie normalisation, marker/tick coincidence at θ_b, zone thresholds, monotonic colour blend, fade timings;
minimap heading, projection for every heading (ahead = up, right = right), extent scaling, anchor, inside/clamp,
road width; count-up convergence (exact landing, monotone, bounded step counts), min rate, retargeting over 5000
random steps; toast lifecycle, alpha continuity, overflow, merging, 5000-push bound; police warning tiers, clamps,
pulse bounds, strobe duty; upcoming arrows/labels/curve classes/rounding/urgency/relevance; settings quality mapping
round trips (Ultra shares the top level), snapping, cycles, resolution cycling, rain quality; the shop comparison
terms (text, sign, better / worse, units) and the purchase confirmation latch.

PlayMode (`Assets/Tests/PlayMode/UI`, Unity only, compile-checked here): `UiRoot` creates the document with a
runtime `PanelSettings` and layered root; the HUD bound to a stub `IPlayerMotorcycle` at 100/3.6 m/s shows "100"
in km/h (and "62" after switching to mph), gear "3"; the wheelie gauge fades in while `WheelieActive`, places the
marker at θ/θ_b from the telemetry pair, colours it amber and never writes back; toasts appear on
`RunEvents.Notification`/`NearMiss` and expire; the HUD runs with no services at all; the pause menu shows/hides
with `Time.timeScale` and the navigation group; the summary appears after `RunEnded`; the main menu offers Garage
and Stats and opens them (carousel stepping, Select, next-run toggles); buying a bike takes two presses and an armed
confirmation lapses; the settings screen lists the assists, sliders with sized draggers and the rebinding buttons,
and a capture suspends navigation; the units action flips the saved unit.

## 4. Limitations

* The reference assemblies used by the compile check are Unity 2021.3, so `Painter2D` (2022.1+) is not used; the
  arcs/polylines are triangle meshes via `MeshGenerationContext.Allocate` (same API in Unity 6, slightly less
  anti-aliased than Painter2D strokes).
* A uGUI `EventSystem` + `StandaloneInputModule` is created only when the `UnityEngine.UI` package is present in
  the player (resolved by reflection; the package is not available to the compile check). Without it UI Toolkit's
  `DefaultEventSystem` handles input, and `UiNavigation` polls the legacy Input Manager for gamepad/keyboard focus.
* The design's "Minimal HUD" is an Inspector/runtime toggle on `HudController` (`minimalHud`), not a persisted setting.
* Rebinding covers one keyboard key per action and one gamepad control per action. The fixed alternate keys of
  `InputBindings` (arrow keys, left shift) are not rebindable; an alternate gives way when its key is bound to an action. Gamepad axis capture reads the ten generic `JoyAxisN` entries
  of the Input Manager (joystick axes 1–10 of any pad).
* The Ultra preset shares the High quality level (the project ships three URP assets): it adds LOD bias and the
  largest rain budget; under URP the shadow distance belongs to the pipeline asset and stays at High's 150 m.
* The garage's bike chips select which bike the detail panel shows; the 3D showcase bike behind the menu belongs to
  the Scenes area and changes when that area rebuilds it for the new selection.
* Money toasts and the money/distance counters allocate one short string per displayed change (≤ 30/s during a
  tick-up); gauges, speed, rpm, gear and event distances never allocate (int→string cache, literal labels).
* The visor droplet texture is square and stretched over the 16:9 screen (drops are slightly elongated); it fades
  with `IWeatherState.VisorDroplets` and does not simulate droplets running down the visor (the Camera area's
  `HelmetOverlay` does, in first person).
* Minimap traffic dots come from `TrafficManager.Active` (the pooled civilian list) and police dots from
  `PoliceSystem`'s pool; vehicles from other sources are not shown. Lane-drop tapers are marked at the taper start
  as orange dots rather than drawn as tapers.
* The cause line quotes the crash speed and what was hit by layer (traffic, police car, roadside) from
  `RunSummary.crashSpeedMs` / `crashObjectTag`; the vehicle type ("a box truck") is not recorded.
* Scene names default to `MainMenu` / `Gameplay` / `Shop`; a scene missing from the build settings is reported in
  the console and the menu stays where it is (the shop then opens as an overlay).
