# Round 2 audit: cross-area leftovers

Items an area improver confirmed as real but could not fix because the code belongs to another area.
The final integration pass works through this list.

## From Crash
- **Wheelie payout vs Slam upgrade (Wheelie area):** `WheelieEnded` is raised at touchdown, 0.1 s before the Crash `LandingModel` can upgrade a landing to a Slam, so a slam can still be paid as a hard landing. Needs the Wheelie area to defer the payout by the landing-judge window or accept a correction event.
- **Off-road / fell-out-of-world severity (Scenes area, `PlayerTracker`):** still raises an unprotected severity of 0.6 / 1; should go through `CrashSeverity.ApplyProtection` with `CrashSystem.GearProtection01()`.
- **Ragdoll thuds (Audio area, `CrashAudio`):** should subscribe to `RiderRagdoll.Impact` instead of depending on `RunEvents.Crashed` subscription order.

## From Physics
- **Scenes `ScenarioRunner` "Low-side" scenario:** full steer plus front brake in the wet is no longer a guaranteed crash now that the lean target respects grip and ABS releases fully; the scenario needs a different trigger (for example ABS off and a grip step).
- **Progression `RiderAssistApplier.FixedUpdate`:** still feeds rear slip to the engine model; now redundant because the controller does it every step.

## From Wheelie
- **`Docs/areas/integration-gaps.md`:** still mentions `WheelieSystem.Stats` (removed) and a failing `compile.sh Physics Wheelie` (fixed).

## From Environment
- **Physics test track (Scenes area):** the corner limit is now 42 degrees of lean, so `PhysicsTestBootstrap` clamps its loop to a radius of about 408 m instead of 320 m. Check the docs and scenarios still state the right radius.
- **Rain bed volume (Audio area, `BikeAudio`):** `RainIntensity` is now apparent rain / 3, so rain is quieter at low speed than when the mix was set. Re-balance the gain curve.

## From Camera
- **Bootstrap comments (Scenes area):** `GameplayBootstrap`, `PhysicsTestBootstrap` and `Scenes.md` still say `RiderCamera` builds its own minimap camera; that is off by default.
- **`CrashSystem.CrashCameraFocus` (Crash area):** no longer used by the camera; keep it only if something else needs the hook.

## From Progression
- **Settings "Saved" label (UI area):** `SettingsController.FlushSave` writes "Saved" even when the write failed; check `SaveSystem.LastError`.
- **Load notices (UI area):** the main menu titles all three load notices "SAVE FILE RESET", which is wrong for a restored backup and for a file that could not be opened.
- **Launch control (Physics area, `EngineModel`):** on the litre bikes it only helps a rider who waits with the clutch in, not a launch from idle. Raise the clutch bite only once the launch rpm is reached, and never let the upshift point fall inside the soft limiter band.
- **Two copies of the wheelie pay formula (Wheelie area):** `WheelieScorer` and `Economy.Reward` are kept equal by a test; let the scorer call the economy so tuned economy values apply to the live estimate too.
- **`Docs/design.md`:** `UpgradeResolver` and `SaveMigrator` do not exist under those names, the sample save shows version 1, and section 12.4 asks for an ABS slip target (12 to 9 %) that would lengthen stops on this tyre curve.
