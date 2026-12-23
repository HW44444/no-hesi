# No Hesi — Game Design Document

**Project:** No Hesi (No Hesitation)
**Engine:** Unity 6 LTS (6000.0), Universal Render Pipeline, UI Toolkit
**Document status:** Living design reference. Where this document and the code disagree, the code is wrong or this document needs an update; file an issue either way.

---

## Table of contents

1. Overview and pillars
2. Core loop and run structure
3. Controls
4. Camera
5. Environment and atmosphere
6. Motorcycle physics
7. Wheelie system
8. Crash physics
9. Traffic system
10. Police and failure
11. Progressive difficulty
12. Progression and economy
13. UI, HUD and menus
14. Audio
15. Performance and optimisation
16. Testing strategy
17. Known limitations and asset swap points
18. Glossary

---

## 1. Overview and pillars

No Hesi is a single-player, ultra-realistic sports motorcycle riding and reaction game. The player rides a high-performance sports bike through dense traffic on the highways and streets of a procedurally assembled coastal city at speeds that leave no time for hesitation. Lane-splitting between cars at 250 km/h, countersteering through sweeping elevated curves, balancing a wheelie on the edge of a loop-out, and staying ahead of a police pursuit whose minimum speed demand keeps climbing are the moment-to-moment experiences. Every run ends in a crash or in being caught, and every run pays out money that buys faster bikes, real physical upgrades and rider gear.

### 1.1 Pillars

| Pillar | What it means in practice |
|---|---|
| **Physically honest** | The bike is a Rigidbody with real wheel suspension and tyre friction. Lean, countersteer, weight transfer and wheelies are simulated, not animated. If the maths says the bike loops out, it loops out. |
| **No hesitation** | Decisions are made in fractions of a second. Traffic is dense, gaps close, the police minimum speed rises. Slowing down is never a safe option for long. |
| **Readable at speed** | Despite the realism, the player must always be able to read the road: strong lane markings, high-contrast vehicle lights, a HUD that never hides the road, and audio cues for everything that matters. |
| **Earned mastery** | Wheelies, lane splits and near misses pay more than plain distance. The best riders earn several times what a cautious rider earns, and the shop converts that into bikes that are measurably different to ride. |
| **Built from nothing** | No external art or audio assets exist. Everything on screen and in the speakers is constructed procedurally at runtime, with documented swap points for real assets later. |

### 1.2 Target platform and specification

- PC (Windows/Linux/macOS), keyboard and gamepad.
- 60 FPS target at 1080p on a mid-range 2020 GPU (GTX 1660 class) with the "Medium" preset.
- Session length: a single run lasts 1 to 10 minutes; a shop visit 1 to 3 minutes.

### 1.3 Technical architecture summary

| Assembly | Dependencies | Contents |
|---|---|---|
| `NoHesi.Core` | none (pure C#, no `UnityEngine`) | Physics models (lean target, tyre grip curves, centre-of-mass model), balance-point model, traffic decision logic, difficulty curves, economy, save data types and serialisation helpers. |
| `NoHesi.Runtime` | `NoHesi.Core`, Unity | MonoBehaviours that apply Core models through `Rigidbody` and `WheelCollider` physics, bootstrap scripts that build scenes from primitives and generated meshes, procedural audio, UI Toolkit controllers, input adapter over the legacy Input Manager. |
| `NoHesi.Editor` | `NoHesi.Runtime`, `UnityEditor` | Menu items that generate scenes, materials, UI Toolkit assets and data assets. |
| `NoHesi.Tests.EditMode` | `NoHesi.Core`, NUnit | Unit tests of Core, also runnable under plain `dotnet test` via `Tools/CoreTests`. |
| `NoHesi.Tests.PlayMode` | `NoHesi.Runtime`, NUnit | Scene-level tests of the Rigidbody integration. |

The rule that keeps the architecture honest: **anything that can be computed from numbers alone lives in Core and has a test**. Runtime only reads sensors (Rigidbody velocity, wheel RPM, contact normals), feeds them into Core, and applies the result as forces, torques or state changes.

---

## 2. Core loop and run structure

### 2.1 Loop

```
Main menu ─► Garage/Shop ─► Start run ─► Ride ─► Fail (crash | caught) ─► Run summary ─► Garage/Shop
                 ▲                                                                       │
                 └───────────────────────────────────────────────────────────────────────┘
```

### 2.2 Starting a run

1. Player picks a bike (owned), a camera mode, and optionally a starting time of day and weather ("Free ride" settings; "Career" picks them at random with weights).
2. The world generator seeds the run (`runSeed`, stored in the summary so a run can be replayed for debugging).
3. The bike spawns in the rightmost lane of a 3-lane highway segment at 60 km/h rolling, with traffic already populated 400 m ahead and 200 m behind.
4. A 3-second "Ride" banner fades; the police minimum speed starts at its base value (see §10) and the difficulty clock starts.

### 2.3 Riding

The player rides forward indefinitely. The world is streamed ahead of the player and recycled behind (§5.2). Distance, money, bonuses and the difficulty clock accumulate. There is no branching: upcoming turns and lane reductions are shown on the HUD minimap and the "upcoming" strip (§13), but the route itself is chosen by the generator.

### 2.4 Fail conditions

| Condition | Detection | Result |
|---|---|---|
| **Crash** | Rider ragdoll is released (§8) | Run ends immediately after a 2.5 s crash cam. |
| **Caught (too slow for too long)** | Police threat meter reaches 1.0 (§10) | Run ends after a 2 s "Caught" overlay with the siren crescendo. |
| **Off-road** | Bike leaves the drivable surface for more than 3 s or falls below road level | Treated as a crash. |

There is no health, no retry mid-run, no rewind. A run is a single, unbroken attempt.

### 2.5 Run summary

The summary screen (UI Toolkit) shows, with counting-up animations:

- Distance (km or mi), run time, top speed, average speed.
- Bonus breakdown: wheelie distance and longest wheelie, near misses with best combo, lane splits, long-run milestones.
- Money earned this run, total money.
- Cause of failure with a short description ("Looped out at 112 km/h", "Rear-ended a box truck at 236 km/h", "Caught — below 140 km/h for 11 s").
- Personal bests that were beaten.

Money is credited and the save file is written before the summary screen is shown, so a crash of the application during the summary loses nothing.

---

## 3. Controls

All bindings are configurable in the Settings menu. Input is read through the **legacy Input Manager**; the `InputBindings` layer in Runtime maps logical actions to Input Manager axis/key names and stores overrides in the save file. An adapter for the Unity Input System is a documented follow-up (§17) and would replace only this layer.

### 3.1 Logical actions and defaults

| Action | Type | Keyboard default | Gamepad default | Notes |
|---|---|---|---|---|
| Throttle | axis 0–1 | `W` | Right trigger | Analogue on gamepad; keyboard ramps 0→1 in 0.25 s. |
| Front brake | axis 0–1 | `Space` | Left trigger | Up to 70% of total braking force; can lift the rear wheel (stoppie) on a hard grab. |
| Rear brake | axis 0–1 | `S` | Left bumper | Weaker, stable; the primary wheelie-control brake. |
| Steer | axis −1..1 | `A` / `D` | Left stick X | Interpreted as countersteer at speed (§6.3). |
| Rider weight forward/back | axis −1..1 | `Up` / `Down` arrows | Left stick Y | Shifts the rider's centre of mass (§6.4, §7.3). |
| Camera toggle | button | `C` | `Y` | Switches first/third person; works mid-run. |
| Wheelie assist toggle | button | `V` | D-pad up | Enables/disables the assist (§7.8). |
| Shift up / Shift down | button | `E` / `Q` | Right bumper / `X` | Only in manual gearbox mode; default is automatic. |
| Look back | hold | `Tab` | Right stick click | Mirror-style rear view in first person. |
| Pause | button | `Esc` | Start | Opens the pause menu. |
| Units toggle (MPH/KM/H) | button | `U` | D-pad down | Also in Settings. |

### 3.2 Input shaping

- **Dead zones:** stick 0.12 per axis (steering and rider weight share the left stick; a radial zone would let one leak into the other), triggers 0.05.
- **Steer response curve:** `steerShaped = sign(s) · |s|^1.6` for sticks; keyboard steer ramps at 3.0 units/s and returns at 6.0 units/s so a tap produces a small countersteer impulse rather than full lock.
- **Throttle on keyboard:** ramps up in 0.25 s and releases in 0.1 s, so that a short tap gives a measured blip, which matters for wheelie control.
- **Rumble (gamepad):** low-frequency motor tied to engine RPM load, high-frequency motor to tyre slip and surface noise; a short pulse on gear change and on near miss. Rumble is optional and has an intensity slider.

### 3.3 Assists (all toggleable, all off in "Expert" preset)

| Assist | Effect |
|---|---|
| Automatic gearbox | Shifts up at 95% of redline, down when RPM falls below 45%. |
| Wheelie assist | Caps the pitch angle just short of the balance point by blending rear brake and throttle cut (§7.8). Reduces wheelie bonus by 40%. |
| Stability assist | Adds 25% extra self-righting torque and limits lean to 50°. Disables nothing else. |
| ABS | Modulates front brake torque to keep front slip below 12%. On by default. |

---

## 4. Camera

Two camera modes, switchable at any time during a run with the camera toggle. Both are implemented as a single `RiderCamera` MonoBehaviour with a mode enum and per-mode tuning blocks so that the switch is a smooth 0.35 s blend rather than a cut.

### 4.1 First person (helmet cam)

- Anchor: the rider's head bone position on the ragdoll skeleton (while attached), offset 0.05 m forward of the eye point.
- **Helmet overlay:** a UI Toolkit element drawing the visor opening with soft dark edges; the visible aperture narrows 8% at speeds above 200 km/h to reinforce tunnel vision. Rain droplets (§5.6) are drawn on this overlay.
- **Head movement:** the head leads into corners by 35% of the bike lean angle and counter-rotates roll by 60%, so the horizon stays mostly level as a real rider's head does. Vertical bobbing is driven by suspension travel (gain 0.4).
- **Tilt:** residual roll = lean × 0.4, so a 55° lean shows a 22° horizon tilt.
- **Field of view:** 75° base, rising to 88° at 300 km/h (speed-dependent FOV curve, tunable).
- **Motion blur:** URP motion blur with intensity mapped from speed (0 at 60 km/h to 0.6 at 300 km/h). Off at the Low preset.
- **Wheelie:** camera pitches with the bike; at high pitch the view is mostly sky and the tachometer, which is the intended difficulty of wheelies in first person.
- **Look back** flips the view 180° with a 0.15 s blend.

### 4.2 Third person (chase cam)

- Follows a point 2.6 m behind and 1.05 m above the bike's centre of mass, with position smoothing (spring 18, damping 0.9) and a longitudinal lag of up to 0.6 m under acceleration to convey thrust.
- **Lean:** the camera rolls with 70% of the bike lean and yaws into the corner by up to 6° so the apex is visible.
- **Wheelie:** camera pitch tracks 40% of the bike pitch and the height increases slightly to keep the front wheel in frame.
- FOV 65° base to 78° at top speed.
- Collision: a sphere-cast from the bike to the camera pulls the camera in when an overpass pillar or truck intervenes.

### 4.3 Crash camera

On ragdoll release the camera detaches, keeps its world velocity for 0.3 s, then orbits the ragdoll slowly for 2.5 s with motion blur reduced to zero so the crash is readable.

---

## 5. Environment and atmosphere

### 5.1 Setting

A fictional coastal city inspired by modern Miami and Vice City: pastel high-rises, art-deco low blocks near the shore, palm silhouettes, neon signage in magenta, cyan and amber, long elevated highways over water, tunnels under the bay. Everything is built at runtime from Unity primitives (cubes, cylinders, quads) and generated meshes (road ribbons, barriers, overpass decks, bridge trusses, tunnel tubes), with URP Lit materials and emissive colours. There are no imported models.

### 5.2 World streaming

The world is a chain of **segments**. The generator keeps 6 segments ahead of the player (about 1.5 km) and 2 behind, recycling segment GameObjects from a pool. A segment is a straight or curved road ribbon with a fixed cross-section (lane count per direction) and a list of attached "dressing" (buildings, lamps, signs, barriers, water planes). Segments connect through **transition rules** so that a 4-lane highway cannot jump to a 1-lane street without a lane reduction segment in between.

### 5.3 Road archetypes

| Archetype | Lanes per direction | Speed character | Features |
|---|---|---|---|
| Urban highway | 3–4 | Fastest, longest straights | Overhead gantry signs, exits, lane reductions, concrete median. |
| Elevated highway | 2–3 | Fast, sweeping curves | Guardrails only, city skyline below, wind gusts cross component. |
| Bridge | 2–3 | Fast, exposed | Truss or cable-stay silhouettes, water either side, strongest crosswind. |
| Tunnel | 2–3 | Fast, dark | Sodium lighting strips, reduced rain inside (wetness decays), echo on audio. |
| Coastal boulevard | 2 | Medium, wide curves | Palm rows, neon storefronts, parked car dressing, pedestrian crossings (no pedestrians). |
| City street | 1–2 | Slowest, tightest turns | 90° intersections with traffic lights (always green for the player's direction), more compact traffic. |
| Interchange ramp | 1–2 | Medium, tight spiral | Connects archetypes with elevation change. |

### 5.4 Lane reductions and merging

A **lane reduction** segment removes one lane over 150 m with taper markings, arrow signage and flashing amber. Traffic in the ending lane signals, finds a gap and merges (§9.4). Lane reductions are the generator's primary difficulty tool: they compress traffic and close the gaps the player relies on.

### 5.5 Time of day

A continuous 24-hour clock runs during a run at a configurable rate (default 1 real minute = 20 game minutes, so a 6-minute run sees 2 game hours). Four named states drive lighting and sky colour through gradients:

| State | Sun elevation | Key light | Sky | Notes |
|---|---|---|---|---|
| Day | > 15° | Warm white, 100 klux equivalent | Blue to pale cyan | Neon off. |
| Sunset / Sunrise | −5° to 15° | Orange-magenta, long shadows | Gradient magenta→amber→deep blue | Neon ramps on. Signature look. |
| Night | < −5° | Moon blue, low | Deep navy with city glow | Neon and street lamps at full; headlights and brake lights are the primary cues. |
| Overcast variants | any | Desaturated, −60% intensity | Flat grey | Precedes rain. |

Lighting is a single directional light plus baked-free (fully real-time) emissive materials; there is no lightmap because the world is generated at runtime.

### 5.6 Weather and dynamic rain

Weather states: **Clear**, **Overcast**, **Rain**. Transitions take 20–60 s. Rain is the most important gameplay weather because it changes grip and visibility, and both scale with the player's speed.

Three quantities are tracked, each a tunable `AnimationCurve` or Core curve table:

1. **Rain intensity** `R ∈ [0,1]` — the weather's own strength (drizzle 0.2, downpour 1.0). Set by the weather system, ramped over time.
2. **Apparent intensity** `R_app = R · f_speed(v)` — how much rain the rider experiences. Riding into rain increases the hit rate on the visor and on the bike. `f_speed` is a curve: 1.0 at 0 km/h, 1.6 at 100 km/h, 2.4 at 200 km/h, 3.0 at 300 km/h (clamped). This drives the **visor droplet** spawn rate, droplet streak length (streaks go from round drops at low speed to horizontal streaks above 120 km/h), and the spray particle rate behind vehicles.
3. **Surface wetness** `W ∈ [0,1]` — how wet the road is. `dW/dt = k_wet · R − k_dry · (1 − R)`, with `k_wet = 1/25 s⁻¹` (fully wet after ~25 s of heavy rain) and `k_dry = 1/90 s⁻¹`. Tunnels force `R = 0` locally so `W` decays inside them, which is both realistic and a tactical relief.

Grip is derived from wetness, not from apparent intensity:

```
gripMultiplier(W) = lerp(1.0, wetGripFloor, g(W))
```

where `g` is a curve (default ease-in: `W²`) and `wetGripFloor` is a tyre property (0.62 for stock tyres, 0.72 for the Tier 3 wet-biased tyre, §12.4). Standing water patches (visual only in v1) are placed in lane ruts when `W > 0.8`.

Secondary rain effects:

- **Visor droplets:** rendered on the helmet overlay as a UI Toolkit element with a procedural droplet texture; droplets accumulate and are blown off at a rate proportional to speed. Peak visor coverage at `R_app = 3.0` hides about 20% of the view.
- **Spray:** vehicles ahead emit a spray cone scaled by their speed and `W`; the cone briefly reduces visibility behind trucks by 30%.
- **Brake and tyre audio** switch to wet variants (§14).
- **Lightning** flashes during `R > 0.8` with thunder delayed by distance.

### 5.7 Wind

A gentle crosswind (0–4 m/s lateral force equivalent) on bridges and elevated segments, modelled as a small lateral force at the bike's aero centre. It is subtle and mostly a feel effect; it never exceeds what a small steering correction fixes.

---

## 6. Motorcycle physics

### 6.1 Hybrid model

The bike is a Unity `Rigidbody` with two `WheelCollider`s (front, rear) that provide suspension and longitudinal/lateral tyre friction. On top of this, custom forces and torques are applied every `FixedUpdate` (physics step 1/100 s as fixed by `Docs/architecture.md` §3, interpolation on):

1. **Lean torque** about the bike's longitudinal axis, driving the actual lean toward a target lean computed by Core (`LeanModel`).
2. **Centre-of-mass shift** for rider position and lean, applied as the equivalent torque (§6.4).
3. **Progressive self-righting** torque that grows with lean error and with speed.
4. **Tyre grip scaling** applied through `WheelFrictionCurve` stiffness values computed by Core (`TyreGripModel`) from lean, load, slip and wetness.
5. **Aerodynamic drag and downforce** as a force at the aero centre.
6. **Engine torque** through the rear `WheelCollider.motorTorque`, via a gearbox and torque curve from Core (`Powertrain`).

The `WheelCollider`s handle contact, suspension travel and slip; Core handles every decision about how large the custom forces should be, so those decisions are unit-tested.

### 6.2 Lean model

The target lean angle for steady-state cornering follows `tan(φ) = v² / (g · r)`. In practice the player does not command a radius; they command a steer input. Core converts steer input `s ∈ [−1,1]` and speed `v` into a target lean:

```
φ_target = clamp( s · φ_max · k(v), −φ_max, φ_max )
k(v) = curve: 0.25 at 0 km/h, 0.6 at 40 km/h, 1.0 at 90 km/h, 1.0 above
```

The actual lean is driven toward the target by a critically damped second-order response with speed-dependent time constant `τ_lean(v)`:

| Parameter | Default | Range | Notes |
|---|---|---|---|
| `φ_max` | 57° | 55–60° | Beyond this the pegs/fairing touch down; tyre grip at the limit does the rest. |
| `τ_lean` at 50 km/h | 0.28 s | 0.20–0.40 | Lighter bikes and the Handling upgrade reduce it. |
| `τ_lean` at 200 km/h | 0.55 s | 0.40–0.80 | Gyroscopic stability makes direction changes slower at speed. |
| Self-righting gain `K_sr` | 1.0 × m·g·h | 0.6–1.5 | Scales with `v/v_ref` up to 2.0 at 150 km/h. |
| Lean torque limit | 2.2 × m·g·h | – | Prevents snap transitions from launching the bike. |

Below 15 km/h the lean model blends to a "walking" mode where the lean target is zero and steering turns the front wheel directly (`WheelCollider.steerAngle`), so the bike can be ridden out of the spawn without falling over.

### 6.3 Countersteering

At speed, a real rider initiates a left turn by briefly pushing the left bar (steering right). The game reproduces this as **input shaping**, not as a hidden assist:

- Above 30 km/h the steer input's *derivative* produces a short-lived opposite steer angle on the front wheel: `steerAngle = −k_cs · ds/dt · w(v)`, with `k_cs = 2.5°·s` and `w(v)` fading in from 30 to 60 km/h. This makes the front wheel momentarily turn away from the intended direction, which shifts the contact patch outward and lets the bike fall into the lean. It looks right from the chase cam and it feels right because the lean begins with a small, visible counter-flick.
- The steady steer angle while leaned is small and positive (into the turn), computed from geometry: `steerAngle_steady = atan(wheelbase / r) ≈ wheelbase · g · tan(φ) / v²`.
- In first person the head movement (§4.1) leads into the corner, reinforcing the sensation.

**Expert mode** (optional) inverts the stick entirely above 30 km/h so the player must push the bar themselves; the lean model is the same, only the input mapping changes.

### 6.4 Weight transfer and centre of mass

The combined centre of mass is updated every step. `Rigidbody.centerOfMass` itself keeps the value it was built with, because in Unity 6 editing a Rigidbody under WheelColliders can drop the wheels through the road; the difference is applied as the torque `shift × m·(g − a)`, which turns the bike the same way:

```
com = com_bike + riderMassFraction · (riderOffset_neutral + weightInput · riderShift)
```

| Parameter | Default |
|---|---|
| Bike wet mass (incl. fuel) | per bike, 165–230 kg |
| Rider mass | 78 kg |
| CoM height above ground, neutral | 0.58 m (bike + rider combined) |
| CoM longitudinal, from rear contact patch, neutral `a₀` | 0.66 m (wheelbase 1.42 m → 46% rear bias) |
| Rider shift range (forward/back) | +0.14 m / −0.16 m |
| Rider shift rate | full travel in 0.35 s |

Longitudinal load transfer under acceleration/braking is emergent from the `WheelCollider` suspension and the elevated CoM. Lean also moves the CoM laterally: `com_lateral = h · sin(φ) · 0.15` to represent the rider hanging off.

### 6.5 Suspension

| Parameter | Front | Rear |
|---|---|---|
| Travel | 120 mm | 130 mm |
| Spring rate (stock) | 9.5 N/mm | 95 N/mm (through linkage, effective ~12 N/mm at wheel) |
| Damper (stock) | 1600 N·s/m | 2200 N·s/m |
| Target static sag | 30 mm | 32 mm |
| Anti-dive | none (modelled implicitly) | – |

The Suspension upgrade stiffens springs and raises damping, which reduces pitch under braking and keeps the geometry stable, shortening `τ_lean`.

### 6.6 Tyres and grip

Core's `TyreGripModel` returns a longitudinal and lateral stiffness multiplier for each wheel every step:

```
μ = μ_peak · f_load(F_z) · f_lean(φ) · f_temp(T) · gripMultiplier(W) · surface
```

| Factor | Model | Default |
|---|---|---|
| `μ_peak` | tyre property | 1.25 (stock sport), up to 1.38 (Tier 3) |
| `f_load` | load sensitivity: `(F_z/F_ref)^-0.12` | less grip per newton as load grows |
| `f_lean` | 1.0 up to 45°, falling linearly to 0.78 at 57°, 0.5 at 65° (lowside) | edge grip |
| `f_temp` | warms from 0.85 at spawn to 1.0 after 20 s of riding; wet rain cools by 0.05 | subtle |
| `surface` | asphalt 1.0, painted line 0.85, concrete seam 0.95, metal grate 0.7, wet painted line 0.55 | surface tags on generated road meshes |

Combined slip uses a friction circle: if the commanded longitudinal and lateral demand exceeds `μ·F_z`, the lateral component is reduced first (the bike pushes wide and then low-sides if lean is high). `WheelFrictionCurve` extremum/asymptote values are rebuilt from `μ` each step; this is cheap.

### 6.7 Powertrain

Each bike has a torque curve (sampled at 500 RPM intervals from idle to redline), a six-speed gearbox with ratios, a primary and final drive, and a clutch model with a 0.12 s shift cut. Rear-wheel force `F = T_engine · G_total · η / r_wheel`, with `η = 0.9`. Traction is limited by the tyre (power wheelies and wheelspin are both emergent). A rev limiter cuts ignition for 40 ms when RPM exceeds redline.

### 6.8 Aerodynamics

`F_drag = 0.5 · ρ · C_d·A · v²` with `C_d·A = 0.32 m²` tucked, `0.42 m²` upright (the rider tucks automatically above 180 km/h unless weight is shifted back). A small downforce term (winglets on the top two bikes) adds front load at speed, which steadies the front wheel and makes wheelies slightly harder above 200 km/h.

### 6.9 Reference numbers (litre-class sport bike)

| Quantity | Target | Verified by |
|---|---|---|
| Power | 180–210 hp | bike data table |
| Wet mass | ~200 kg | bike data table |
| 0–100 km/h | ≈ 3.0 s | PlayMode acceleration test |
| 0–200 km/h | ≈ 7.5 s | PlayMode acceleration test |
| Top speed | ≈ 300 km/h | drag vs. power balance; PlayMode test |
| 100–0 km/h braking | ≈ 38 m | PlayMode braking test |
| Max lean | 55–60° | lean clamp |
| Time to reach 45° lean from upright at 100 km/h | 0.45–0.6 s | Core lean response test |

---

## 7. Wheelie system

### 7.1 Emergent wheelies

Nothing in the code says "do a wheelie". The rear `WheelCollider` pushes the bike forward at ground level; the centre of mass is 0.58 m above that. The resulting pitch moment lifts the front wheel when thrust is large enough. The rider's weight input moves the CoM forward or back, the throttle controls thrust, the rear brake adds a nose-down moment, and gravity decides the rest. Core's `BalancePointModel` does not *produce* the wheelie; it *describes* it so that the HUD indicator, the assist, the loop-out detection and the scoring can reason about it, and so that the physics can be tested without Unity.

### 7.2 Balance point model

Take the rear contact patch `P` as the pivot. In the bike's frame the combined CoM sits `a` metres ahead of `P` and `h` metres above it. With pitch angle `θ` (nose up, 0 = both wheels down), the CoM's horizontal and vertical offsets from `P` are:

```
x(θ) = a·cos θ − h·sin θ        (forward distance of CoM from pivot)
y(θ) = a·sin θ + h·cos θ        (height of CoM above pivot)
```

Moment balance about `P`, positive nose-up:

```
I_P · θ̈ = m · a_x · y(θ)   −   m · g · x(θ)   −   M_rb   −   M_aero   +   M_rider_rate
```

| Term | Meaning |
|---|---|
| `m · a_x · y(θ)` | Inertial (thrust) moment: forward acceleration `a_x` at the contact patch produces a reaction at the CoM height `y`. |
| `m · g · x(θ)` | Gravity moment, restoring while `x > 0`. |
| `M_rb` | Rear brake moment: `F_rb · r_wheel` applied as nose-down, since braking the rear decelerates the pivot. |
| `M_aero` | Drag acting above the pivot at height `y_aero`; nose-up at high speed when the bike is upright, but with the front lifted it mostly decelerates, i.e. reduces `a_x`. |
| `M_rider_rate` | Transient moment from the rider moving (`−m_rider · ẍ_rider · h`), small but useful for "pumping" a wheelie down. |
| `I_P` | Pitch inertia about the contact patch, `I_cm + m·(a² + h²)`. |

**Balance point:** `x(θ_b) = 0 ⇒ tan θ_b = a / h`. With `a = 0.66 m`, `h = 0.58 m`: `θ_b ≈ 48.7°`. Past `θ_b`, `x < 0` so gravity *accelerates* the rotation: the loop-out.

**Lift condition:** at `θ = 0`, lift requires `m·a_x·h > m·g·a ⇒ a_x > g·a/h ≈ 1.14 g`. Stock litre bikes reach about 1.0–1.1 g in first gear, which is why the stock bike needs weight back or a clutch-up-style throttle snap (modelled as the ECU's throttle map sharpness) to lift, while the hyperbike lifts in second with a neutral rider.

### 7.3 Rider weight

Weight input moves `a` within `[a₀ − 0.16, a₀ + 0.14]` (§6.4). Effects:

| Rider position | `a` | `θ_b` | Lift threshold `a_x` |
|---|---|---|---|
| Fully back | 0.50 m | 40.7° | 0.86 g |
| Neutral | 0.66 m | 48.7° | 1.14 g |
| Fully forward | 0.80 m | 54.1° | 1.38 g |

Moving back makes the wheelie easy to start but makes the balance point *lower*, so the margin to loop-out shrinks: this is the core risk/reward of the system. Expert riders start a wheelie with weight back and then move forward to raise the balance point and hold a higher, more stable angle.

### 7.4 Throttle and rear brake

- **Throttle** controls `a_x`. Near the balance point small throttle changes have a large effect because the gravity moment is near zero: `θ̈ ≈ (m·y/I_P)·Δa_x`. This is the "feather the throttle" skill.
- **Rear brake** adds a nose-down moment immediately and also reduces `a_x`. It is the correct panic response and is always strong enough to bring the bike down from `θ_b + 8°` if applied within 0.25 s: `M_rb,max = 0.5 · m·g·h` (tunable `rearBrakeAuthority`).
- **Front brake** while the front wheel is in the air does nothing except spin the front wheel down; landing with the front wheel stopped triggers a small tank-slapper impulse (purely a feel effect, 0.3 s of oscillation on the steer angle).

### 7.5 Loop-out and crash

If `θ > θ_b + 12°` **and** `θ̇ > 0` for 0.2 s, or `θ > 75°` at any time, the wheelie is a loop-out: the rider ragdoll is released with an impulse backwards and the bike continues on its own until it lands on its tail. Below those thresholds, the bike can always be saved with rear brake, so a loop-out is never ambiguous.

### 7.6 Landing quality

When the front `WheelCollider` regains contact:

| Quantity at touchdown | Clean | Hard | Slam |
|---|---|---|---|
| Pitch rate `θ̇` | < 60°/s | 60–140°/s | > 140°/s |
| Front suspension compression after 0.1 s | < 70% | 70–95% | bottomed |
| Effect | none | 0.2 s steer jitter, small speed loss | 0.5 s steer jitter, 8% speed loss, crash if lean > 20° or steer > 8° |

Landing while leaned more than 20° at any pitch rate above 60°/s is a crash (front washes out).

### 7.7 HUD indicator

A thin vertical arc, 80 px tall, at the lower-right of the HUD, visible only while the front wheel is off the ground (fade-in 0.1 s, fade-out 0.6 s). It shows:

- A marker at the current normalised pitch `θ / θ_b`.
- A fixed tick at 1.0 (the balance point) and a red band above it (loop-out zone).
- The marker colour shifts white → amber → red as `θ/θ_b` passes 0.85 and 1.0.
- Its angular position also leans with the bike so it reads naturally in first person.

The indicator is intentionally subtle; the primary cue is the horizon and the sound of the front wheel spinning down.

### 7.8 Wheelie assist

When enabled: if `θ > 0.9·θ_b`, the assist applies rear brake `b = clamp((θ − 0.9·θ_b)/(0.1·θ_b), 0, 0.6)` and reduces throttle by the same fraction. It cannot push past the balance point and it cannot fully prevent a loop-out if the player keeps the stick forward with the throttle pinned above 0.95 (deliberate: the assist is a safety net, not an autopilot). Bonus money from wheelies is multiplied by 0.6 while the assist is on.

### 7.9 Scoring

A wheelie counts once the front wheel has been off the ground for 0.5 s and `θ > 8°`. Per wheelie:

```
wheelieMoney = distance_m · 2.0 · angleFactor · speedFactor
             + durationBonus(duration_s)
angleFactor  = lerp(1.0, 2.0, clamp((θ_avg − 15°) / (θ_b − 15°), 0, 1))     // higher is worth more
speedFactor  = lerp(1.0, 1.5, clamp((v_avg − 60 km/h) / 140 km/h, 0, 1))
durationBonus = 50 per full 5 s held, max 400
```

Example: a 180 m wheelie held 6.2 s at 32° average on a bike with `θ_b = 48.7°` at 105 km/h → `angleFactor = 1.50`, `speedFactor = 1.16`, `180·2·1.5·1.16 = 626`, plus one 5 s block `50`, total `$676`. A loop-out forfeits the current wheelie's money; a Slam landing halves it.

---

## 8. Crash physics

### 8.1 Rider as ragdoll

The rider is a separate set of Rigidbodies (pelvis, spine, head, two upper/lower arms, two upper/lower legs: 11 bodies, capsule and sphere colliders, `CharacterJoint`s between them) that is **joint-attached to the bike** while riding: pelvis to seat via a `ConfigurableJoint` with locked linear and limited angular freedom, hands to bars and feet to pegs via `FixedJoint`s with break forces. While attached, the ragdoll is kinematic-driven to the rider pose (lean, tuck, weight shift) so it reads as an animated rider, and its mass contributes to the bike's CoM via the computed `centerOfMass` (the ragdoll bodies are not simulated for the CoM; Core's model does that).

### 8.2 Release triggers

| Trigger | Threshold (tunable) |
|---|---|
| Collision impulse on the bike | `impulse / m_total > 6.0 m/s` of velocity change in one step, or `> 9.0 m/s` over 0.1 s |
| Extreme lean | lean > 65° (past `f_lean`'s lowside point) or lean > 50° with lateral slip > 35% for 0.15 s |
| Loop-out | §7.5 |
| Front washout | front lateral slip > 40% with lean > 30° |
| Highside | lateral slip recovers from > 30% to < 10% in less than 0.1 s while leaned > 35° (snap grip) |
| Head/torso collider hits an object | any contact with a non-bike collider while attached (e.g. mirror hits a truck) |

On release every joint is destroyed, the ragdoll bodies inherit the bike's velocity, an impulse from the trigger is applied, and the bike becomes a free Rigidbody with its engine cut and its wheels unpowered.

### 8.3 Severity

```
severity = clamp( v_impact / 40 m/s · (0.5 + 0.5·|cos(impactAngle)|) · orientationFactor, 0, 1 )
```

`orientationFactor` is 1.0 for frontal bike-first impacts, 0.7 for lowsides (rider slides), 1.3 for highsides and loop-outs (rider launched). Severity drives: camera shake, the ragdoll's joint spring damping (higher severity = looser), the crash audio layer mix, the summary text, and nothing else; there is no damage model.

### 8.4 Crash resolution

After release the crash camera runs (§4.3). The traffic AI treats the sliding bike and rider as obstacles and brakes (§9.3). After 2.5 s the run ends. The ragdoll and bike are returned to their pools on the next run start.

---

## 9. Traffic system

### 9.1 Vehicle archetypes

All vehicles are built from primitives (body cube, cabin cube, cylinder wheels, emissive quads for lights) sized from the table. Dimensions are metres, speeds km/h, acceleration m/s², braking m/s² (comfortable / emergency).

| Archetype | L × W × H | Mass (kg) | Cruise speed range | Accel | Brake (comf / emerg) | Lane-change rate | Behaviour notes |
|---|---|---|---|---|---|---|---|
| Motorcycle | 2.1 × 0.8 × 1.2 | 220 | 100–160 | 4.0 | 3.0 / 8.0 | high | Lane-splits occasionally; small, hard to see at night. |
| Smart car | 2.7 × 1.7 × 1.6 | 950 | 80–115 | 2.0 | 2.5 / 7.0 | low | Slow, sits in middle lanes, erratic lane changes. |
| Compact | 4.1 × 1.8 × 1.5 | 1250 | 90–130 | 2.5 | 2.5 / 7.5 | medium | Baseline driver. |
| Sedan | 4.8 × 1.85 × 1.45 | 1550 | 95–135 | 2.6 | 2.5 / 7.5 | medium | Baseline driver, slightly faster. |
| Sports car | 4.5 × 1.9 × 1.3 | 1450 | 110–170 | 4.5 | 3.0 / 8.5 | high | Weaves, tailgates, overtakes; rare. |
| SUV | 4.9 × 2.0 × 1.8 | 2200 | 90–125 | 2.2 | 2.3 / 6.5 | medium | Blocks sight lines. |
| Pickup | 5.6 × 2.0 × 1.9 | 2400 | 85–120 | 2.0 | 2.2 / 6.0 | low-medium | Long, blocks sight lines, slow lane changes. |
| Box truck | 7.5 × 2.4 × 3.3 | 5500 | 80–100 | 1.2 | 1.8 / 5.0 | low | Slow, wide, long braking; its spray is heavy. |
| Semi | 18.0 × 2.55 × 4.0 | 18000 | 80–95 | 0.8 | 1.5 / 4.0 | very low | Right lanes only; never changes lane on a 2-lane road; strongest spray and wind wake. |

Spawn weights depend on archetype (city streets exclude semis; highways favour sedans and SUVs) and on difficulty (§11).

### 9.2 Lane system

Each segment exposes **lane splines** (one per lane per direction, plus merge splines for reductions). A vehicle has a `laneIndex`, a distance `s` along the spline, a lateral offset for lane-change blending, and a target speed. Vehicles are kinematic Rigidbodies moved along splines; they do not use wheel physics. The player's bike collides with their colliders normally. Oncoming traffic exists on city streets and boulevards (separated by a median on highways) and is purely a hazard at intersections and when the player crosses the centre line.

### 9.3 AI state machine

Core's `TrafficBrain` evaluates each vehicle at 10 Hz (staggered) and outputs a target speed, a lane-change intent and a signal state. Runtime applies it with smoothing.

| State | Entry | Behaviour | Exit |
|---|---|---|---|
| **Cruise** | default | Hold `cruiseSpeed` (sampled per vehicle from the archetype range × difficulty speed variation). | Vehicle ahead within following distance → Follow |
| **Follow** | gap < `t_follow · v` | Match the leader's speed with a 2.0 s time headway (1.4 s for sports cars, 2.6 s for trucks); evaluate overtaking every 1.5 s. | Gap opens → Cruise; overtaking condition → LaneChange |
| **LaneChange** | wants faster lane, or lane ends, or leader far slower | Signal for 1.0–1.5 s, verify gap in target lane (ahead ≥ 1.2 s headway, behind ≥ 1.5 s at the rear vehicle's speed), blend laterally over 2.5 s (3.5 s for trucks). | Blend complete → Cruise/Follow; gap closed during signal → abort |
| **Merge** | lane reduction ahead within 150 m | As LaneChange but mandatory; slows down progressively (down to 50% speed) to find a gap; zip-merge priority alternates. | Merged → Cruise |
| **Brake** | obstacle ahead decelerating hard, crash debris, or the player cutting in with < 0.6 s headway | Emergency braking; hazard lights if stopped. | Obstacle clears → Follow |
| **Mistake** | random, probability per minute scaled by difficulty | One of: late signal (0.3 s), drift 0.4 m into the neighbouring lane for 2 s, brake-check (−3 m/s² for 1 s), unsignalled lane change, sudden slow-down to 70%. | Timer → previous state |

All vehicles also react to neighbours: if a neighbour begins a lane change toward them, they ease off 10%; if the player passes within 0.5 m at > 40 km/h relative speed, there is a 30% chance of a "startle" (0.2 s brake tap, horn).

### 9.4 Merging

Zip merging on lane reductions uses a shared "merge token" per reduction segment that alternates between the ending lane and the surviving lane. A merging vehicle signals, aligns its speed to the surviving lane's gap, and moves over when the gap is confirmed. Trucks merge early (300 m before the taper). The player has no priority and will be merged into; the merging vehicle's signal is the warning.

### 9.5 Lane-splitting detection

A **lane split** is awarded when the bike passes between two vehicles that are:

- in adjacent lanes,
- longitudinally overlapping by at least 1.0 m at the moment the bike's centre passes the rear of the first one,
- with lateral clearance (gap between their colliders minus bike width) ≤ 1.4 m,

and the bike is moving at least 30 km/h faster than the slower of the two. Each pair is credited once. Money per split is `10 + 15·(1 − clearance/1.4)`, so tighter splits pay up to `$25`. Consecutive splits within 2 s build a combo multiplier (×1.1 per step, cap ×2.0).

### 9.6 Near-miss detection

A **near miss** is credited when:

- The gap between the side of the bike and the side of a vehicle drops below 0.9 m while the two are alongside (oriented-box test at 100 Hz; a leaning bike is measured at the tyres and at bar height, and the smaller gap counts),
- the relative speed at that moment is over 8 m/s (29 km/h),
- no collision occurs during the encounter,
- and the encounter ends (the vehicle is no longer alongside).

The gap and the relative speed that count are those of the same instant, the one that pays most. Money per near miss is `25 · (1 + (relSpeed − 40)/100) · proximityFactor`, where the speed term never falls below 1 and `proximityFactor` rises from 1.0 at 0.6 m (and beyond, up to the 0.9 m limit) to 2.0 at 0.15 m. Near misses and lane splits share the combo multiplier. A near miss during a wheelie adds a flat `$40` "no-hands" bonus.

### 9.7 Spawning and density

Vehicles spawn on segments ahead of the player at a density expressed in vehicles per km per lane (§11) with a minimum spawn headway of 1.0 s between vehicles in the same lane. Vehicles that fall more than 250 m behind the player are returned to the pool. The spawn pool holds 120 vehicles.

---

## 10. Police and failure

### 10.1 Threat model

The police are first of all a **pressure**: a minimum speed requirement and a threat meter, which alone decides when a slow rider is caught. The pursuit behind it is also visible: from threat 0.45 a patrol car, from 0.75 up to three, chase the rider along the road (`Docs/areas/Police.md`). They pass traffic, close up to the rear wheel, never ram, and break off once the threat is below 0.2. Sirens grow in the audio mix as the threat rises, and at high threat a pair of red/blue strobes flickers at the bottom edge of the screen (and in the mirrors in first person).

### 10.2 Minimum speed curve

```
v_min(t) = v_base + (v_cap − v_base) · (1 − e^(−t / τ_police))
```

| Parameter | Default |
|---|---|
| `v_base` | 80 km/h |
| `v_cap` | 200 km/h |
| `τ_police` | 240 s |

So `v_min` is 80 km/h at the start, ~128 km/h after 2 minutes, ~158 after 4, ~180 after 7, approaching 200. A bike never has to hold more than 80 % of its own top speed (§12.3): for the 165 km/h entry bike the curve climbs toward 132 km/h, for the 205 km/h Kestrel toward 164, so a slow bike makes long runs hard rather than impossible. On a wet road the minimum is multiplied by the square root of the grip, which is what corner speed scales with (≈157 instead of 200 km/h when soaked). `v_min` is shown on the speedometer as a red tick.

### 10.3 Threat meter

```
dThreat/dt = +k_rise · clamp((v_min − v) / 40 km/h, 0, 1.5)     if v < v_min
           = −k_fall                                             if v ≥ v_min
```

| Parameter | Default |
|---|---|
| `k_rise` | 1/8 s⁻¹ (full meter in 8 s at 40 km/h below the minimum, 5.3 s at 60 below) |
| `k_fall` | 1/4 s⁻¹ (empties in 4 s) |
| Grace period after spawn | 10 s, no threat |

Threat reaching 1.0 ends the run as "Caught".

### 10.4 Warnings

| Threat | Warning |
|---|---|
| > 0.0 and `v < v_min` | Speedometer digits turn amber; speed-up chevrons appear. |
| > 0.4 | Siren layer audible; "POLICE" tag on HUD with meter. |
| > 0.7 | Strobes at screen edges; heartbeat low-pass on the music/wind bed; rumble pulse. |
| 1.0 | "CAUGHT" overlay, siren crescendo, run end. |

---

## 11. Progressive difficulty

Difficulty is a function of **run time** `t` (seconds) and **distance** `d` (km), combined into a single `difficulty ∈ [0,1]`:

```
difficulty = clamp( 0.6 · (1 − e^(−t/300)) + 0.4 · (1 − e^(−d/15)), 0, 1 )
```

All curves live in Core (`DifficultyCurves`) and are unit-tested for monotonicity and caps.

| Parameter | At difficulty 0 | At difficulty 1 (cap) | Shape |
|---|---|---|---|
| Traffic density (veh/km/lane) | 6 | 16 | linear |
| Lane reduction frequency (per km) | 0.15 | 0.6 | linear |
| Probability a segment has ≤ 2 lanes | 0.2 | 0.55 | linear |
| Driver mistake rate (per vehicle per minute) | 0.05 | 0.5 | ease-in |
| Cruise speed variation (σ as fraction of mean) | 0.06 | 0.18 | linear |
| Sports car / motorcycle spawn weight | ×1 | ×3 | linear |
| Semi and box truck spawn weight | ×1 | ×2 | linear |
| Aggressiveness (headway scale) | 1.0 | 0.6 | linear |
| Rain probability per transition | 0.15 | 0.4 | linear |
| Police `v_min` | see §10.2 (time-based, independent) | | |

Difficulty never decreases within a run. A "Chill" option in Settings scales difficulty by 0.6 and halves money.

---

## 12. Progression and economy

### 12.1 Money per run

```
money = distanceMoney + wheelieMoney + nearMissMoney + laneSplitMoney + milestoneMoney
distanceMoney  = 100 · distance_km · speedBonus
speedBonus     = 1 + 0.5 · clamp((avgSpeed − 120 km/h) / 120 km/h, 0, 1)
milestoneMoney = 200 at 5 km, 500 at 10 km, 1000 at 20 km, 2500 at 40 km (cumulative)
```

**Example run:** 12.4 km in 5 m 10 s, average 144 km/h, 3 wheelies worth $676 + $210 + $95, 14 near misses averaging $38 with combos totalling $610, 22 lane splits totalling $340.

| Component | Amount |
|---|---|
| Distance: `100 · 12.4 · (1 + 0.5·0.2)` | $1,364 |
| Wheelies | $981 |
| Near misses | $610 |
| Lane splits | $340 |
| Milestones: 5 km + 10 km | $700 |
| **Total** | **$3,995** |

A cautious 8 km run with no tricks earns about $1,000; an expert 25 km run with constant tricks earns $8,000–12,000. The entry bike is owned from the start; the hyperbike costs the equivalent of roughly 25 expert runs.

### 12.2 Starting state

$0, the entry bike, the default outfit (black helmet, black jacket, jeans, black gloves, black boots).

### 12.3 Bike roster

Names are fictional. "Wheelie character" summarises `a/h` and the lift threshold with a neutral rider.

| Bike | Class | Power (hp) | Torque (N·m) | Wet mass (kg) | 0–100 km/h | Top speed | Braking 100–0 | Handling (τ_lean @100) | Lean response | Wheelie character | Price |
|---|---|---|---|---|---|---|---|---|---|---|---|
| **Vespo 400** | entry twin | 45 | 37 | 168 | 5.8 s | 165 km/h | 42 m | 0.26 s | quick, light | Needs weight back and 1st gear; very forgiving (θ_b 52°) | owned |
| **Kestrel 650** | middleweight twin | 72 | 64 | 190 | 4.3 s | 205 km/h | 40 m | 0.30 s | neutral | Lifts in 1st with weight back; θ_b 50° | $9,500 |
| **Strada 900** | naked triple | 118 | 93 | 196 | 3.4 s | 240 km/h | 39 m | 0.32 s | playful, wide bars | Power wheelies in 1st, clutch-feel in 2nd; θ_b 48° | $22,000 |
| **Raiton 1000R** | litre sport | 198 | 113 | 201 | 3.0 s | 299 km/h | 38 m | 0.34 s | precise, stable | Wheelies in 1st–2nd, 3rd with weight back; θ_b 47° | $48,000 |
| **Corsa V4 S** | superbike | 214 | 124 | 198 | 2.9 s | 305 km/h | 36 m | 0.33 s | razor, winglets | Lifts in 3rd; winglets steady the front above 200 km/h; θ_b 46° | $85,000 |
| **Hyperion 1400 R** | hyperbike | 205 | 158 | 232 | 3.1 s | 312 km/h | 41 m | 0.42 s | heavy, planted | Torque lifts it in 2nd with a neutral rider; heavy → slow to loop but slow to save; θ_b 45° | $140,000 |

Each bike is a data asset (`BikeSpec`, generated by `NoHesi.Editor`) holding the torque curve, gear ratios, mass, CoM, suspension, tyre, aero and audio synthesis parameters.

### 12.4 Upgrades

Each bike has six upgrade tracks with three tiers. Tier prices are a fraction of bike price: 8%, 15%, 25%. Effects are multiplicative on the `BikeSpec` and applied by Core's `UpgradeCatalog.Apply` (through `Economy.ResolveSpec`, which adds the gear), which is unit-tested.

| Track | Tier 1 | Tier 2 | Tier 3 | Physics effect |
|---|---|---|---|---|
| **Engine** | +6% torque curve | +12% | +18%, +300 RPM redline | Scales `Powertrain` torque table; raises `a_x`, lift becomes easier, top speed rises via drag balance. |
| **ECU** | throttle map sharpness 0.8→1.0 | quickshifter (shift cut 0.12→0.05 s) | launch control + traction control toggle, rev limiter softer | Changes throttle→torque mapping curve; TC limits rear slip to 15% (reduces power wheelies when on). |
| **Suspension** | +10% spring, +15% damping | +20% / +30% | +30% / +45%, adjustable preload | Less pitch/dive, `τ_lean` −5/−10/−15%, better landing quality margins. |
| **Brakes** | +10% max brake torque | +20%, less fade | +30%, sport ABS calibration (intervenes later) | Shorter stopping, more stoppie risk, more rear-brake authority for wheelie control (+10% `M_rb,max` per tier). The ABS releases at 12 % slip at full strength; the tyre's peak is at 20 %, so a lower slip target would lengthen every stop (by up to 14 % at 9 %) and the race tier lets the wheel work closer to the peak instead. |
| **Tyres** | `μ_peak` 1.25→1.29, wet floor 0.62→0.66 | 1.33 / 0.69 | 1.38 / 0.72, faster warm-up | Scales `TyreGripModel`; raises lean-limit grip. |
| **Handling** | steering damper | lighter wheels (−3% `I_P`, −5% `τ_lean`) | race geometry (`τ_lean` −12%, self-righting +10%) | Changes lean response and inertia. |

### 12.5 Rider gear

Gear is cosmetic plus a helmet-specific visor overlay shape in first person. Items are built from primitives and coloured materials on the ragdoll bodies. Prices are deliberately modest so gear is a between-bikes purchase.

| Slot | Items (price) |
|---|---|
| Helmet | Matte Black ($0), Neon Visor ($800, cyan tint), Retro Open-Face ($1,200, wider aperture, more rain), Race Carbon ($2,500, narrow aperture, less rain), Chrome ($3,000) |
| Jacket | Black Leather ($0), Vice Pink ($900), Cyan Stripe ($900), Race Hump White ($2,000), Denim ($600) |
| Pants | Jeans ($0), Black Leather ($700), White Race ($1,500), Cargo ($500) |
| Gloves | Black ($0), White ($300), Neon ($400) |
| Boots | Black ($0), White Race ($600), Hi-Tops ($400) |
| Full outfit | Vice Nights (magenta/cyan, $5,000), Pure Race (white/carbon, $8,000), Stealth (all matte black, $4,000); buying an outfit unlocks all its pieces individually |

### 12.6 Save data schema

JSON in `Application.persistentDataPath/nohesi_save.json`, written atomically (temp file then rename). Serialised by Core's `SaveData` types with a plain JSON serialiser so Core tests can round-trip them without Unity. `version` is checked on load and migrated by `SaveMigrations`. The game writes the member names of `SaveData` (`ownedBikeIds`, `distanceM`, …, in SI units); the shape below is the human-readable one, which the reader accepts as well.

```json
{
  "version": 2,
  "money": 12450,
  "ownedBikes": ["vespo400", "kestrel650"],
  "selectedBike": "kestrel650",
  "upgrades": {
    "kestrel650": { "engine": 1, "ecu": 0, "suspension": 2, "brakes": 1, "tyres": 1, "handling": 0 }
  },
  "ownedGear": ["helmet.black", "jacket.black", "pants.jeans", "gloves.black", "boots.black", "helmet.neon"],
  "equippedGear": { "helmet": "helmet.neon", "jacket": "jacket.black", "pants": "pants.jeans", "gloves": "gloves.black", "boots": "boots.black" },
  "stats": {
    "totalDistanceKm": 143.2, "totalRuns": 31, "bestDistanceKm": 25.6, "bestMoney": 9120,
    "longestWheelieM": 412.0, "longestWheelieS": 14.1, "bestNearMissCombo": 9, "topSpeedKmh": 301.4
  },
  "settings": {
    "units": "kmh", "cameraMode": "first", "wheelieAssist": false, "autoGearbox": true, "abs": true,
    "stabilityAssist": false, "tractionControl": true, "expertSteering": false, "rumbleIntensity": 0.7,
    "chill": false, "minimalHud": false, "qualityPreset": "medium", "masterVolume": 0.8,
    "bindings": { "Throttle": "w", "FrontBrake": "space", "RearBrake": "s", "SteerLeft": "a", "SteerRight": "d",
                  "WeightForward": "up", "WeightBack": "down", "CameraToggle": "c", "WheelieAssist": "v" },
    "gamepadBindings": { "Throttle": "axis:10", "FrontBrake": "axis:9", "RearBrake": "button:4" }
  },
  "lastRun": { "seed": 918273645, "distanceKm": 12.4, "money": 3995, "cause": "crash" }
}
```

Save is written: after every run summary, after every shop transaction, after settings changes, and on application quit. A corrupt file is renamed `.corrupt` and the backup of the previous save (`.bak`) is loaded, or a fresh save when there is none; the player is told which.

---

## 13. UI, HUD and menus

All UI is **UI Toolkit**, built in code by the Runtime controllers with inline styles (no UXML or USS assets; the default runtime theme is the only style sheet). No uGUI, no IMGUI outside the editor.

### 13.1 HUD layout

```
┌──────────────────────────────────────────────────────────────────┐
│ $ 12,450  (+385)                         ▲ Lane ends 180 m      │
│                                          ◄ Left curve 400 m     │
│                                                                   │
│                                                                   │
│                                                                   │
│                                                                   │
│ POLICE ▮▮▮▯▯                                           ▕ wheelie │
│                                                        ▕ arc     │
│  ┌ minimap ┐    247 km/h   ◄── min 158                           │
│  │   ↑     │    ▮▮▮▮▮▮▮▮▮▯▯▯  11,200 rpm   G5                     │
│  └─────────┘    run 12.4 km   odo 143.2 km                       │
└──────────────────────────────────────────────────────────────────┘
```

| Element | Behaviour |
|---|---|
| Digital speedometer | Large, bottom centre; unit label; red tick for `v_min`; digits amber when below `v_min`. |
| Gear and tachometer | Gear number next to speed; tachometer bar with redline zone; flashes on limiter. |
| Odometer and run distance | Small, under the speed. |
| Money | Top-left with floating "+$" deltas for each bonus (near miss, split, wheelie) that fly in from the event's screen position. |
| Minimap | Bottom-left, 1 km ahead, lanes drawn, vehicles as dots, lane reductions as orange tapers. |
| Upcoming | Top-right strip: next two events (curve direction and radius class, lane reduction, tunnel, bridge, intersection) with distance. |
| Police warning | Left, §10.4. |
| Wheelie balance indicator | §7.7. |
| Combo | Small multiplier near the money when > ×1. |
| Units | Toggle in Settings and with the units action; affects speed, distance, odometer. |

The HUD never draws inside the central 40% × 40% of the screen. A "Minimal HUD" option keeps only speed, police and wheelie arc.

### 13.2 Menus

| Screen | Content |
|---|---|
| Main menu | Ride, Garage, Shop, Stats, Settings, Quit. Background: a slowly orbiting camera on the generated city at sunset. |
| Garage | Owned bikes as a horizontal carousel with stat bars (power, torque, weight, acceleration, top speed, braking, handling, lean response, wheelie), equipped upgrades, equipped gear; Select; camera-mode and assist toggles for the next run. |
| Shop → Bikes | Roster with prices and comparisons against the selected bike; purchase confirmation. |
| Shop → Upgrades | Six tracks for the selected bike with tier descriptions in physical terms ("Spring +20%, damping +30%: less dive, lean response 10% quicker"). |
| Shop → Gear | Slots with item grid, live preview on the rider model. |
| Stats | Lifetime stats and personal bests. |
| Settings | Controls (rebinding with "press a key" capture, gamepad axis capture), Gameplay (assists, Expert steering, units, chill, Minimal HUD), Graphics (preset, resolution, vsync, motion blur, rain quality), Audio (master, engine, environment, UI). |
| Pause | Resume, Restart run (confirms), Settings, Quit to menu (confirms). |
| Run summary | §2.5. |

Navigation is fully gamepad-navigable using UI Toolkit focus; the first focusable element is focused on screen open.

---

## 14. Audio

All audio is **synthesised at runtime** because no audio assets exist. The `ProceduralAudio` system in Runtime builds `AudioClip`s procedurally at load (short loops, impulses) and streams continuous sources through `OnAudioFilterRead` where real-time parameterisation is needed (engine, wind). Each generator has an asset swap point (§17).

| Source | Synthesis | Parameters |
|---|---|---|
| **Engine** | Per-cylinder pulse train (bike-specific cylinder count and firing order): saw+pulse oscillators at `RPM/60 · cylinders/2` Hz with harmonics, band-passed through a resonant "airbox" filter, plus throttle-dependent noise for intake. | RPM, throttle load, gear; exhaust tone per bike (twin thump, triple howl, inline-four scream, V4 bark). |
| **Exhaust pops** | Short filtered noise bursts on throttle close above 60% RPM, random 0.1–0.4 s. | overrun |
| **Gear change** | 50 ms engine cut (silence) + click transient + clutch "chirp". | quickshifter shortens it |
| **Tyres** | Filtered pink noise; pitch and level from slip; a squeal resonance appears above 20% slip (dry) and a hiss replaces it on wet. | slip, load, wetness, surface |
| **Wind** | Low-passed white noise with cutoff rising with speed; stereo flutter above 150 km/h; helmet resonance in first person (narrow band-pass boost around 180 Hz). | speed, camera mode, tuck |
| **Traffic** | Each vehicle: a low engine drone (archetype pitch), tyre hum, and horn (two-tone square). Doppler on. | speed, distance |
| **Rain** | Dense filtered-noise crackle with level from `R_app`; droplets on the visor are individual short ticks in first person. Tunnel entry adds reverb and cuts the rain. | `R_app`, camera mode |
| **Sirens** | Two-tone sweep (wail) and yelp, chorused; level from threat. | threat |
| **Collisions** | Metallic impact transient (bandpassed noise with decaying resonances) scaled by severity; scrape loop while sliding. | severity, slide velocity |
| **Near miss / lane split** | Whoosh: band-passed noise with a quick pitch drop and a stereo sweep in the direction of the passed vehicle. | relative speed, side |
| **UI** | Short sine blips and clicks. | |

Mix: master, engine, environment (wind/rain/traffic), effects, UI. The engine is side-chained to duck the environment bed by 3 dB at high RPM. An audio low-pass on everything but the siren is applied at threat > 0.7.

---

## 15. Performance and optimisation

Target: **60 FPS** at 1080p on the Medium preset, 100 Hz physics (`Time.fixedDeltaTime = 0.01`; every gain in the physics, wheelie and crash models is tuned at this step).

| Technique | Detail |
|---|---|
| **Pooling** | Segments (12), vehicles (120), particles (spray, sparks), audio sources (32), floating money labels. Nothing is instantiated during a run after warm-up. |
| **LODs** | Generated meshes have two LODs (full and a flat box/billboard quad) with a `LODGroup`; vehicles beyond 150 m use the box LOD and no wheels; buildings beyond 400 m are single cubes with emissive windows texture. |
| **Culling** | Segment dressing beyond 1.2 km is disabled; URP renderer uses occlusion-free frustum culling only (no baked occlusion since the world is dynamic). |
| **Physics** | Only the player bike and ragdoll use full dynamics. Traffic is kinematic on splines with simple box colliders. Collision layers: player–traffic, player–world, ragdoll–everything, traffic–nothing. |
| **AI** | 10 Hz staggered updates, Core decisions are allocation-free structs. |
| **Rendering** | URP Forward+, one directional light, up to 16 real-time point lights (street lamps near the player are the only ones), SSAO off below High, motion blur post-process only at Medium and above. |
| **Scalable settings** | Presets Low/Medium/High/Ultra change: render scale (0.75–1.0), shadow distance (40–200 m), shadow cascades (1–4), rain particle count (300–3000), traffic LOD distance, post-processing, droplet overlay resolution. |
| **GC** | No per-frame allocations in Runtime update loops (verified with the Profiler in PlayMode tests); strings on the HUD use cached labels updated only on change. |
| **Audio** | `OnAudioFilterRead` generators are branch-free inner loops; at most 2 streaming generators (engine, wind), everything else is pre-rendered clips. |

Budget per frame (Medium, 16.6 ms): rendering 9 ms, physics 2.5 ms (1–2 fixed steps: 100 Hz against 60 FPS averages 1.67 per frame), scripts 2 ms, audio 1 ms, UI 0.5 ms, headroom 1.6 ms.

---

## 16. Testing strategy

Three layers:

1. **Core unit tests** (`NoHesi.Tests.EditMode`, NUnit, no Unity references): run inside Unity's Test Runner and under plain `dotnet test` via `Tools/CoreTests`. These are fast, deterministic and cover every formula in this document.
2. **PlayMode tests** (`NoHesi.Tests.PlayMode`): build a minimal scene with the bootstrap scripts, run the real Rigidbody physics for a fixed number of steps, and assert on outcomes.
3. **Compile check** (`Tools/CompileCheck`): compiles Core, Runtime and the test assemblies against Unity reference assemblies outside the editor so CI catches API breaks early.

### 16.1 The 16 named scenarios

| # | Scenario | Layer | Verification |
|---|---|---|---|
| 1 | `BalancePoint_AngleMatchesGeometry` | Core | For several `(a, h)` pairs, `BalancePointModel.BalanceAngle` equals `atan(a/h)` to 1e-4 rad, and `x(θ_b) == 0`. |
| 2 | `Wheelie_LiftThresholdScalesWithRiderPosition` | Core | Lift acceleration `g·a/h` is lower with the rider back than neutral than forward; neutral equals 1.14 g ± 0.02 for the reference bike. |
| 3 | `Wheelie_LoopOutPastBalancePoint` | Core | Integrating the moment equation from `θ_b + 1°` with zero throttle and zero brake produces increasing `θ`; from `θ_b − 1°` it decreases. Rear brake at `M_rb,max` from `θ_b + 8°` within 0.25 s brings `θ̇` negative. |
| 4 | `Lean_TargetFollowsSpeedCurve` | Core | `LeanModel.TargetLean(s=1, v)` is 0.25·φ_max at 0 km/h, φ_max at ≥ 90 km/h, monotonic between, and never exceeds φ_max. |
| 5 | `Lean_ResponseTimeWithinTargets` | Core | Second-order response reaches 45° from 0 at 100 km/h in 0.45–0.60 s with the reference bike; Handling Tier 3 makes it at least 10% faster. |
| 6 | `Countersteer_InitialSteerOpposesInput` | Core | A step steer input to +1 at 100 km/h produces a negative initial steer angle that decays to a small positive steady value. Below 30 km/h the sign is positive from the start. |
| 7 | `TyreGrip_WetnessAndLeanReduceGrip` | Core | `μ(W=1) = μ_peak · wetGripFloor`; `μ` is non-increasing in `W` and in lean beyond 45°; friction circle never lets combined demand exceed `μ·F_z`. |
| 8 | `Rain_SpeedScalesApparentIntensityAndWetnessIntegrates` | Core | `R_app` curve matches the table; wetness reaches ≥ 0.95 after 90 s at `R=1`, and decays to ≤ 0.1 after 300 s in a tunnel. |
| 9 | `Traffic_FollowKeepsHeadway` | Core | A follower behind a leader at constant speed settles at a gap within 5% of `t_follow · v`; when the leader brakes at 2.5 m/s² the gap never goes below 0.5 s. |
| 10 | `Traffic_LaneChangeSignalsBeforeMoving` | Core | `TrafficBrain` emits `signal` at least 1.0 s before the lateral offset leaves zero, and aborts if the target gap closes during the signal phase. |
| 11 | `Traffic_MergeCompletesBeforeTaperEnd` | Core | Ten vehicles in a closing lane with alternating merge tokens all reach the surviving lane before the taper end, with no two vehicles closer than 0.8 s headway. |
| 12 | `NearMiss_CreditedOnlyWithoutContact` | Core | Encounters within 0.9 m and over 8 m/s relative are credited exactly once; an encounter that includes a collision is not; money follows the §9.6 formula. |
| 13 | `Police_MinimumSpeedAndThreatCurves` | Core | `v_min(t)` is monotonic, equals `v_base` at `t=0`, is within 1 km/h of 128 at 120 s; threat reaches 1.0 in 8 s ± 0.1 at 40 km/h below `v_min`, and decays to 0 in 4 s. |
| 14 | `Economy_RunPayoutMatchesWorkedExample` | Core | The §12.1 example run yields $3,995; upgrades resolve to the §12.4 multipliers; buying with insufficient funds is rejected. |
| 15 | `SaveData_RoundTripAndMigration` | Core | Serialise → deserialise preserves every field; a `version: 0` document migrates to the current schema with defaults; corrupt JSON throws a typed exception. |
| 16 | `Bike_RidesUprightAndWheeliesInScene` | PlayMode | Bootstrap scene, reference bike: holds a straight line for 10 s at 100 km/h with lean < 2°; full throttle in 1st with weight back lifts the front wheel within 1.5 s; with throttle held and no brake the ragdoll releases (loop-out) within 4 s; 0–100 km/h time within 2.8–3.3 s; 100–0 braking within 34–42 m. |

Scenarios 1–15 run under `dotnet test` in seconds; scenario 16 runs in Unity's PlayMode Test Runner and is the gate for physics tuning changes. Every tunable named in this document is a public field of a Core settings struct, so the tests reference the same defaults the game uses.

---

## 17. Known limitations and asset swap points

| Area | Limitation | Swap point |
|---|---|---|
| **Visuals** | Everything is primitives and generated meshes. Bikes are boxes, cylinders and a capsule rider; vehicles are stacked cubes; buildings are cubes with emissive quads. | `WorldBootstrap`, `VehicleFactory`, `BikeFactory`, `RiderFactory` each expose a `MeshProvider` interface; a prefab-based provider can replace the primitive provider without touching physics, which is anchored to collider dimensions from data, not to meshes. |
| **Audio** | All synthesised. The engine is convincing in pitch behaviour but thin in timbre. | Every clip is swapped by name with `ProceduralAudio.Override(AudioClipNames.X, clip)`; for recorded engine loops set `EngineAudio.synthesis = Loops` and override the `engine_*` clips (a granular engine would replace `EngineSynth`). Parameter inputs (RPM, load, slip) stay the same. |
| **Input** | Legacy Input Manager only. Rebinding works through axis/key names; some gamepads need manual axis mapping. | `IInputSource` is the single seam; an `InputSystemSource` adapter is the documented follow-up. |
| **Traffic realism** | Kinematic splines; vehicles do not have suspension or physical collisions with each other; AI mistakes are scripted patterns. | `TrafficBrain` is Core and could drive dynamic Rigidbodies; the spline mover is one class. |
| **No damage model** | Crashes end runs; neither bike nor traffic deforms. | Severity (§8.3) is already computed and could drive a damage system. |
| **Police** | Up to three patrol cars built from primitives. They do not ram, box in or set road blocks; civilians move over for a siren only when they have a safe gap. | `PoliceVehicle.Build` is the only place that makes the car; `PursuitBrain` drives whatever body is put there. |
| **Lighting** | Fully real-time, no GI, no baked shadows; night scenes rely on emissives. | Standard URP lighting; a static art pass could bake lightmaps for fixed segment prefabs. |
| **World** | Linear streaming, no intersections to turn at, no free roam. | Segment graph could become branching; the generator already supports transition rules. |
| **Localisation** | English only; strings in a single table in Core. | `Strings` table is the seam. |
| **Platforms** | PC only. No touch controls. | – |

---

## 18. Glossary

| Term | Meaning |
|---|---|
| **Balance point** | The pitch angle `θ_b = atan(a/h)` at which the combined centre of mass is directly above the rear contact patch; gravity neither raises nor lowers the front wheel. |
| **Loop-out** | A wheelie that passes the balance point far enough that gravity rotates the bike onto its tail; a crash. |
| **Countersteer** | Briefly steering the front wheel away from the intended turn to initiate a lean. |
| **Lowside** | Crash in which the tyres lose grip while leaned and the bike slides out from under the rider. |
| **Highside** | Crash in which a sliding rear tyre suddenly regrips and flings the rider over the bike. |
| **Stoppie** | Lifting the rear wheel under hard front braking. |
| **Lane split** | Riding between two vehicles in adjacent lanes. |
| **Near miss** | Passing within 0.9 m of a vehicle at over 8 m/s (29 km/h) relative speed without contact. |
| **Headway** | Time gap between a vehicle and the one ahead, `gap / speed`. |
| **Zip merge** | Alternating merge from a closing lane into the surviving lane. |
| **Wetness `W`** | Road surface water level in [0,1] driving the grip multiplier. |
| **Apparent rain intensity `R_app`** | Rain as experienced by the rider, scaled with speed. |
| **`v_min`** | Police minimum speed requirement, rising over run time. |
| **Threat** | Police pressure meter in [0,1]; 1.0 ends the run. |
| **Segment** | A generated road piece with lane splines and dressing; the unit of world streaming. |
| **Archetype** | A traffic vehicle class with fixed dimensions, speeds and behaviour. |
| **Core / Runtime / Editor** | The three production assemblies: pure C# models, Unity MonoBehaviours, editor generation tools. |
| **`BikeSpec`** | Data asset holding every physical and audio parameter of a bike. |
| **`τ_lean`** | Time constant of the lean response; lower is quicker. |
| **`μ_peak`** | Peak tyre friction coefficient on dry asphalt. |
| **URP** | Universal Render Pipeline. |
| **UI Toolkit** | Unity's UXML/USS UI system used for all menus and the HUD. |
