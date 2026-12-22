# Crash area – rider ragdoll, separation, severity, run-ending

Owner files: `Assets/Scripts/Core/Crash/`, `Assets/Scripts/Runtime/Crash/`, `Assets/Tests/EditMode/Crash/`,
`Assets/Tests/PlayMode/Crash/`.

## 1. Design

Every decision is made by an engine-independent Core class; the MonoBehaviours read sensors and apply results.

```
MotorcycleController.FixedUpdate (order -100) → Telemetry, Velocity
BikeCollisionRelay (on the bike root)        → OnCollisionEnter/Stay forwarded as events
CrashSystem.FixedUpdate (order 60):
    odometer jumped back (ResetTo while riding) → ResetState
    collision of this step → impulse/mass, closing speed into Traffic/Police/Environment, impact angle, what was hit, its velocity
    rider contact          → RiderRagdoll.MountedContact (head/torso swept sensors, hit normal) → relative speed, angle, what was touched, its velocity
    CrashDetector.Step     → timers/histories + LandingModel → CrashSeverity.ReleaseDecision
                             → None/LowSide/HighSide/Collision/LoopOut/Fall/ExtremeLean
    judged landing, no crash → controller.ApplyLanding(jitterS, speedLoss)  (Hard / Slam, design §7.6)
    on release:  CrashSeverity.Severity01(cause, …) (gear protection from Economy.GetProtection(save))
                 controller.SetCrashed(true)
                 CrashSeverity.LevelFrame → RagdollImpulseAgainst(seat velocity, obstacle velocity) → RiderRagdoll.Release(velocity, angularVelocity)
                 CrashSeverity.BikeTumbleKick → Rigidbody.AddTorque(VelocityChange) in the level frame, frame friction up, rider mass off
                 RunEvents.RaiseCrashed(info) once (never for an event somebody else raised) + RunEvents.Notification
    after:       motor 0, brakes locked after brakeDelayS; respawn (ResetTo / RunStarted) re-arms and re-mounts
RiderRagdoll.LateUpdate (order 80): mounted pose from RiderPoseModel + TwoBoneIk (kinematic bones under RiderAnchor)
RiderRagdoll.FixedUpdate: mounted → sweep the head/torso sensors; released → close the widened joint limits, let separated pairs collide again
BikeDamageVisual.FixedUpdate (order 70): scrape sparks at the frame/ground contact above 3 m/s, fairing deformation on Crashed
```

### CrashSeverity (Core)

`Severity01(cause, speed, impulsePerKg, impactAngleDeg, leanDeg, wasWheelie, protection01)`:

| term | formula | default |
|---|---|---|
| speed | piecewise linear through (0, 0), (10 m/s, 0.25), (30, 0.70), (60, 1.0), clamped | the dominant term |
| impulse | `clamp01(impulsePerKg / 25)` | a 25 m/s velocity change alone saturates |
| energy | `1 − (1 − speed)(1 − impulse)` | monotonic and bounded in both |
| angle | `lerp(0.5, 1, |cos(angle)|)` | head-on 1, glancing 0.5 (design §8.3) |
| orientation | `OrientationFactor(cause, lean, wasWheelie)`: 1.3 for a HighSide, a LoopOut and any crash out of a wheelie (launched); `lerp(1, 0.7, inverseLerp(35°, 70°, |lean|))` for a LowSide, ExtremeLean or Fall (the rider slides); 1 for a Collision | design §8.3's 1.3 / 0.7 / 1.0. A launch is never softened by the lean |
| protection | × `(1 − 0.3 · protection01)` | up to 30 % less with full race gear |

`ApplyProtection(severity, protection01)` puts the same gear factor on a severity that was not computed here: a system
that announces its own crash calls it before raising the event (`WheelieSystem.RaiseLoopOut` does, with
`CrashSystem.GearProtection01()`), so every listener and `LastCrash` see the protected number.

`ReleaseDecision(inputs, thresholds)`, highest priority first: impulse > 6 m/s **or** closing speed > 9 m/s into a solid
object **or** the rider's head/torso touching one at ≥ 1 m/s relative → Collision; loop-out flag → LoopOut;
|lean| > 70° → Fall; then (speed ≥ 3 m/s) landing washout → LowSide; rear grip snap while |lean| > 35° → HighSide;
front sliding while |lean| > 30° → LowSide (both gates as in design §8.2); a tyre sliding for 0.15 s while |lean| > 50° →
ExtremeLean; finally |lean| > maxLean + 6° with both wheels down for > 0.1 s → LowSide.

**The launch frame.** `LevelFrame(bikeForward, bikeRight, worldUp)` gives the frame every crash is launched in: the
bike's horizontal heading (ground track of the wheel plane: `right × up`, like `MotorcycleController.HeadingOf`), world
up and a horizontal right. The bike's own axes are never used: at the 60–82° of pitch a loop-out is called at, the
bike's −forward points into the road, and at 60° of lean its right points into the asphalt.

`RagdollImpulse(severity, velocity, forward, up, right, lean, cause)` (m/s, rad/s; base + perSeverity × severity) takes
that level frame. The angular velocity is a true world-space vector in Unity's **left-handed** frame and goes to
`Rigidbody.angularVelocity` unchanged: `+right` tumbles the rider forward, `+forward` rolls the rider LEFT, so a roll
to the right (into a right lean) is `−forward` (EditMode tests check the head's `ω × r` for every cause). Per cause:
low-side keeps 0.9 of the velocity, 0.3+0.8 up, 0.5+1.5 into the lean, rolls into the lean; high-side keeps all of it,
3+5 up, 1+2 forward, 2+3 to the outside, 5+5 rad/s roll; collision keeps 0.55+0.3 of the velocity, 2+4 up,
0.5+1 forward, 3+5 rad/s forward tumble; loop-out keeps 0.75, 1.5+2.5 backwards, −0.5 up (down), 3+4 rad/s backward
tumble; fall keeps all, 1+1.5 into the lean, 0.2 up.

`RagdollImpulseAgainst(severity, velocity, obstacleVelocity, …)` applies that shaping to the velocity **relative to
what was struck** and adds the obstacle's velocity back. Clipping a car that does 58 m/s at 60 m/s leaves the rider at
about the car's speed; the same touch on a wall takes 15–45 % of the speed off. Zero obstacle velocity is the plain launch.

`BikeTumbleKick(cause, severity, lean, frontal01)` → angular velocity change in Core's scalar signs (pitch + nose up,
roll + right, yaw + right) about the level frame's axes: loop-out +1.5+2 rad/s nose-up and 0.5+0.5 toppling to the
lean side about the heading (so it cannot balance on its tail); high-side −(4+4) roll to the outside + 1 yaw; low-side
2+2 roll into the lean, −(1+1) yaw (rear comes round); collision −(1.5+3) pitch (nose-down over the obstacle) +
roll/yaw, **all three scaled by `frontal01`**: 1 for a head-on hit of the bike, `|cos(impact angle)|` for an oblique
one, 0 when only the rider's body touched something; fall 1+1 roll with the lean.

### CrashDetector (Core)

Stateful stepper fed telemetry + the step's collision and rider-contact summary.

**Slip units.** The telemetry's combined slip is normalised by the friction curve's extremum slip, so **1.0 is a tyre
working AT its grip peak** (normal in a hard corner) and sliding starts well past it (asymptote ≈ 2.4). Every slip
threshold is therefore above 1: the design's lateral-slip percentages (§8.2) divided by the 25 % peak slip.

It keeps: time over the lean limit with both wheels down (reset when the lean comes back or a wheel lifts); the front
slide timer (slip ≥ 1.6 = 40 % lateral slip, continuously for 0.05 s, front grounded → washout; a quick turn-in that
takes the tyre to its peak never gets there); the rear slip history (armed when slip ≥ 1.2 = 30 % while leaned past 35°,
snap = slip ≤ 0.4 = 10 % within 0.1 s of that; disarmed when the window passes); the extreme-lean timer (either tyre
≥ 1.4 = 35 % while |lean| > 50°, 0.15 s → `CrashCause.ExtremeLean`); the loop-out fallback (pitch > 82°, above the
WheelieSystem's 75° so the wheelie area normally calls it first); and the `LandingModel`.

### LandingModel (Core, design §7.6)

Watches the front wheel: after ≥ 0.1 s off the ground with the nose ≥ 5° up, regaining contact is a landing. The
nose-down pitch rate just before contact grades it (Clean < 60°/s ≤ Hard ≤ 140°/s < Slam) and the peak front
compression in the next 0.1 s can upgrade it (Hard from 70 %, Slam from 95 % = bottomed). Verdicts carry what to
apply: Hard = 0.2 s steer jitter + 2 % speed loss, Slam = 0.5 s + 8 % (an upgrade carries only the extra loss).
`Washout` (→ LowSide, `WasWheelie`) when the bike lands leaned > 20° faster than 60°/s, or on any Slam with lean > 20°
or steer > 8° (values at touchdown). `CrashSystem` applies non-crash verdicts through
`MotorcycleController.ApplyLanding`, which shakes the bars (`landingJitterAmplitudeDeg`/`Hz`) and takes the speed out
over `landingSpeedLossS` as a real deceleration; `LandingJudged` / `LastLandingQuality` expose them, a Slam raises a toast.

### RiderPoseModel + TwoBoneIk + JointLimitMath (Core)

Mounted pose: torso pitch = 32° + 22°·max(w,0) − 14°·max(−w,0) + 18°·autoTuck (speed 40→55 m/s, only with w ≥ 0),
capped ±75°; pelvis slides ±0.10 m with `w` and drops 0.07 m in the tuck; torso hangs 30 % of the lean into the corner;
the head's world roll is 40 % of the lean (counter-roll 60 %, design §4.1), it cancels 85 % of the torso pitch (looks
ahead) and yaws 0.15°/° into the corner.

`RiderPoseModel.TorsoPitchForReach(pitch, shoulderRadius, handUp, handForward, lateral, maxReach)` is the pitch closest
to the model's at which the hands still reach the bars (the shoulders swing on a circle about the torso's pivot; closed
form). With the rider right back (`w = −1`: pelvis 0.10 m back, 0.07 m down, torso at 18°) the bars are 0.65 m from the
shoulders and the arms are 0.57 m long; the torso is brought forward to about 31°, arms nearly straight, which is how a
wheelie is actually ridden. `WithTorsoPitch` re-aims the head for the corrected pitch.

`TwoBoneIk.Solve(root, target, pole, lenA, lenB)` is the analytic law-of-cosines solver (reach clamped, bend plane from
the pole, perpendicular fallback) used for both arms and legs. `SolveAbove(…, up, minHeight)` additionally keeps the
middle joint above a plane: the joint is turned about the root→target line towards `up`, on the pole's side, exactly
far enough to clear (bone lengths untouched; the top of its circle when even that is too low).

`JointLimitMath.SwingTwistX(q)` splits a joint rotation into the twist about X and the swing's two components (the
rotation vector of the swing, in degrees); `ConeOpenFactor(swingA, swingB, limitA, limitB, margin)` is the factor by
which an elliptical swing cone must be opened to contain a pose.

### RiderRagdoll (Runtime)

Built in `Awake` from primitives: 11 bones (Pelvis, Torso, Head, UpperArm/LowerArm L/R, UpperLeg/LowerLeg L/R), each a
GameObject on layer Rider with a `Rigidbody` (mass = Dempster fraction × `spec.riderMassKg`, normalised so the parts sum
exactly), a `CapsuleCollider`/`SphereCollider`, a `RagdollPart` collision relay, visual capsules/spheres/boxes from
`PrimitiveFactory` on the Rider layer (helmet + visor, hands as glove spheres, boots as boxes) and a `CharacterJoint`
to the parent bone (axis = local X, swing axis = local Z; twist low..high / swing 1 / swing 2: neck ±30/45/30, spine
−20..35/25/15, shoulder −60..120/80/70, elbow −5..135/5/5, hip −20..100/40/35, knee −135..5/5/5; projection on). Every
bone's local +Y runs along the bone and local +Z is its bend/forward hint, so the limits (relative to the straight build
pose) stay meaningful in the riding pose. Swing 1 is the rotation about the bone's forward axis (a limb moving
sideways, the head tilting to a shoulder), swing 2 the rotation about the bone's own length.
Friction 0.6 / bounciness 0.05 through `collider.material` (type name avoided: it differs between Unity versions).
Gear colours: `GameServices.Save.Data.GetEquipped(slot)` → `GearCatalog.Get(id).colorHex` (catalog defaults, then the
Inspector fallbacks) for helmet (head), jacket (torso, arms), pants (pelvis, legs), gloves (hands), boots.

**The primitives' own colliders.** `PrimitiveFactory` removes a visual primitive's collider with `Object.Destroy`,
which only takes effect at the end of the frame. Until then it is a live collider, here on a kinematic body sitting
inside the bike's frame box: the first physics step would shove the bike out of it and report a collision hard enough
to end the run at spawn. `Build` therefore disables every collider that is not a body part's own, at once.

`Bind(controller)` stores the RiderAnchor, bar/peg targets (bars at `(±0.30, seat + 0.17, 0.33·wb)`, pegs at
`(±0.31, 0.40, −0.20)` like `MotorcycleBuilder`'s visuals) and the bike's solid colliders (no WheelColliders, none of
the ragdoll's own parts). `Mount()` parents the root under the anchor, makes every body kinematic (no interpolation: the
bones are posed in `LateUpdate` under the bike, and an interpolated kinematic body would have its transform written
back from a stale physics pose, making the sensors lag a frame) and disables the colliders (a kinematic collider would
shove the bike). `LateUpdate` poses the bones from the smoothed `Telemetry.RiderWeight` / `LeanDeg` / speed:

* the torso pitch goes through `TorsoPitchForReach` (`maxArmReachFraction`, 0.97), once per arm with the hang-off roll
  taken into account (it tilts the shoulder line, so the outside shoulder is further from its bar), so the hands are
  on the bars in every pose, the wheelie pose included, and the elbows are never locked straight at release;
* with `keepLimbsAboveGround` (on) the hand and foot targets and the elbows and knees are kept `groundClearanceM` (2 cm)
  above the road, whose height comes from the WheelColliders' own ground hits (the line between the two contact
  patches; level at the grounded one in a wheelie or stoppie; no clamp with both wheels in the air). The pegs are at
  ±0.31 m and 0.40 m: past about 48° of lean a boot on the inside peg would be in the road, so the inside foot comes
  off it and the knee turns up instead of being posed through the asphalt. Without this a low-side at 58–64° released
  the inside shank 11–15 cm under the surface.

**Mounted contact sensors (design §8.2 "head/torso collider hits an object").** While mounted, `FixedUpdate` sweeps the
head sphere and the torso capsule from their pose at the previous physics step to the current one
(`SphereCastNonAlloc` / `CapsuleCastNonAlloc`, overlap test when stationary) against `mountedContactLayers`
(Traffic, Police, Environment; triggers ignored) and raises `MountedContact(collider, part, normal)` with the surface
normal of the sweep's hit (zero when the volume already overlapped the object, in which case the engine has no normal
to give). A swept query cannot skip a mirror or a sign post at 300 km/h (0.83 m per step) the way a discrete trigger
would, and the mounted body still never pushes anything. A jump of more than `sensorTeleportDistanceM` (ResetTo) and
the first `mountedContactGraceS` after mounting are skipped. `CrashSystem` turns the contact into a Collision crash
with the speed relative to the object, the impact angle between that relative velocity and the hit normal (so brushing
a barrier with the shoulder is glancing, not head-on), and the object's tag, while the bike's own impulse stays 0 and
the bike gets no collision kick.

`Release(v, ω)` detaches the root, sets the angular damping from `jointLooseness`, widens the joint limits to the
pose, re-enables the colliders, decides which pairs may collide, makes the bodies dynamic (interpolated, speculative
CCD, `maxDepenetrationVelocity = releaseDepenetrationMs`) and sets each body's velocity to `v + ω × r` from the pelvis.

**Release pose vs joint limits.** The joints are created in the straight rest pose, and the riding pose is outside
them in several places: the spine is pitched 32–75° forward (twist limit 35°), the neck up to 61° back (30°), the
elbows fold to 148° in the full tuck (135°); the neck's sideways swing is 0.96 × the lean (56° at 58° of lean against
45°), and the shoulders' swing reaches 1.3 × their cone in a leaned tuck. `JointTwistDeg(part)` and
`JointSwingDeg(part)` measure each joint from the rest pose (through `JointLimitMath`; the swing is taken from the
rotation the engine itself limits, see the twist sign below). At release a joint whose pose is past a twist limit gets
that limit opened to the pose plus `limitSettleMarginDeg`, and a joint whose pose is outside its swing cone gets the
whole cone opened by `ConeOpenFactor` (the cone is an ellipse: both half-angles are scaled together). Both are then
closed back at `limitSettleRateDegS` (120°/s), so the body is brought into shape over a few tenths of a second instead
of being snapped there in one frame; `Mount()` restores the anatomical limits.
**Twist sign:** Unity's CharacterJoint measures twist as the connected (parent) body relative to the joint's own body,
i.e. with the opposite sign to the bone's own rotation (the Ragdoll Wizard's knees are −80..0 about the right axis for
that reason). The Inspector limits stay in the readable bone convention ("elbow flexion 135, hyperextension −5") and
`ApplyTwistLimits` negates and swaps them for the joint (`engineTwistIsInverted`, on).

**Looseness (design §8.3: severity drives the ragdoll's joint damping).** `jointLooseness` (set by the crash system from
the severity) sets every part's angular damping to `lerp(stiffAngularDrag, limpAngularDrag, looseness)` (3 → 0.05 1/s):
a low-severity body resists being flung about, a high-severity one is limp. A CharacterJoint's limit damper cannot do
this: Unity ignores it without a limit spring, and with one it acts only beyond a limit. `limitSpring` / `limitDamper`
remain as the soft-limit option they really are (0 = hard limits, the default).

**What the released body collides with.** Joined parts never collide (the joints see to that). With `selfCollision`
(on) any other two parts do, unless they overlap in the release pose (`Physics.ComputePenetration`); such a pair is
ignored until it has come apart. Every part starts out ignoring the bike's solid colliders (the mounted pose sits in
the seat and tank), and with `collideWithBike` (on) starts colliding with them once `bikeCollisionDelayS` (0.3 s) has
passed and the part no longer overlaps any of them. The check runs every `overlapRecheckS` (0.1 s), only
while something is still ignored, without allocating. A pair is never switched back on while it overlaps, and
`releaseDepenetrationMs` (3 m/s) caps the push-out speed in any case, so nothing is punched out of anything.
`Impact` fires with impulse/kg for any part hitting anything after the release. `Head`, `Pelvis`, `IsReleased`,
`IsMounted`, `CenterOfMass`, `GetBone/GetBody/GetCollider`.

### CrashSystem (Runtime)

`[DefaultExecutionOrder(60)]`, finds the controller on its GameObject (or `GameServices.Player`), adds a
`BikeCollisionRelay` to the bike root, finds or builds a `RiderRagdoll` (child of the RiderAnchor) and mounts it;
registered as `GameServices.Get<CrashSystem>()`. The collision handler keeps the worst contact of the step
(impulse/mass, |relativeVelocity·normal| as the closing speed, `acos(|v̂·n|)` as the impact angle, the other object's
layer mapped to a constant tag string — no `tag` reads, no allocation — and the other object's velocity at the contact).
The pre-impact velocity is the velocity recorded at the end of the previous step, so `CrashInfo.SpeedMs` (along the
heading, like the telemetry's speed) is the speed the bike had before the wall took it.

The rider leaves with the velocity of the **seat** (`Body.GetPointVelocity` at the pelvis, at most
`seatVelocityLimitMs` away from the centre of mass's), which matters when the bike is rotating: pitching over in a
loop-out, snapping upright in a high-side. In a collision it is the bike's pre-impact velocity. The launch is built in
the level frame and relative to the obstacle's velocity (see CrashSeverity); the bike's kick is applied with
`AddTorque` about the same level axes, scaled by how head-on the bike itself was hit and skipped entirely for a
rider-contact crash (the riderless bike carries on and falls over under physics).

`RunEvents.Crashed` from anyone else (the WheelieSystem's loop-out) is processed (release, tumble) but not re-raised,
and **keeps the cause and the severity that event carried** (recomputed only when the event has none), so the ragdoll,
the tumble and `LastCrash` agree with what every listener was told; the raiser is responsible for the gear protection
(`CrashSeverity.ApplyProtection(severity, CrashSystem.GearProtection01())`). A `SetCrashed(true)` without any event
(`adoptSilentCrashes`) is adopted and raised with a cause from the facts: LoopOut when the WheelieSystem says it called
one (`LoopOutRaised`), else the detector's own decision for that step, else Fall (never a bare pitch test).
The rider's mass is dropped and restored through `MotorcycleController.SetBodyMass`, which rescales the explicit
inertia tensor with it. The frame friction is raised to `crashFriction` and restored to the value captured from the
builder's material (`frameFriction`, 0.35).
A `ResetTo` is seen either as crashed → not crashed or, while riding, as the odometer dropping by more than 0.5 m
(ResetTo zeroes it); both re-arm the detector, the landing judge and the pending contacts, so nothing from before a
teleport is judged against the pose after it.
Public: `HasCrashed`, `LastCrash`, `CrashCameraFocus` (mid-point of bike CoM and pelvis), `Ragdoll`, `Detector`,
`Protection01`, `static GearProtection01()`, `BrakesLocked`, `LastLandingQuality`, `event LandingJudged`,
`Bind(controller)`, `SetRagdoll(ragdoll)`, `ResetState()`.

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
`fallLeanDeg` (70): the hard limit. Slip thresholds are in peak-normalised units (1.0 = at the grip peak, keep them
above 1): `frontSlipSlide` (1.6) / `frontSlipHoldS` (0.05 s) and `frontSlipLeanDeg` (30) — front washout; lower the
slide level towards 1.3 if washouts never fire in the real scene, never to 1. `rearSlipHigh/Low/SnapWindowS`
(1.2 / 0.4 / 0.1 s), `highSideLeanDeg` (35): high-side sensitivity. `extremeLeanDeg` (50) / `extremeLeanSlip` (1.4) /
`extremeLeanSlideS` (0.15 s): the design's "extreme lean". `riderContactMinSpeedMs` (1) and `riderContactCrashes`:
the rider-body rule. `minSpeedForSlipCrashesMs` (3). `loopOutPitchDeg` (82): keep above the WheelieSystem's
`loopOutHardAngleDeg` (75). `wheeliePitchDeg` (15): front-up pitch that marks a crash as "during a wheelie".

**Landings (`CrashSystem.landing`)** – `hardRateDegS` (60) / `slamRateDegS` (140), `hardCompression01` (0.7) /
`slamCompression01` (0.95; set above 1 to grade by pitch rate only) over `compressionWindowS` (0.1), `hardJitterS` (0.2) /
`slamJitterS` (0.5), `hardSpeedLoss` (0.02) / `slamSpeedLoss` (0.08), `crashLeanDeg` (20), `crashSteerDeg` (8),
`minAirborneS` (0.1) / `minPitchDeg` (5) for what counts as a landing, `enabled`. The shake itself is on the
controller: `landingJitterAmplitudeDeg` (4), `landingJitterHz` (9), `landingSpeedLossS` (0.25).

**Severity (`severity`)** – `severityAt10/30/60Ms` (0.25 / 0.7 / 1): the whole curve. `impulseFullMs` (25),
`glancingFactor` (0.5), `leanSlideStartDeg/FullDeg/Factor` (35 / 70 / 0.7; low-sides, extreme-lean crashes and falls
only), `launchFactor` (1.3; high-sides, loop-outs, wheelie crashes), `maxProtectionReduction` (0.3).
`protectionFromGear` reads the save.

**Ragdoll launch (`launch`)** – every cause has `keep` (fraction of the velocity, relative to what was hit),
directional terms in the level frame and a tumble rate, each `base + perSev × severity`. Make high-sides more
spectacular with `highSideUp/UpPerSev`; make collisions throw the rider further with `collisionKeepPerSev`.
`loosenessAtMin/MaxSeverity` (0.2 / 0.9) → the ragdoll's angular damping between `stiffAngularDrag` and
`limpAngularDrag` (stiff at low severity, limp at high). `seatVelocityLimitMs` (6): how far the seat's velocity may
differ from the bike's.

**Bike (`tumble`)** – the kicks per cause (rad/s, about the level heading / level right / world up; the collision kicks
are scaled by how head-on the bike was hit); `crashFriction` (0.55 against the builder's 0.35 while riding);
`brakeDelayS` (1 s) and `crashBrakeTorqueNm` (4000) stop the wheels; `dropRiderMass` (on).

**Ragdoll (`RiderRagdoll`)** – dimensions and mass fractions (`bodyScale` for a bigger rider); `friction` (0.6 leather),
`bounciness` (0.05), `maxAngularVelocity` (20), `solverIterations` (12), `continuousCollision`,
`releaseDepenetrationMs` (3), `stiffAngularDrag` (3) / `limpAngularDrag` (0.05); joint limits (read when the ragdoll is
built), `limitSpring` (0) / `limitDamper` (soft limits only), `limitSettleRateDegS` (120) / `limitSettleMarginDeg` (3)
for the release; sensors: `mountedContactSensors`, `mountedContactLayers`, `mountedContactGraceS` (0.25),
`sensorTeleportDistanceM` (3); pose: `pose.*` (see the model), `poseSmoothing` (12/s), `handTargetOffset`,
`barFraction`, `footTargetLocal`, elbow/knee pole offsets, `maxArmReachFraction` (0.97), `keepLimbsAboveGround` /
`groundClearanceM` (0.02); release: `collideWithBike` (on) / `bikeCollisionDelayS` (0.3), `selfCollision` (on),
`overlapRecheckS` (0.1). If the bike landing on the rider makes the ragdoll jitter in the editor, raise
`bikeCollisionDelayS` or untick `collideWithBike`.

**Damage (`BikeDamageVisual`)** – `sparkMinSpeedMs` (3), `sparkFullSpeedMs` (25), `sparksPerSecond` (350), speed/up/life/
size ranges, colours, `maxSparks` (600); `maxDeformation` (0.18), `maxTiltDeg` (10), `maxShiftM` (0.04).

## 3. Public API

`CrashSystem`: `Controller`, `Ragdoll`, `Detector`, `HasCrashed`, `LastCrash`, `CrashCameraFocus`, `Protection01`,
`static GearProtection01()`, `BrakesLocked`, `LastLandingQuality`, `event LandingJudged`, `Bind(MotorcycleController)`,
`SetRagdoll(RiderRagdoll)`, `ResetState()`.
`RiderRagdoll`: `Mount()`, `Release(Vector3 launchVelocity, Vector3 angularVelocity)`, `Bind(MotorcycleController)`,
`ApplyGearColours()`, `IsReleased`, `IsMounted`, `IsBuilt`, `Head`, `Pelvis`, `CenterOfMass`, `TotalMassKg`,
`GetBone/GetBody/GetCollider(Part)`, `jointLooseness`, `CurrentAngularDamping`, `event Action<float> Impact`,
`ImpactCount`, `event Action<Collider, Part, Vector3> MountedContact`, `MountedContactCount`, `JointTwistDeg(Part)`,
`JointSwingDeg(Part, out swing1, out swing2)`, `SwingLimit1Deg/2Deg(Part)`, `CurrentTwistLowDeg/HighDeg(Part)`,
`CurrentSwingOpenFactor(Part)`, `LimitsSettling`, `IgnoresBike(Part)`, `IgnoredOverlapCount`. Bodies and visuals are on
`Layers.Rider`; the head body is named `Head`.
`BikeCollisionRelay`: `event Action<Collision> Entered, Stayed`, `EnterCount`.
`BikeDamageVisual`: `Sparks`, `IsDeformed`, `AppliedSeverity`, `ApplyDeformation(float)`, `RestoreShape()`.
Core: `CrashSeverity.Severity01 / OrientationFactor / ProtectionFactor / ApplyProtection / SpeedTerm / ReleaseDecision /
ToCrashCause / LevelFrame / RagdollImpulse / RagdollImpulseAgainst / BikeTumbleKick`, `CrashDetector`, `LandingModel`
(+ `LandingQuality`), `RiderPoseModel` (+ `TorsoPitchForReach`, `WithTorsoPitch`), `TwoBoneIk` (+ `SolveAbove`),
`JointLimitMath`, `CrashVec`, the `ReleaseKind` enum and the settings structs.
Events: `RunEvents.Crashed(CrashInfo)` (once per crash), `RunEvents.Notification(cause text)`.

**Hooks without a consumer yet.** `CrashCameraFocus` (the camera finds the ragdoll through
`GameServices.Get<RiderRagdoll>()` and the Rider layer instead), `LandingJudged` / `LastLandingQuality` (see the
landing limitation below), `RiderRagdoll.Impact` (the crash audio scans for non-kinematic Rider-layer bodies when
`Crashed` fires, which for a crash somebody else raised only finds them because `CrashSystem` subscribed to
`RunEvents.Crashed` before the audio did, i.e. because `GameplayBootstrap` adds it first; subscribing to `Impact` would
remove that ordering dependency) and `Protection01`. They are kept because they are the integration points those two
areas need, not because anything reads them today.

## 4. Tests

EditMode (`Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Crash`): the calibration points,
monotonicity in speed (every 0.5 m/s to 80) and impulse, continuity at the knots, head-on vs glancing, protection bound
and monotonic, `ApplyProtection`, the orientation factor per cause (high-sides and loop-outs launched at any lean,
slides only for low-side / extreme lean / fall), a 4-D grid over every cause for [0,1] and NaN-freedom; the decision
table and priority order with the design's lean gates (front washout from 30°, high-side from 35°), detector timers
over 20 000 nominal steps, the slip spike/snap windows, peak-operation-is-not-sliding for both tyres, extreme lean,
rider contact; the landing bands, effects, compression upgrade and crash rules of §7.6; every launch direction and its
monotonic energy, the launch's handedness (head velocity `ω × r` per cause), the level frame for pitched (0–89°),
leaned (±50–72°), yawed and lying-down bikes, the loop-out's throw at 60–75° of pitch (backwards along the heading;
the same launch from body axes goes 4 m/s into the road), launches against a moving obstacle (same-direction traffic, a
10 m/s rear-end, crossing traffic), the tumble signs and the frontal scaling of the collision kick; IK bone
lengths/pole side/unreachable/degenerate cases and 5000-step smoothness, `SolveAbove` (exactly to the floor, lengths
and pole side kept, infeasible and degenerate chains, continuity), the pose model's directions, the bars' reach at
rider weight −1 and the reach solver's limits, the swing-twist split (pure twist, pure swing, composites, sign and
scale invariance, the inverse) and the cone factor.
PlayMode (`Assets/Tests/PlayMode/Crash/CrashScenarioTests.cs`): scenario 12 (35 m/s into a 1 m Environment block: Collision,
severity > 0.6, one event, bike < 10 m/s in 2 s, released pelvis > 2 m away, camera focus, impacts reported, every part
colliding with the bike again once clear of it); scenario 13 (scripted `RaiseCrashed(LoopOut)` at 70° pitch: released,
not re-raised, integrated nose-up rotation > 15° over 0.3 s, rider separates, and within 4 s the bike lies down: centre
of mass below 0.6 m, having started at about 0.9 m on its tail); the loop-out called by a real `WheelieSystem` on the
same bike (one event, same severity in `LastCrash`, rider thrown back along the heading and not into the road) and the
silent variant (`raiseCrashOnLoopOut` off: adopted and raised once as LoopOut); the 3 m/s 75° fall (severity < 0.35,
Cause Fall); ragdoll build (11 bodies on Rider, mass sum, "Head", no live collider on the mounted rider, the bike not
shoved at spawn, hands on the bars and feet on the pegs within 8 cm); the pose following the rider weight, with the
hands on the bars and the elbows bent at weight −1; ResetTo re-mounting/re-arming (mass and inertia tensor dropped and
restored); a ResetTo in the middle of a wheelie (no landing judged, no crash); deep lean (±60°, 50°: no body part posed
under the road; released at 60°: every joint inside its opened swing cone and twist limits, no part shot out of an
overlap, limits closed again); the damage visual deforming and restoring; the helmet clipping a beam the frame passes
under (Collision, impulse 0, head-on angle, the bike not kicked); the torso brushing a wall closing at 5° (glancing
angle, severity well below head-on); a dropped 30° wheelie landing upright (Hard or worse, bars shake, no crash) and
leaned 25° (LowSide, WasWheelie); release from the tuck starting inside widened twist limits that close to the
anatomical ones, with the angular damping set from the severity.

## 5. Limitations

* Unity is not installed here: the PlayMode scenarios are compile-checked only. The launch magnitudes, the 1 m wall in
  scenario 12 (chosen so the frame box hits it while the rider flies over) and the 0.3 s rotation window in scenario 13
  are the first things to re-check in the real scene; so is the released body colliding with the bike
  (`collideWithBike`, new default on) when the bike comes down on top of the rider.
* The reference assemblies are Unity 2021.3, so `PhysicMaterial`/`PhysicsMaterial` is never named (friction is set
  through `collider.material`), the ragdoll's launch velocities are set with `AddForce(VelocityChange)` and the
  angular damping is set through `Rigidbody.angularDrag` under a CS0618 pragma (`angularDamping` in Unity 6).
* The rider is attached by parenting + kinematic bodies rather than the design's ConfigurableJoint/FixedJoints
  (the architecture allows either). There are therefore no break forces; every release goes through the detector.
  The design's "head/torso collider hits an object while attached" trigger is implemented by the swept sensors
  above. Limbs are not sensed (hands and feet stay inside the bike's outline), and the road is left to the lean and
  fall rules.
* The obstacle's velocity is `attachedRigidbody.GetPointVelocity`; for a kinematic traffic or police car that reports
  none, its own `Velocity` property is used. Anything else kinematic that reports no velocity counts as static.
* **Two landing judges.** The wheelie payout is graded by the Wheelie area's `WheelieTracker` from the pitch rate at
  touchdown, and `WheelieEnded` is raised then. `LandingModel` can upgrade the same landing to a Slam 0.1 s later from
  the fork compression: the bars shake, 8 % of the speed goes and the toast says "Slammed the landing!", but the
  wheelie has already been paid in full (design §7.9 halves a Slam's money). Fixing it needs the Wheelie area to take
  its verdict from `CrashSystem.LandingJudged` (delaying the payout by the compression window) or to use `LandingModel`
  itself; nothing in the Crash area can change a payout that has been raised.
* Crashes announced by other systems keep the severity they carry. The wheelie system's loop-out has the gear
  protection in it; the Scenes area's off-road / fell-out-of-the-world end (`PlayerTracker`, severity 0.6 / 1) does not.
* A `ResetTo` while riding is recognised by the odometer dropping more than 0.5 m, as in the Wheelie area; one within
  the first half metre of a run is not seen (nothing has had time to accumulate by then).
* Landing grading by fork compression relies on `Telemetry.SuspensionFront01`, i.e. on the WheelCollider resting at
  its sag (see Physics: `targetPositionZeroIsExtended`). If that reads ~1 at rest in the editor every landing would be
  a Slam: fix the builder toggle, or set `landing.slamCompression01` above 1 to grade by pitch rate only.
* The ragdoll's mass is not simulated for the bike's CoM while mounted (the controller's `WeightTransferModel` does
  that, as the design prescribes); on release the rider's mass is removed from the bike's rigidbody.
* The swing cone is opened with the rotation-vector components of the swing against an ellipse; the engine's own cone
  test uses a slightly different parametrisation, so a pose right at the edge can still be a degree or two outside
  (the margin covers most of it, the solver the rest).
* Ground clearance is applied to hands, feet, elbows and knees. Past the fall angle (70°) the inside shoulder itself
  reaches the road; by then the rider has been released.
* The CharacterJoint twist sign (`engineTwistIsInverted`) follows from the joint's actor order and the Ragdoll Wizard's
  own limit values, but could not be watched in the editor here. If elbows or knees fold the wrong way in a crash, untick it.
* WheelColliders are suspension rays, not volumes: they are left out of the ignore list (as before), so for the first
  moments after a release a wheel can still treat a body part as ground while the frame box passes through it.
* `PrimitiveFactory` leaves a visual primitive's collider enabled until the deferred destroy. The ragdoll switches its
  own off at once; the bike's visuals (Physics/Shared) still carry theirs for the frame they are built in.
* `BikeDamageVisual` only reacts to contacts of the frame `BoxCollider`; WheelColliders never report contacts, so a
  bike sliding on its wheels only does not spark (correct: rubber does not spark).
* Gear protection is read from `GameServices.Save` (`Economy.GetProtection`); without a save service it is 0.
* `compile.sh Crash` alone cannot build (the area references `MotorcycleController`, `WheelieSystem` and the traffic and
  police vehicles); use the full build.
