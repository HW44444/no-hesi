# Crash area – rider ragdoll, separation, severity, run-ending

Owner files: `Assets/Scripts/Core/Crash/`, `Assets/Scripts/Runtime/Crash/`, `Assets/Tests/EditMode/Crash/`,
`Assets/Tests/PlayMode/Crash/`.

## 1. Design

Every decision is made by an engine-independent Core class; the MonoBehaviours read sensors and apply results.

```
MotorcycleController.FixedUpdate (order -100) → Telemetry, Velocity
BikeCollisionRelay (on the bike root)        → OnCollisionEnter/Stay forwarded as events
CrashSystem.FixedUpdate (order 60):
    collision of this step → impulse/mass, closing speed into Traffic/Police/Environment, impact angle, what was hit
    CrashDetector.Step     → timers/histories → CrashSeverity.ReleaseDecision → None/LowSide/HighSide/Collision/LoopOut/Fall
    on release:  controller.SetCrashed(true)
                 CrashSeverity.Severity01 (gear protection from Economy.GetProtection(save))
                 CrashSeverity.RagdollImpulse → RiderRagdoll.Release(velocity, angularVelocity)
                 CrashSeverity.BikeTumbleKick → Rigidbody.AddRelativeTorque(VelocityChange), frame friction up, rider mass off
                 RunEvents.RaiseCrashed(info) once (never for an event somebody else raised) + RunEvents.Notification
    after:       motor 0, brakes locked after brakeDelayS; respawn (ResetTo / RunStarted) re-arms and re-mounts
RiderRagdoll.LateUpdate (order 80): mounted pose from RiderPoseModel + TwoBoneIk (kinematic bones under RiderAnchor)
BikeDamageVisual.FixedUpdate (order 70): scrape sparks at the frame/ground contact above 3 m/s, fairing deformation on Crashed
```

### CrashSeverity (Core)

`Severity01(speed, impulsePerKg, impactAngleDeg, leanDeg, wasWheelie, protection01)`:

| term | formula | default |
|---|---|---|
| speed | piecewise linear through (0, 0), (10 m/s, 0.25), (30, 0.70), (60, 1.0), clamped | the dominant term |
| impulse | `clamp01(impulsePerKg / 25)` | a 25 m/s velocity change alone saturates |
| energy | `1 − (1 − speed)(1 − impulse)` | monotonic and bounded in both |
| angle | `lerp(0.5, 1, |cos(angle)|)` | head-on 1, glancing 0.5 (design §8.3) |
| lean | `lerp(1, 0.75, inverseLerp(35°, 70°, |lean|))` | a slide is gentler than a tumble |
| wheelie | × 1.3 when `wasWheelie` | launched, not slid (design's 1.3 for loop-outs/high-sides) |
| protection | × `(1 − 0.3 · protection01)` | up to 30 % less with full race gear |

`ReleaseDecision(inputs, thresholds)`, highest priority first: impulse > 6 m/s **or** closing speed > 9 m/s into a solid
object → Collision; loop-out flag → LoopOut; |lean| > 70° → Fall; (speed ≥ 3 m/s) rear grip snap while |lean| > 30° →
HighSide; front slip spike while |lean| > 35° → LowSide; |lean| > maxLean + 6° with both wheels down for > 0.1 s → LowSide.

`RagdollImpulse(severity, velocity, forward, up, right, lean, cause)` (m/s, rad/s; base + perSeverity × severity):
low-side keeps 0.9 of the velocity, 0.3+0.8 up, 0.5+1.5 into the lean, rolls into the lean; high-side keeps all of it,
3+5 up, 1+2 forward, 2+3 to the outside, 5+5 rad/s roll; collision keeps 0.55+0.3 of the pre-impact velocity, 2+4 up,
0.5+1 forward, 3+5 rad/s forward tumble; loop-out keeps 0.75, 1.5+2.5 backwards, −0.5 up (down), 3+4 rad/s backward
tumble; fall keeps all, 1+1.5 into the lean, 0.2 up.

`BikeTumbleKick(cause, severity, lean)` → angular velocity change (Core signs): loop-out +1.5+2 rad/s nose-up and
0.5+0.5 roll to the lean side (so it cannot balance on its tail); high-side −(4+4) roll to the outside + 1 yaw; low-side
2+2 roll into the lean, −(1+1) yaw (rear comes round); collision −(1.5+3) pitch (nose-down over the obstacle) + roll/yaw;
fall 1+1 roll with the lean.

### CrashDetector (Core)

Stateful stepper fed telemetry + the step's collision summary. Keeps: time over the lean limit with both wheels down
(reset when the lean comes back or a wheel lifts); the front slip history (a spike = slip ≥ 0.9 within 0.15 s of being
≤ 0.35, with a prior gripping state, front grounded); the rear slip history (armed when slip ≥ 0.7 while leaned past 30°,
snap = slip ≤ 0.15 within 0.1 s of that; disarmed when the window passes); the loop-out fallback (pitch > 82°, above
the WheelieSystem's 75° so the wheelie area normally calls it first).

### RiderPoseModel + TwoBoneIk (Core)

Mounted pose: torso pitch = 32° + 22°·max(w,0) − 14°·max(−w,0) + 18°·autoTuck (speed 40→55 m/s, only with w ≥ 0),
capped ±75°; pelvis slides ±0.10 m with `w` and drops 0.07 m in the tuck; torso hangs 30 % of the lean into the corner;
the head's world roll is 40 % of the lean (counter-roll 60 %, design §4.1), it cancels 85 % of the torso pitch (looks
ahead) and yaws 0.15°/° into the corner. `TwoBoneIk.Solve(root, target, pole, lenA, lenB)` is the analytic law-of-cosines
solver (reach clamped, bend plane from the pole, perpendicular fallback) used for both arms and legs.

### RiderRagdoll (Runtime)

Built in `Awake` from primitives: 11 bones (Pelvis, Torso, Head, UpperArm/LowerArm L/R, UpperLeg/LowerLeg L/R), each a
GameObject on layer Rider with a `Rigidbody` (mass = Dempster fraction × `spec.riderMassKg`, normalised so the parts sum
exactly), a `CapsuleCollider`/`SphereCollider`, a `RagdollPart` collision relay, visual capsules/spheres/boxes from
`PrimitiveFactory` (helmet + visor, hands as glove spheres, boots as boxes) and a `CharacterJoint` to the parent bone
(axis = local X, swing axis = local Z; limits: neck ±30/35/30, spine −20..35/25/15, shoulder −60..120/80/40, elbow
−5..135/5/5, hip −20..100/40/20, knee −135..5/5/5; projection on). Every bone's local +Y runs along the bone and local +Z
is its bend/forward hint, so the limits (relative to the straight build pose) stay meaningful in the riding pose.
Friction 0.6 / bounciness 0.05 through `collider.material` (type name avoided: it differs between Unity versions).
Gear colours: `GameServices.Save.Data.GetEquipped(slot)` → `GearCatalog.Get(id).colorHex` (catalog defaults, then the
Inspector fallbacks) for helmet (head), jacket (torso, arms), pants (pelvis, legs), gloves (hands), boots.

`Bind(controller)` stores the RiderAnchor, bar/peg targets (bars at `(±0.30, seat + 0.17, 0.33·wb)`, pegs at
`(±0.31, 0.40, −0.20)` like `MotorcycleBuilder`'s visuals) and the bike's non-wheel colliders. `Mount()` parents the
root under the anchor, makes every body kinematic and disables the colliders (a kinematic collider would shove the bike).
`LateUpdate` poses the bones from the smoothed `Telemetry.RiderWeight` / `LeanDeg` / speed. `Release(v, ω)` detaches the
root, re-enables the colliders, re-applies `Physics.IgnoreCollision` (intra-ragdoll and, by default, ragdoll↔bike: it is
cleared whenever a collider is disabled), scales the joint limit dampers by `jointLooseness`, makes the bodies dynamic
(speculative CCD) and sets each body's velocity to `v + ω × r` from the pelvis. `Impact` fires with impulse/kg for any
part hitting anything after the release. `Head`, `Pelvis`, `IsReleased`, `IsMounted`, `CenterOfMass`, `GetBone/GetBody`.

### CrashSystem (Runtime)

`[DefaultExecutionOrder(60)]`, finds the controller on its GameObject (or `GameServices.Player`), adds a
`BikeCollisionRelay` to the bike root, finds or builds a `RiderRagdoll` (child of the RiderAnchor) and mounts it;
registered as `GameServices.Get<CrashSystem>()`. The collision handler keeps the worst contact of the step
(impulse/mass, |relativeVelocity·normal| as the closing speed, `acos(|v̂·n|)` as the impact angle, the other object's
layer mapped to a constant tag string — no `tag` reads, no allocation). The pre-impact velocity is the velocity recorded
at the end of the previous step, so `CrashInfo.SpeedMs` is the speed the bike had before the wall took it.
`RunEvents.Crashed` from anyone else (the WheelieSystem's loop-out) is processed (release, tumble, severity recomputed
into `LastCrash`) but not re-raised; a `SetCrashed(true)` without any event (`adoptSilentCrashes`) is adopted and raised.
Public: `HasCrashed`, `LastCrash`, `CrashCameraFocus` (mid-point of bike CoM and pelvis), `Ragdoll`, `Detector`,
`Protection01`, `BrakesLocked`, `Bind(controller)`, `SetRagdoll(ragdoll)`, `ResetState()`.

### BikeDamageVisual (Runtime)

Sparks: a `ParticleSystem` built in code (world space, stretched billboards, additive-ish particle shader found by name,
emission rate 0, `Emit(EmitParams, 1)` per spark, no allocation per step) emitted at the frame/ground contact reported
by the relay's `OnCollisionStay` while the bike moves faster than `sparkMinSpeedMs`, rate scaling to `sparksPerSecond`
at `sparkFullSpeedMs`. Deformation: on `RunEvents.Crashed` the Fairing/Screen/Tank/Tail/Headlight/Bars primitives
under `BodyVisuals` are scaled down by up to `maxDeformation`, tilted by up to `maxTiltDeg` and shifted `maxShiftM`,
weighted by severity and decreasing per part; restored on respawn / `RunStarted`. Cosmetic only.

## 2. Tuning guide

**Detection (`CrashSystem.detection`)** – `collisionImpulsePerKg` (6 m/s) and `collisionClosingSpeedMs` (9 m/s): raise
for a more forgiving bike (brushing a car mirror at 2–3 m/s relative should stay a near miss). `lowSideLeanMarginDeg`
(6) + `lowSideGroundedS` (0.1): how far past `spec.maxLeanDeg` the bike may dip before it is a low-side.
`fallLeanDeg` (70): the hard limit. `frontSlipLow/Spike/SpikeWindowS` (0.35 / 0.9 / 0.15 s) and `frontSlipLeanDeg` (35):
front washout sensitivity — lower the spike level if washouts never fire in the real scene. `rearSlipHigh/Low/SnapWindowS`
(0.7 / 0.15 / 0.1 s), `highSideLeanDeg` (30): high-side sensitivity. `minSpeedForSlipCrashesMs` (3). `loopOutPitchDeg`
(82): keep above the WheelieSystem's `loopOutHardAngleDeg` (75).

**Severity (`severity`)** – `severityAt10/30/60Ms` (0.25 / 0.7 / 1): the whole curve. `impulseFullMs` (25),
`glancingFactor` (0.5), `leanSlideStartDeg/FullDeg/Factor` (35 / 70 / 0.75), `wheelieFactor` (1.3),
`maxProtectionReduction` (0.3). `protectionFromGear` reads the save.

**Ragdoll launch (`launch`)** – every cause has `keep` (fraction of the bike velocity), directional terms and a tumble
rate, each `base + perSev × severity`. Make high-sides more spectacular with `highSideUp/UpPerSev`; make collisions throw
the rider further with `collisionKeepPerSev`. `loosenessAtMin/MaxSeverity` (0.2 / 0.9) → joint dampers (a limp body at
high severity).

**Bike (`tumble`)** – the kicks per cause (rad/s); `crashFriction` (0.55, the builder's 0.15 would slide for ever);
`brakeDelayS` (1 s) and `crashBrakeTorqueNm` (4000) stop the wheels; `dropRiderMass` (on).

**Ragdoll (`RiderRagdoll`)** – dimensions and mass fractions (`bodyScale` for a bigger rider); `friction` (0.6 leather),
`bounciness` (0.05), `maxAngularVelocity` (20), `solverIterations` (12), `continuousCollision`; joint limits and
`limitDamper` (0.6) / `looseDamperFraction` (0.15); pose: `pose.*` (see the model), `poseSmoothing` (12/s),
`handTargetOffset`, `barFraction`, `footTargetLocal`, elbow/knee pole offsets; `collideWithBike` (off: the released rider
passes through the bike instead of being punched out of the overlapping mounted pose).

**Damage (`BikeDamageVisual`)** – `sparkMinSpeedMs` (3), `sparkFullSpeedMs` (25), `sparksPerSecond` (350), speed/up/life/
size ranges, colours, `maxSparks` (600); `maxDeformation` (0.18), `maxTiltDeg` (10), `maxShiftM` (0.04).

## 3. Public API

`CrashSystem`: `Controller`, `Ragdoll`, `Detector`, `HasCrashed`, `LastCrash`, `CrashCameraFocus`, `Protection01`,
`BrakesLocked`, `Bind(MotorcycleController)`, `SetRagdoll(RiderRagdoll)`, `ResetState()`.
`RiderRagdoll`: `Mount()`, `Release(Vector3 launchVelocity, Vector3 angularVelocity)`, `Bind(MotorcycleController)`,
`ApplyGearColours()`, `IsReleased`, `IsMounted`, `IsBuilt`, `Head`, `Pelvis`, `CenterOfMass`, `TotalMassKg`,
`GetBone/GetBody/GetCollider(Part)`, `jointLooseness`, `event Action<float> Impact`, `LastImpactPerKg`,
`MaxImpactPerKg`, `ImpactCount`. Bodies are on `Layers.Rider`; the head body is named `Head`.
`BikeCollisionRelay`: `event Action<Collision> Entered, Stayed`, `EnterCount`.
`BikeDamageVisual`: `Sparks`, `IsDeformed`, `AppliedSeverity`, `ApplyDeformation(float)`, `RestoreShape()`.
Core: `CrashSeverity.Severity01 / SpeedTerm / ReleaseDecision / ToCrashCause / RagdollImpulse / BikeTumbleKick`,
`CrashDetector`, `RiderPoseModel`, `TwoBoneIk`, `CrashVec`, the `ReleaseKind` enum and the settings structs.
Events: `RunEvents.Crashed(CrashInfo)` (once per crash), `RunEvents.Notification(cause text)`.

## 4. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Crash`, 91 tests): the calibration points,
monotonicity in speed (every 0.5 m/s to 80) and impulse, continuity at the knots, head-on vs glancing, protection bound
and monotonic, a 4-D grid for [0,1] and NaN-freedom, the decision table and priority order, detector timers over
20 000 nominal steps, the slip spike/snap windows, every launch direction and its monotonic energy, the tumble signs,
IK bone lengths/pole side/unreachable/degenerate cases and 5000-step smoothness, the pose model's directions.
PlayMode (`Assets/Tests/PlayMode/Crash/CrashScenarioTests.cs`): scenario 12 (35 m/s into a 1 m Environment block: Collision,
severity > 0.6, one event, bike < 10 m/s in 2 s, released pelvis > 2 m away, camera focus, impacts reported); scenario 13
(scripted `RaiseCrashed(LoopOut)` at 70° pitch: released, not re-raised, integrated nose-up rotation > 15° over 0.3 s,
rider separates, bike on its side/back within 4 s); the 3 m/s 75° fall (severity < 0.35, Cause Fall); ragdoll build
(11 bodies on Rider, mass sum, "Head", hands on the bars and feet on the pegs within 8 cm); the pose following the rider
weight; ResetTo re-mounting/re-arming; the damage visual deforming and restoring.

## 5. Limitations

* Unity is not installed here: the PlayMode scenarios are compile-checked only. The launch magnitudes, the 1 m wall in
  scenario 12 (chosen so the frame box hits it while the rider flies over) and the 0.3 s rotation window in scenario 13
  are the first things to re-check in the real scene.
* The reference assemblies are Unity 2021.3, so `PhysicMaterial`/`PhysicsMaterial` is never named (friction is set
  through `collider.material`), velocities are set with `AddForce(VelocityChange)` after the kinematic toggle and
  `Rigidbody.drag`/`angularDrag` are left at their defaults.
* The rider is attached by parenting + kinematic bodies rather than the design's ConfigurableJoint/FixedJoints: the
  design's "head/torso collider hits an object while attached" trigger is therefore not implemented (the colliders are
  off while mounted so a kinematic rider cannot shove the bike or traffic). A collision of the bike itself covers the
  same situations through the impulse/closing-speed rule.
* The ragdoll's mass is not simulated for the bike's CoM while mounted (the controller's `WeightTransferModel` does
  that, as the design prescribes); on release the rider's mass is removed from the bike's rigidbody.
* The joint limits are relative to the straight build pose; the mounted pose is inside every limit, but the twist of
  the hinge frames in the IK pose is approximate, so a small joint correction can be visible on the first frame after a
  release.
* `BikeDamageVisual` only reacts to contacts of the frame `BoxCollider`; WheelColliders never report contacts, so a
  bike sliding on its wheels only does not spark (correct: rubber does not spark).
* Gear protection is read from `GameServices.Save` (`Economy.GetProtection`); without a save service it is 0.
* `compile.sh Crash` alone cannot build (the area references `MotorcycleController`); use the full build.
