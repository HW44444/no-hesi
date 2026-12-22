# UI area – HUD, menus, shop, settings (UI Toolkit, built in code)

Owner files: `Assets/Scripts/Core/UI/`, `Assets/Scripts/Runtime/UI/`, `Assets/Tests/EditMode/UI/`,
`Assets/Tests/PlayMode/UI/`. Design sources: `Docs/design.md` §2.5 (run summary), §7.7 (wheelie indicator),
§10.4 (police warnings), §12 (shop data), §13 (HUD layout and menus).

## 1. Design

Everything is UI Toolkit created from C#: no UXML and no USS assets. `UiRoot` makes its `PanelSettings` at runtime, a copy
of the generated `Resources/NoHesiPanelSettings` when that exists and a new one otherwise
(ScaleWithScreenSize, 1920×1080, match 0.5), and loads the one style sheet the project ships, the default runtime
theme `Assets/Resources/UnityDefaultRuntimeTheme.tss`. Every element also gets explicit inline styles through
`UiStyle` (palette: near-black translucent panels, white text, cyan/magenta accents, red for danger, amber for
caution, police blue), so the UI stays usable if the theme fails to load. Fonts are the engine's built-in
`LegacyRuntime.ttf` / `Arial.ttf`.

The reference assemblies the compile check uses are Unity 2021.3, which has no `Painter2D`, so arcs, the
minimap polyline and the gauges are drawn with `generateVisualContent` + `MeshGenerationContext.Allocate`
through a pre-sized `UiMeshBuffer` (quads, discs, ring sectors, polylines with bevelled joints). That API is
identical in Unity 6, and it never allocates after construction. Triangles must be wound clockwise on screen (y down);
`UiMeshBuffer.AllClockwise()` lets a test check a new shape.

```
UiRoot (−350)     PanelSettings + UIDocument, layers: hud < menu < toast; font; UiNavigation; optional uGUI EventSystem (reflection)
HudController (400).Update
    every frame : tachometer arc, wheelie gauge (fade + lean), police border/meter, CAUGHT overlay, minimap projection (skipped while hidden), visor opacity, toast alphas
    30 Hz       : speed / gear / rpm / min speed / run + total distance / wallet + animated run money / combo / upcoming strip
    10 Hz       : road centreline + lane-drop hazards re-fetched from IRoadNetwork
PauseMenuController (410)   RunDirector.PauseChanged → overlay; owns pause/cancel keys while shown (director.handlePause off)
RunSummaryController (410)  RunEvents.RunEnded → (delay) overlay with count-up animators, breakdown, bests, Retry/Shop/Menu
MainMenuController (410)    title, Ride/Garage/Shop/Stats/Settings/Quit, wallet, selected bike card, bests
ShopController (410)        tabs Motorcycles / Upgrades / Rider gear over ShopService; rebuilds on Changed
SettingsController (410)    writes GameSettingsData, debounced Save(), applies to QualitySettings/input/camera/wheelie/audio
UiNavigation (0)            focus-group stack; keys, d-pad and stick move the highlight spatially, Submit/Cancel act; sliders nudge; input lock-out per screen
```

### Core (`NoHesi.Core.UI`, all unit-tested)

| Class | What it decides |
|---|---|
| `HudFormat` | Rounded display speed, distance in tenths (floored), short distances in whole metres / feet (wheelies), count with best combo, money with thousands separators, deltas, `m:ss` durations, gear labels (cached), rating bars, run-end titles and one-line descriptions. Writes into a thread-static char buffer: one allocation per string, and only when a value changed. |
| `IntStringCache` | 0..N → cached strings so speed, rpm, distances and event distances never allocate. |
| `GaugeMath` | Dial maximum from the redline (next 1000 rpm above redline + 8 %), rpm fraction, angle on a clockwise dial, points on arcs in y-down panel space, segment counts, limiter flash square wave, redline colour blend. |
| `WheelieGaugeMath` | θ/θ_b normalisation (pitch recovered from `BalancePointDeg − BalanceMarginDeg`), marker and balance-tick positions, zones (Safe < 0.85 ≤ Caution < 1.0 ≤ Danger), white→amber→red blend (design §7.7), 0.1 s in / 0.6 s out visibility. Describes only; never feeds back. |
| `MinimapMath` | Heading from a forward vector, speed-scaled extent, px/m, player anchor (look-ahead), rotation+projection of world offsets, inside test, edge clamping, road width from lane count. |
| `CountUpAnimator` | Money/distance tick-up: rate = max(min rate, fraction × remaining), lands exactly, snaps on huge jumps. |
| `ToastQueue` | Fixed-capacity ring of toasts with fade-in / hold / fade-out, merging of identical texts inside a window (`NEAR MISS ×4 +$120`; a merged toast stays up, it does not fade in again), oldest dropped when full, which ones fit on screen, fly-in easing. `ToastKinds` picks the kind (colour) of a plain notification text. |
| `PoliceWarningModel` | §10.4 rules: SPEED UP + amber digits while under the minimum, POLICE tag above 0.4, red/blue strobe above 0.7, pulsing border alpha. |
| `UpcomingEventFormat` | `RoadEvent.Kind` string → arrow glyph, label (tight/curve/sweeper by curvature, lane ends, tunnel, bridge), rounded distance (metres, or feet in MPH mode), urgency, relevance, and whether an event is still ahead (the segment the bike is in is reported at 0 m). All literals. |
| `FocusNavMath` / `NavRepeat` / `NavInputGate` | Menu navigation: the nearest usable control in the pressed direction from the laid-out rectangles, wrap to the far end of the row / column, reading-order fallback before layout, disabled items skipped; key repeat; the lock-out of a screen that has just opened. |
| `RunBests` | Which personal bests a run beat, against a snapshot taken when the run started, and the badge texts. |
| `PadBindingMath` | Whether two gamepad bindings are the same physical control (named axes are aliases of generic ones; the two directions of an axis are separate controls except for steer and weight). |
| `SettingsMath` | Graphics tier ↔ quality level index, slider snapping, percent/tenths labels, cycle helpers. |

### Runtime (`NoHesi.UI`)

* **`UiRoot`** – `EnsureExists()` finds or creates the document. `HudLayer`, `MenuLayer`, `ToastLayer`, `CreateLayer()`,
  `Font`, `Navigation`. The panel's theme is `Assets/Resources/UnityDefaultRuntimeTheme.tss` (the default runtime theme,
  `@import url("unity-theme://default")`; its `.meta` names the `ThemeStyleSheetImporter`, and `Tools/gen-meta.py` writes
  that importer for `.tss` / `.uss` / `.uxml`). A missing theme logs a warning and the UI still works, because `UiStyle`
  styles the parts of the built-in controls inline. The quality level, vsync and frame cap are applied by the scene bootstraps. `createLegacyEventSystem` adds a uGUI `EventSystem` + `StandaloneInputModule` **only if**
  `UnityEngine.UI` is present (types resolved by name; the project's compile check has no uGUI). Without it, UI
  Toolkit's own runtime event system delivers the pointer.
* **`UiStyle`** – palette and builders: `MakeLabel`, `MakeButton` (hover + focus ring; the click action is kept in
  `userData` for gamepad submit; the 2 px ring shows highlight / focus in cyan and, underneath, a persistent marker
  set with `SetMarked` in magenta: the active tab, the bike on show), `MakeToggle` (the checkmark box gets an explicit size and border and is filled
  when on), `MakeSlider` (input / drag container stretch, tracker bar and a round dragger with real sizes),
  `MakeScrollView` (viewport `overflow: hidden`, column content that may be taller than the view, slim scroll bar),
  `MakeBar`/`SetBar`, `MakePanel`, `MakeOverlay`, `Absolute`, border/radius/padding helpers.
* **`HudElements.cs`** – `UiMeshBuffer`, `TachometerElement`, `WheelieGaugeElement`, `MinimapElement`.
* **`HudController`** – public: `Bind(IPlayerMotorcycle)`, `BindRunClock(IRunClock)`, `SetUnits(SpeedUnit)`,
  `ForceTextRefresh()`, `SetMinimalHud(bool)`, `Toast(text, kind, amount)`, `SpeedText`, `GearText`, `Minimap`,
  `WheelieGauge`, `Tachometer`, `WheelieGaugeAlpha`, `ToastCount`, `Reward(text, kind, amount)`, `RewardCount`,
  `CaughtOverlayAlpha`. Resolves `IPlayerMotorcycle`, `IRunClock`,
  `RunDirector` (min-speed state, combo snapshot), `IRoadNetwork`, `IWeatherState`, `ISaveService`,
  `TrafficManager.Active` and `PoliceSystem.GetVehicle(i)` lazily every 0.5 s and works with any of them missing
  or destroyed (a rebuilt bike is picked up again).
  Subscribes to `RunEvents.Notification / NearMiss / LaneSplit / WheelieEnded / RunStarted / RunEnded`.
  Notifications go to the toast column (top centre, bottom edge at 29 % of the height, the newest three); near miss,
  lane split and wheelie rewards fly in under the money readout from where the event is on the screen (the vehicle just
  passed, or the bike; from the edge on its side when it is behind the camera). `PopupFlight` (Core) takes them around
  the central 40 % × 40 %, which stays clear, and a popup that merges with the one before stays in its place. Popups show
  what is really paid (halved in chill mode, nothing once the run has ended). A crash or loop-out is announced by the
  crash system's notification only. Between the police verdict and the end of the run the full-screen CAUGHT overlay
  (design §10.4) is up. The odometer is the lifetime distance at the start of the run plus the run's distance,
  and the wallet beside the run's money is the one the run started with: the SaveSystem credits both the moment the run
  ends, and the live figures would show the finished run twice.
  The upcoming strip leaves out the segment the bike is already in, takes a lane drop's side from a sample at the
  taper (the player's own sample only looks 150 m ahead), and counts in feet in MPH mode. The visor overlay uses
  `HelmetOverlay.GenerateDroplets` for its texture and is hidden in first person when the camera's overlay exists.
  The minimap draws the road as wide as its lanes, and a lane drop as an orange taper: the widths come from the lane count
  at the near end plus the lane changes `GetUpcomingEvents` announces, each spread over `LaneTaperLengthM`.
  *Minimal HUD* (design §13.1) follows `GameSettingsData.minimalHud` live; `SetMinimalHud` fixes it from code.
  *Units action* (design §3.1): `RiderInput.UnitsToggle` (U / d-pad down) is seen through the controller's
  `LastInput` in `TelemetryUpdated` (or edge-polled without a controller) and calls `ToggleUnits()`, which flips
  `settings.speedUnit` and toasts the new unit; the save file is written once the run is paused or over (or the HUD goes
  away), never while riding, because the write is synchronous. A pending load notice (save reset, restored or not opened) of the
  `SaveSystem` is shown as a toast when the player reaches a run before any menu.
* **`PauseMenuController`** – follows `RunDirector.PauseChanged`; without a director it toggles `Time.timeScale`
  itself from `RiderInput.Pause`. While shown it sets `director.handlePause = false` and `Resume()` consumes the
  input latches, so Escape/Start inside the menu or the Settings dialog never double-toggles (the menu under a
  dialog that was just closed takes nothing until the press is released). The key,
  button or pad axis the player bound to Pause closes the menu too. Disabled and re-enabled while paused, the menu comes back;
  destroyed while it holds a pause of its own, it restores the time scale. Restart and Quit
  require a confirming second press (3 s timeout). `SetPaused`, `Resume`, `Restart`, `OpenSettings`, `QuitToMenu`.
  Quit to menu ends the run through `RunDirector.EndRunEarly()` first, so `RunEvents.RunEnded` fires and
  the `SaveSystem` credits the abandoned run (money, distance, bests, `lastRun.cause` = "quit", or "crash" / "caught" when
  that had already happened) before the scene changes.
* **`RunSummaryController`** – `Show(RunSummary)` / `Hide()`; auto-shows `showDelayS` after `RunEnded`. Badges for every personal best the run
  beat (`Beaten`), compared with the bests captured at `RunStarted`: the SaveSystem has already credited the run when the
  screen is built. Wheelie distances are in metres / feet; the near-miss row carries the best combo. The buttons ignore
  keyboard and gamepad for `inputLockoutS` and until the riding keys are released (Space and A / D are menu keys too).
* **`MainMenuController`** – Ride, Garage, Shop, Stats, Settings, Quit (design §13.2): `Ride`, `OpenGarage`,
  `OpenShop` (loads the Shop scene, or opens the `ShopController` overlay when the scene is not in the build or
  `shopAsOverlay`), `OpenStats`, `OpenSettings`, `Quit`, `Refresh`. When the boot scene could not load the save
  normally, the `SaveSystem`'s pending notice is shown here under its own title (reset, previous save restored, not
  opened) as a dialog with an OK button (`showSaveRecoveryNotice`).
* **`GarageController`** – `Show(onClose)` / `Hide()` / `Step(±1)` / `Focus(bikeId)`. The owned bikes as a carousel
  (◄ / ► and one chip per bike), the focused bike's nine stat bars with measured values (`BikeStatsCalculator`),
  fitted upgrade tiers, equipped gear, Select, and the next-run options (camera, automatic gearbox, ABS, stability,
  wheelie assist, time of day, weather). The part between the carousel and Back scrolls when it does not fit. The
  focus group survives a rebuild, so the highlight stays on the arrow while stepping. The save is written when the
  screen closes.
* **`StatsController`** – `Show(onClose)` / `Hide()`: personal bests, lifetime totals and the last run from the save.
* **`ShopController`** – `Show(onClose)` / `Hide()` / `SetTab()` / `StepTab(±1)`; `startVisible` for the Shop scene
  (read in `Start`, so it can be cleared right after `AddComponent`). The tab buttons and Back lead the focus group;
  Q / E or LB / RB switch tabs from anywhere. A rebuild after a purchase keeps the highlight and the scroll position,
  a tab switch starts at the top. Uses
  `GameServices.Get<ShopService>()` or creates one (which in turn finds/creates the `SaveSystem`). Every bike card
  lists the numeric differences against the selected bike (power, torque, mass, 0–100, top speed, braking, lean
  response; green = better, red = worse, from `BikeStatsCalculator` / `BikeCompareFormat`). Buying a bike takes a
  second press on the same button within `confirmTimeoutS` (`ConfirmLatch`; the button reads "Confirm $…?").
* **`SettingsController`** – `Show(onClose)` / `Hide()` / `ApplyToSystems(GameSettingsData)`; `applySavedOnStart`
  for a boot scene. Gameplay: units, camera, automatic gearbox, ABS, stability, wheelie assist, traction control,
  chill, Expert steering, Minimal HUD, minimap. Graphics: quality preset Low … Ultra, resolution (the display's modes, or native), fullscreen,
  vsync, frame cap, motion blur, rain quality. Audio: master, engine, environment, effects, UI, ambience.
  Controls: steer sensitivity, gamepad rumble, weight inversion and the rebinding table: a keyboard button and (where one exists) a
  gamepad button per action. Selecting one starts a capture ("Press a key…" / "Button or axis…"): navigation is
  suspended, the press that opened it must be released, then the first key (keyboard), joystick button or generic
  joystick axis that moves `captureAxisThreshold` from its resting value (`JoyAxis1…10` in the Input Manager; the
  direction is stored as the sign) is bound; Escape or `captureTimeoutS` cancels. A key that was already bound swaps
  with the action that had it, and so does a gamepad control (`RebindPadExclusive`; an analogue action cannot take a
  button in exchange and keeps its axis). Bindings go into `GameSettingsData.bindings` / `gamepadBindings` and are applied to
  the live `LegacyInputSource` at once. The status line says "Saved" only when the write succeeded (`SaveSystem.LastError`).
* **`DisplaySettingsApplier`** – `Apply`: quality level for the preset, vsync, frame cap (the Settings screen, on
  every change); each of the four presets has a quality level of its own. `ApplyResolution`:
  resolution / fullscreen, only when the player changes them in Settings (Unity restores the last screen mode at
  launch by itself).
* **`UiNavigation`** – `Push(name, onCancel, columns, lockoutS)`, `Pop(group)`, `Add(group, element)`, `ClearItems`,
  `SetIndex`, `Active`, `IsArmed`, `MoveActive` / `SubmitActive` / `CancelActive` (what a key press does; for tests and
  other input backends), `Suspended` (set during a rebinding capture). Reads arrow / WASD keys, the left stick
  (`Horizontal` / `Vertical`), the d-pad (`JoyAxis6` / `JoyAxis7`; missing axes are ignored, and an axis counts only after
  it has been seen at rest), gamepad A / B / Start and Enter / Space / Escape / Backspace, with key repeat.
  *It is the only thing that acts on navigation input*: while a group is active the panel's own
  `NavigationMove` / `Submit` / `CancelEvent`s are swallowed at the root, otherwise Enter and gamepad A would act twice
  (once here, once through the focused `Button`). A pushed group takes the highlight and the panel focus from the one
  below and accepts nothing until `inputLockoutS` has passed and every navigation control has been released; the same
  release is awaited after a capture and by a group that becomes active again when the one above it is popped. Disabled controls are skipped. In a `ScrollView` the whole card or row around the
  highlight is scrolled into view when it fits.
* **`UiScenes`** – `TryLoad` / `SaveAndLoad` / `CanLoad` (checks the build settings, restores the time scale).

### Bootstrap

Add `UiRoot` (optional; created on demand), `HudController`, `PauseMenuController`, `RunSummaryController` to any
object in the gameplay scene; `MainMenuController` (+ `SettingsController`/`ShopController` are added to the same
object on demand) in the menu scene; `ShopController` with `startVisible` in the shop scene. No wiring.

## 2. Tuning guide

**UiRoot**: `referenceResolution` (1920×1080), `match` (0.5), `sortingOrder`, `themeResourcePath`
("UnityDefaultRuntimeTheme", the `.tss` in `Resources`), `persistAcrossScenes` (off), fonts,
`createNavigation`, `createLegacyEventSystem`.

**HudController**
| Field | Effect | Typical |
|---|---|---|
| `textRefreshHz` | text coalescing rate | 20–30 |
| `edgeMargin`, `speedFontSize`, `smallFontSize`, `gearFontSize` | layout | 36 / 112 / 24 / 60 |
| `minimalHud`, `useSavedMinimalHud` | only speed, police and wheelie gauge; follow the saved setting | off / on |
| `useSavedUnits` | read the unit from the save every tick | on |
| `tachSizePx`, `tachThicknessPx`, `tachStartDeg`, `tachSweepDeg`, `tachHeadroom` | dial geometry; −135°/270° is a classic 3/4 dial; 280 px keeps the dial below the central 40 % of the screen | 280 / 10 / −135 / 270 / 0.08 |
| `redlineWarnFraction`, `limiterFlashHz` | colour ramp start, limiter flash | 0.9 / 8 |
| `minimapSizePx`, `minimapExtentMinM/MaxM`, `minimapExtentSpeedMs` | map size and speed zoom; the road ahead of the marker is (1 + look-ahead) × extent: 1.55 × 650 ≈ 1 km at speed, 250 m at rest | 240 / 160 / 650 / 70 |
| `minimapLookAhead`, `minimapBehindM`, `minimapStepM`, `minimapRefreshHz`, `minimapTaperFallbackM` | anchor, tail, sampling, refetch, taper length for a road that does not say | 0.55 / 120 / 10 / 10 / 60 |
| `upcomingLookaheadM`, `upcomingDistanceStepM/Ft`, `upcomingUrgentM` | strip range, rounding (m / ft), highlight | 600 / 10 / 50 / 300 |
| `upcomingMinAheadM`, `upcomingDropResampleM` | nearer events count as reached; when a row asks for the drop side again | 5 / 5 |
| `policeTagAbove`, `policeStrobeAbove`, `policePulseHz`, `policeStrobeHz`, `policeBorderPx` | §10.4 thresholds | 0.4 / 0.7 / 1.5 / 4 / 12 |
| `showCaughtOverlay`, `caughtText`, `caughtFontSize`, `caughtTintAlpha`, `caughtFadeInS/OutS` | CAUGHT overlay (§10.4) | on / CAUGHT / 170 / 0.55 / 0.25 / 0.4 |
| `gaugeHeightPx`, `gaugeWidthPx`, `gaugeCautionAt`, `gaugeDangerAt`, `gaugeTop`, `gaugeFadeInS/OutS`, `gaugeLeanFollow` | §7.7 indicator; `gaugeTop` is θ/θ_b at the top of the bar | 80 / 30 / 0.85 / 1.0 / 1.3 / 0.1 / 0.6 / 0.5 |
| `moneyCountFraction`, `moneyMinRate` | tick-up feel (higher = snappier) | 4 / 60 |
| `toastCapacity`, `toastMaxVisible`, `toastHoldS`, `toastFadeS`, `toastFontSize`, `toastBottomFraction` | notification toasts (hold + fade = 1.5 s; hold and fade also apply to the popups); the column grows upward from its bottom edge | 6 / 3 / 1.0 / 0.5 / 34 / 0.29 |
| `showRewardPopups`, `rewardMaxVisible`, `rewardFontSize`, `rewardFlyInS`, `rewardFlyFromPx`, `nearMissSideM` | reward popups under the money; the last two only when the event has no place on the screen or the vehicle is gone | on / 3 / 26 / 0.4 / (260, 110) / 1.5 |
| `visorOverlay`, `visorMaxAlpha`, `visorThirdPersonOnlyWithHelmetOverlay`, `visorTextureSize`, `visorDropletCount`, `visorSeed` | droplet overlay | on / 0.5 / on / 256 / 180 / 11 |

**PauseMenuController**: `mainMenuSceneName`, `handleInputWithoutDirector`, `confirmDestructive`, `confirmTimeoutS` (3),
`titleFontSize`, `buttonFontSize`.
**RunSummaryController**: scene names, `showDelayS` (0.5), `countFraction` (3), `countMinRate` (40), fonts, `showOnRunEnded`, `inputLockoutS` (0.8).
**MainMenuController**: scene names, `shopAsOverlay`, `title`, `subtitle`, fonts.
**ShopController**: `menuSceneName`, `startVisible`, `gridColumns` (3), `cardWidth` (400), `fontSize`, `titleFontSize`, `initialTab`,
`confirmBikePurchases`, `confirmTimeoutS` (3), tab shortcuts (`previousTabKey/Button`, `nextTabKey/Button`, `tabShortcutHint`).
**GarageController**: `panelWidth` (1500), `panelHeight` (1030, capped at 96 % of the screen), fonts, `statBarWidth`.
**SettingsController**: `panelWidth/Height`, fonts, `steerSensitivityMin/Max` (0.5–2), `volumeStep` (0.05), `frameCaps`
(60/120/144/0), `applySavedOnStart`, `saveOnEveryChange` + `saveDebounceS` (0.5), `showBindings`.
**UiNavigation**: stick and d-pad axis names, `axisThreshold` (0.6), `axisRestBelow` (0.2), submit/cancel keys,
`repeatDelayS` (0.4), `repeatIntervalS` (0.12), `inputLockoutS` (0.15), `defaultColumns` (reading-order fallback only), `suppressBuiltInNavigation`, `sliderStepFraction` (0.05).

## 3. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.UI`): speed rounding per
unit incl. NaN and monotonicity, distance tenths flooring, money separators up to 10¹², deltas, durations, gear
label caching, rating/percent clamps, end-reason titles and descriptions, int cache identity; dial maximum, rpm
fraction monotonicity, dial angles, arc points in all quadrants, segment counts, limiter duty cycle, redline blend;
wheelie normalisation, marker/tick coincidence at θ_b, zone thresholds, monotonic colour blend, fade timings;
minimap heading, projection for every heading (ahead = up, right = right), extent scaling, anchor, inside/clamp,
road width, lanes along the tapers; popup flight (from every point of the screen, never over the middle, no jumps); count-up convergence (exact landing, monotone, bounded step counts), min rate, retargeting over 5000
random steps; toast lifecycle, alpha continuity, overflow, merging, 5000-push bound; police warning tiers, clamps,
pulse bounds, strobe duty; upcoming arrows/labels/curve classes/rounding/urgency/relevance; settings quality mapping
round trips, every preset with a level and pipeline asset of its own in the project files, snapping, cycles, resolution cycling, rain quality; the shop comparison
terms (text, sign, better / worse, units) and the purchase confirmation latch; spatial and reading-order navigation
(tab rows, card grids, two-column forms, disabled items, wrap), key repeat, the input gate; beaten personal bests and
their badges; notification kinds; gamepad binding clashes and swaps.

PlayMode (`Assets/Tests/PlayMode/UI`, Unity only, compile-checked here): `UiRoot` creates the document with a
runtime `PanelSettings` and layered root; the HUD bound to a stub `IPlayerMotorcycle` at 100/3.6 m/s shows "100"
in km/h (and "62" after switching to mph), gear "3"; the wheelie gauge fades in while `WheelieActive`, places the
marker at θ/θ_b from the telemetry pair, colours it amber and never writes back; toasts appear on
`RunEvents.Notification`/`NearMiss` and expire; the HUD runs with no services at all; the pause menu shows/hides
with `Time.timeScale` and the navigation group; the summary appears after `RunEnded`; the main menu offers Garage
and Stats and opens them (carousel stepping, Select, next-run toggles); buying a bike takes two presses and an armed
confirmation lapses; the settings screen lists the assists, sliders with sized draggers and the rebinding buttons,
and a capture suspends navigation; the units action flips the saved unit and defers the file write.
`UiNavigationPlayTests` covers the event path: one activation per Submit for a button and a toggle (also while
suspended), highlight and focus across push / pop, the lock-out, markers surviving focus changes, every shop button in
the focus group, tab switching, the highlight kept across a purchase and a carousel step, the shop overlay built once;
the upcoming strip (left lane drop from 400 m, relabelled curves, passed segments, feet), the drawn tapers and a hidden minimap, the odometer and the wallet
after the run is credited, a disabled and re-enabled HUD, a replaced bike, the CAUGHT overlay, popup amounts in chill
mode, the toast column's place, mesh winding, summary badges, the pause menu re-enabled while paused, a closed dialog that leaves the screen under it locked until the press is released, pad swaps.

## 4. Limitations

* The reference assemblies used by the compile check are Unity 2021.3, so `Painter2D` (2022.1+) is not used; the
  arcs/polylines are triangle meshes via `MeshGenerationContext.Allocate` (same API in Unity 6, slightly less
  anti-aliased than Painter2D strokes).
* A uGUI `EventSystem` + `StandaloneInputModule` is created only when the `UnityEngine.UI` package is present in
  the player (resolved by reflection; the package is not available to the compile check). Without it UI Toolkit's
  `DefaultEventSystem` delivers the pointer. In both cases keyboard and gamepad navigation is `UiNavigation`'s.
* Rebinding covers one keyboard key per action and one gamepad control per action. The fixed alternate keys of
  `InputBindings` (arrow keys, left shift) are not rebindable; an alternate gives way when its key is bound to an
  action. Gamepad axis capture reads the ten generic `JoyAxisN` entries of the Input Manager (joystick axes 1–10 of any
  pad). The menu keys of `UiNavigation` are Inspector fields, not part of the rebinding table.
* The garage's bike chips select which bike the detail panel shows; the 3D showcase bike behind the menu belongs to
  the Scenes area and changes when that area rebuilds it for the new selection.
* Money toasts and the money/distance counters allocate one short string per displayed change (≤ 30/s during a
  tick-up); gauges, speed, rpm, gear and event distances never allocate (int→string cache, literal labels).
* The visor droplet texture is square and stretched over the 16:9 screen (drops are slightly elongated); it fades
  with `IWeatherState.VisorDroplets` and does not simulate droplets running down the visor (the Camera area's
  `HelmetOverlay` does, in first person).
* Minimap traffic dots come from `TrafficManager.Active` (the pooled civilian list) and police dots from
  `PoliceSystem`'s pool; vehicles from other sources are not shown.
* Without the generated `NoHesiPanelSettings` asset (it is not committed) Unity logs "No Theme Style Sheet set to
  PanelSettings" once per scene: the panel checks for a theme while it is being created, one line before it gets it. The
  menus are unaffected; **No Hesi > Generate Build Support Assets** ends the message.
* The cause line quotes the crash speed and what was hit by layer (traffic, police car, roadside) from
  `RunSummary.crashSpeedMs` / `crashObjectTag`; the vehicle type ("a box truck") is not recorded.
* Notification texts written by other areas ("10 KM  +$500") are not converted in MPH mode.
* Scene names default to `MainMenu` / `Gameplay` / `Shop`; a scene missing from the build settings is reported in
  the console and the menu stays where it is (the shop then opens as an overlay).
