# Round 2 audit: cross-area leftovers

Items an area improver confirmed as real but could not fix because the code belongs to another area.
The final integration pass works through this list.

## From Crash
- **Wheelie payout vs Slam upgrade (Wheelie area):** `WheelieEnded` is raised at touchdown, 0.1 s before the Crash `LandingModel` can upgrade a landing to a Slam, so a slam can still be paid as a hard landing. Needs the Wheelie area to defer the payout by the landing-judge window or accept a correction event.
- **Off-road / fell-out-of-world severity (Scenes area, `PlayerTracker`):** still raises an unprotected severity of 0.6 / 1; should go through `CrashSeverity.ApplyProtection` with `CrashSystem.GearProtection01()`.
- **Ragdoll thuds (Audio area, `CrashAudio`):** should subscribe to `RiderRagdoll.Impact` instead of depending on `RunEvents.Crashed` subscription order.
- **`PrimitiveFactory.Setup` (Shared area):** leaves a primitive's collider enabled until Unity's deferred `Destroy` runs. Fixed locally in the ragdoll; the root cause should disable the collider immediately (`collider.enabled = false` before `Destroy`) so no other caller gets phantom contacts on the first physics step.

## From Physics
- **Scenes `ScenarioRunner` "Low-side" scenario:** full steer plus front brake in the wet is no longer a guaranteed crash now that the lean target respects grip and ABS releases fully; the scenario needs a different trigger (for example ABS off and a grip step).
- **Progression `RiderAssistApplier.FixedUpdate`:** still feeds rear slip to the engine model; now redundant because the controller does it every step.
- **`Docs/architecture.md`:** says telemetry is raised after integration; it is published before integration.

## From Wheelie
- **`Docs/areas/integration-gaps.md`:** still mentions `WheelieSystem.Stats` (removed) and a failing `compile.sh Physics Wheelie` (fixed).
