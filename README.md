# No Hesi

A single-player, physically honest sports-motorcycle riding and reaction game for PC (Unity 6, URP). You ride a
litre-class sports bike through dense highway traffic in a procedurally assembled coastal city; lane-splitting at
250 km/h, countersteering through sweeping elevated curves, balancing a wheelie on the edge of a loop-out and staying
ahead of a police pursuit whose minimum speed keeps climbing. Every run ends in a crash or in being caught, and every
run pays out money that buys faster bikes, physical upgrades and rider gear.

The bike is a `Rigidbody` with two `WheelCollider`s, a tyre model, a lean/countersteer model and a rider centre-of-mass
model. Wheelies, loop-outs, low-sides and stoppies are simulated, not animated. Everything on screen and in the
speakers (bikes, cars, buildings, road, engine, wind, sirens) is generated procedurally at runtime from primitives and
synthesised clips; there are no external art or audio assets.

`Docs/design.md` is the game design document; `Docs/architecture.md` is the engineering contract between the
subsystems; `Docs/areas/*.md` describe each subsystem's design, tuning fields and limitations.

## Controls

Bindings live in `InputBindings` (a ScriptableObject under `Assets/Resources/InputBindings.asset` once generated; code
defaults otherwise) and are read through the legacy Input Manager (`ProjectSettings/InputManager.asset`). The
defaults are below; Settings > Controls rebinds one keyboard key and one gamepad button or axis per action
(press-to-capture) and stores the result in the save.

| Action | Keyboard | Gamepad | Notes |
|---|---|---|---|
| Throttle | `W` | Right trigger (`JoyThrottle`) | Keyboard ramps 0 to 1 in 0.25 s |
| Front brake | `Space` | Left trigger (`JoyBrake`) | Strong; ABS modulated; can lift the rear |
| Rear brake | `S` / `Left Shift` | LB | The wheelie-control brake |
| Steer / countersteer | `A` / `D` or `Left` / `Right` | Left stick X (`JoyAxis1`) | Interpreted as countersteer pressure at speed |
| Rider weight forward / back | `Up` / `Down` | Left stick Y (`RiderWeight`) | Back + throttle lifts the front |
| Shift up / down | `E` / `Q` | RB / X | Automatic gearbox is on by default |
| Clutch | `Left Ctrl` | - | Optional |
| Camera toggle | `C` | Y | Chase / helmet cam, works mid-run |
| Wheelie assist toggle | `V` | D-pad up | Pays 60 % of the wheelie bonus |
| Look back | `Tab` (hold) | Right stick click | Helmet cam mirror view |
| Units toggle | `U` | D-pad down | MPH / KM/H, saved |
| Pause | `Esc` | Start | Pause menu (resume, settings, restart, quit) |
| Restart | `R` | Back | Reloads the gameplay scene |

Physics test scene only: `Return` runs the highlighted scenario, `F5` runs all, `Backspace` aborts,
`Page Up` / `Page Down` move the highlight, `Home` puts the bike back on the start line, `F1` hides the panel.

## Opening the project

1. Install **Unity 6000.0 LTS** (the project was authored against `6000.0.58f1`, see `ProjectSettings/ProjectVersion.txt`)
   with the Universal Render Pipeline package (`Packages/manifest.json` pins `com.unity.render-pipelines.universal 17.0.3`).
2. Open the repository folder as a project. The first import generates the Library folder; every asset the game needs
   is created at runtime from code, so no further setup is required.
3. Optional but recommended: run **No Hesi > Generate Catalog Assets** (creates the bike `ScriptableObject`s under
   `Assets/Data/Bikes`, the catalogue at `Assets/Resources/NoHesiCatalog.asset` and the default
   `Assets/Resources/InputBindings.asset`). Without them the runtime uses the identical in-code catalogue and bindings.
   Before the first player build, run **No Hesi > Generate Build Support Assets** as well (see Building; the build
   does it itself if you forget).
4. If a scene file fails to open (the `.unity` files were written by hand as minimal YAML), run
   **No Hesi > Rebuild Scenes**: it recreates the five scenes with `EditorSceneManager` and registers them in the
   build settings with the same bootstrap components.

## Running the game

Open `Assets/Scenes/Boot.unity` and press Play. The scene flow is

```
Boot (save + settings)  ->  MainMenu  ->  Gameplay  ->  run summary  ->  MainMenu / Shop
```

Each scene holds a single GameObject with a bootstrap component (`BootBootstrap`, `MainMenuBootstrap`,
`GameplayBootstrap`, `ShopBootstrap`, `PhysicsTestBootstrap`) that builds everything else in code: road, city,
weather, bike, rider, traffic, police, camera, audio and UI. Every subsystem has an Inspector toggle on the
`GameplayBootstrap` so the scene can be debugged with parts switched off, and a `seed` field (0 = random) that fixes
the road, traffic, weather and police for a reproducible run (the resolved seed is stored in the run summary).

You can also press Play directly in `Gameplay.unity` or `PhysicsTest.unity`; the bootstraps create the save system
and input source themselves when the Boot scene did not run.

A run starts in rolled conditions (time of day and weather, weighted, from the run seed). The Garage's NEXT RUN
panel has a Time and a Weather button for a free ride: pick either and the next runs start in it, leave it on
Random to keep the roll. Leaving the paved road for more than three seconds, or falling below it, ends the run as a
crash; the oncoming lanes of city streets and boulevards are road.

## Physics test scene

`Assets/Scenes/PhysicsTest.unity` is the dedicated tuning scene from the design (section 16): a 3 km flat straight
followed by a constant-radius half loop and a tail straight that runs back parallel to it, built by the
`RoadNetwork` from an injected plan (`PhysicsTestTrack`), a 600 m square skid pad beside the straight, a safety
ground under all of it, the stock selected bike with its wheelie and crash systems, the HUD and the rider camera,
and a `ScenarioRunner` panel listing twelve repeatable scenarios:

Acceleration 0-100 km/h, Braking 100-0, Low-speed balance, 100 km/h cornering, Countersteer step, Max lean, Wet traction,
Wheelie initiation, Balance hold, Loop-out, Collision at 120 km/h, Low-side.

Each scenario resets the bike to its start pose and speed, scripts the rider input every physics step
(`ScenarioRunnerModel`, pure C#, unit-tested), measures the result (0-100 time, stopping distance, steady/max lean,
lift time, time front-up, impact speed, lean at crash) and prints a PASS/FAIL headline to the on-screen console and
`Debug.Log`. The straight-line scenarios start on the road; the four steering ones (cornering, countersteer, max
lean, low-side) start on the skid pad, because a held lean at 100 km/h reaches the road's side barrier in under two
seconds. Wet scenarios swap a fully-wet weather state in for their duration; the low-side starts on the dry and meets a wet patch
with the front brake on and the ABS off once the bike is leaned over; the collision scenario places a wall
across the road for as long as it runs. The scene runs on reference assists (wheelie assist off, automatic gearbox,
stability assist off, stock ABS) whatever the save says, so results compare between players; untick
`referenceAssists` on the bootstrap to test with the saved ones. While no scenario runs the bike is handed back to
the keyboard/gamepad so the track can be ridden by hand (Home, or RESET BIKE, puts it back on the start line after a
crash). Thresholds are Inspector fields on the runner (`ScenarioThresholds`).

## Tests

* **EditMode** (`Assets/Tests/EditMode`): NUnit tests of every Core model (physics models, wheelie balance point,
  traffic brains, economy, save serialisation, scene bootstrap maths, scenario scripts). Run them in Unity's Test
  Runner (Window > General > Test Runner > EditMode) or outside Unity with `Tools/CoreTests/test.sh` (below).
* **PlayMode** (`Assets/Tests/PlayMode`): `[UnityTest]` coroutines that build a ground plane and the real bike and
  run the Rigidbody physics for a fixed number of steps: scenario 16 of the design (the bike in the physics test
  scene, with the design's reference numbers as limits), per-area physics tests, and the scene tests (every runner
  scenario in the test scene, the off-road rule, the gameplay, menu, shop and boot bootstraps). Scenarios 1-15 of
  the design are EditMode tests. Run the PlayMode tests from the Test Runner's PlayMode tab inside Unity.

### Compile and test outside Unity

Unity is not required for the inner loop. `Tools/CompileCheck` compiles the Core, Runtime, Scenes, Editor and
PlayMode test sources against real `UnityEngine` / `UnityEditor` reference assemblies with the dotnet SDK, and
`Tools/CoreTests` runs the EditMode tests under NUnit:

```bash
Tools/CompileCheck/compile.sh                 # Core + Runtime + Scenes + Editor + PlayMode tests
Tools/CompileCheck/compile.sh Physics         # Core + Runtime/Shared + the listed areas and what they need
Tools/CoreTests/test.sh                       # all EditMode tests
Tools/CoreTests/test.sh --filter Name~Wheelie
```

Both scripts need the dotnet 8 SDK and serialise concurrent callers with a lock. The compile check mirrors the
assembly definitions (`NoHesi.Scenes` and `NoHesi.Editor` are separate projects, compiled with the URP define against
a small URP API shim and, for the editor, a `UnityEditor.dll` reference downloaded next to the engine references).

`Tools/gen-meta.py` writes a `.meta` for every asset that does not have one (GUID = md5 of the asset path) so scene
and settings YAML can reference scripts by GUID before Unity ever opens the project. It never rewrites an existing
meta, and most metas in the repository were created with other GUIDs, so do not delete metas expecting the script to
reproduce them. Only the GUIDs that something references are pinned and reproducible: the five bootstrap scripts
(md5), the five scenes (`1a0b...3c01..05`) and the URP assets under `Assets/Settings`.
`python3 Tools/gen-meta.py --check` verifies those, every GUID reference in the scene and settings YAML, duplicates
and orphaned metas.

## Building

From the menu: **No Hesi > Build > Windows (x64) / Linux (x64) / macOS / All desktop platforms**. From the command
line:

```bash
Unity -batchmode -quit -projectPath . -executeMethod NoHesi.EditorTools.BuildScript.BuildWindows
Unity -batchmode -quit -projectPath . -executeMethod NoHesi.EditorTools.BuildScript.BuildLinux
Unity -batchmode -quit -projectPath . -executeMethod NoHesi.EditorTools.BuildScript.BuildMac
```

**No Hesi > Build > Windows zip for itch.io** builds the Windows player and packs it as
`Builds/NoHesi-Windows-<version>.zip` with a player README and without Unity's debug folders
(`-executeMethod NoHesi.EditorTools.BuildScript.BuildItchZip`). `Docs/itch-io.md` has the page text and upload steps.

Output goes to `Builds/<Platform>/NoHesi(.exe|.x86_64|.app)`. The build always uses the five scenes in
`AssetGenerator.Scenes` order (Boot first). The scripting backend is Mono, so one machine can build all three targets
once Unity's (Mono) build support module for each is installed; switching Player Settings to IL2CPP needs the IL2CPP
module and a native toolchain, and usually the target's own operating system.

Every material and the UI panel are created in code, so no scene or asset references their shaders and a player
build would strip them. Three things keep them in, all set up by `AssetGenerator.PrepareBuild`, which
`AlwaysIncludedShadersPreprocessor` runs before every player build (File > Build included) and the build script
runs first:

* **Shader variant templates** (`Assets/Resources/ShaderVariants/*.mat`, **No Hesi > Generate Build Support
  Assets**): one material per shader and keyword combination the runtime creates (URP Lit plain and with emission,
  URP Unlit opaque and transparent, URP Particles/Unlit plain, transparent and with emission). A material under
  Resources is in the build with exactly its variants, and `Shader.Find` finds its shader. The URP shaders are
  deliberately **not** in Always Included Shaders: that list compiles every `shader_feature` combination of a shader,
  which for URP Lit means hours of shader compilation.
* **`Assets/Resources/NoHesiPanelSettings.asset`** (same menu item): a `PanelSettings` asset created by the editor,
  which carries the references to UI Toolkit's runtime shaders; the bootstraps load it before they create the UI.
* **Graphics settings** (**No Hesi > Configure Shader Inclusion**; the committed `GraphicsSettings.asset` is already
  in this state): `Sprites/Default` and `Skybox/Procedural` in Always Included Shaders (the built-in fallbacks only
  in a project without URP), and fog stripping set to Custom with linear fog kept. The weather switches fog on from
  code while the scene files have it off, and the default automatic stripping only looks at the scene files.

The generated assets are not in the repository (nothing could generate them without the editor); run **No Hesi >
Generate Build Support Assets** once after opening the project and commit them, or let the first build create them.
The generator logs each template's shader and keywords and warns when a template came back from import with other
keywords than the runtime material enables.

### Quality tiers and motion blur

`ProjectSettings/QualitySettings.asset` defines Low / Medium / High / Ultra, each bound to a URP pipeline asset under
`Assets/Settings` (`URP-Low` … `URP-Ultra`, sharing `URP-Renderer` in Forward+): 40 / 80 / 150 / 200 m shadow
distance, 1 / 2 / 4 / 4 cascades, MSAA off / 2x / 4x / 8x, HDR off / on / on / on, render scale 0.85 / 1 / 1 / 1, LOD
bias 0.6 / 1 / 1.5 / 2.25; Ultra also has the largest rain budget. The saved graphics
tier selects the level at boot, and every scene bootstrap re-applies tier, v-sync and frame cap after loading the
save. **No Hesi > Regenerate URP Assets** rebuilds the tiers through the URP API
with the same per-tier values (those above plus the 1024 / 2048 / 4096 / 4096 main light shadow map, soft shadows off on
Low only, additional light shadows from High up and 4 / 8 / 8 / 8 lights per object) in case the hand-written YAML drifts from
the installed URP version; every other field then takes that URP version's defaults.

Motion blur is driven by the Camera area's `MotionBlurDriver.Current` (0..1 from speed, events and the saved
setting). `MotionBlurVolumeBinder` (`Assets/Scripts/Runtime/Scenes`) creates a global `Volume` with a `MotionBlur`
override in code and copies the driver value into it every frame. Its URP-dependent body is wrapped in
`#if UNITY_RENDER_PIPELINE_UNIVERSAL`, a define the `NoHesi.Scenes` assembly definition sets through `versionDefines`
when the URP package is installed; the dotnet compile check sets the same define and compiles that body against
`Tools/CompileCheck/UrpShim/UrpShim.cs`, a copy of the few URP members it uses. The binder runs the camera's
post-processing pass only while the blur is allowed (setting on, tier above Low). Whenever no volume is driven (URP
absent, the binder disabled, or a bootstrap's `enableMotionBlurVolume` off) it tells the driver to emit its
speed-line particles regardless of the setting, so there is always one speed effect.

## Project structure

```
Assets/
  Scenes/              Boot, MainMenu, Gameplay, Shop, PhysicsTest (one bootstrap GameObject each)
  Settings/            URP pipeline assets per quality tier + renderer
  Resources/           runtime theme; NoHesiCatalog / InputBindings, NoHesiPanelSettings and ShaderVariants/
                       once generated (probed by name at runtime, kept in player builds)
  Data/Bikes/          BikeSpecAsset per bike once generated
  Scripts/
    Core/<Area>/       NoHesi.Core: pure C# models, no UnityEngine (unit-tested under dotnet)
    Runtime/<Area>/    NoHesi.Runtime: MonoBehaviours applying the models; Runtime/Scenes is its own
                       assembly (NoHesi.Scenes) so it can reference URP when present
    Editor/            NoHesi.Editor: AssetGenerator (catalog, scenes, URP assets, build support assets,
                       shader inclusion), BuildScript, build preprocessor
  Tests/EditMode/      NoHesi.Tests.EditMode (NUnit, runs in Unity and under dotnet)
  Tests/PlayMode/      NoHesi.Tests.PlayMode ([UnityTest] physics scenarios)
Docs/                  design.md, architecture.md, areas/<Area>.md, areas/integration-gaps.md
Tools/CompileCheck/    dotnet compile against UnityEngine/UnityEditor reference assemblies (one project per asmdef)
Tools/CoreTests/       dotnet NUnit runner for the EditMode tests
Tools/gen-meta.py      .meta generation for new assets, pinned GUIDs, --check
ProjectSettings/       tags/layers, input axes, quality tiers, build scene list
```

Areas (one folder each under Core, Runtime and the test roots): Shared, Physics, Wheelie, Crash, Traffic, Environment,
Police, Camera, UI, Audio, Progression, Scenes. The data flow per physics step, the service locator (`GameServices`),
the event bus (`RunEvents`) and the layer/tag constants are described in `Docs/architecture.md`.

## Limitations

* **No Unity Editor was available during development.** Every script was compiled against the UnityEngine
  reference assemblies with the dotnet SDK (`Tools/CompileCheck`) and every Core class was tested under dotnet
  (`Tools/CoreTests`), but nothing has been run inside Unity. PlayMode tests, the scene files, the URP assets, the
  Editor scripts, visuals and audio are unverified in-editor. Expect first-run tuning of the WheelCollider-dependent
  values (lean gains, ABS thresholds, wheelie lift) - the Physics, Wheelie and Crash area docs name the first fields
  to adjust.
* The reference assemblies are Unity 2021.3 while the project targets 6000.0: the code avoids APIs only one of them has
  (`Rigidbody.linearVelocity`, `Painter2D`), so it compiles against both. `PhysicMaterial`, whose old name is an error in
  Unity 6, goes through an alias switched by `UNITY_6000_0_OR_NEWER` in three files; that branch is compiled only by the editor. A
  few deprecation warnings (`Rigidbody.velocity`, `angularDrag`) are suppressed where they occur.
* The `.unity` scene files and `Assets/Settings/*.asset` are hand-written minimal YAML. If Unity rejects one, use
  **No Hesi > Rebuild Scenes** / **Regenerate URP Assets**, which write the same scenes and the same per-tier values
  through the editor API.
* Nothing has been built into a player. The shader variant templates, the panel settings asset and the fog
  stripping mode exist because code-created materials, a code-created UI panel and fog enabled from code are the
  three classic "works in the editor, missing in the build" cases; confirm with one development build that the
  menus draw, materials are not pink and distant fog is visible.
  Scene and settings GUIDs are fixed (see `ProjectSettings/EditorBuildSettings.asset` and `QualitySettings.asset`).
* Until **No Hesi > Generate Build Support Assets** has been run once, every scene logs Unity's "No Theme Style Sheet set to
  PanelSettings" warning: the UI panel is created in code and gets its theme one line later. The menus are unaffected.
* After a caught run the bike brakes to a stop in its lane by itself, but it does not steer around traffic.
* Art is placeholder: bikes, cars and the rider are boxes, cylinders and capsules; buildings are cubes with emissive
  windows; the road is a generated mesh. Audio is synthesised, not recorded: the engine is a real-time per-cylinder
  generator (`EngineSynthFilter`), with pre-rendered pitched loops as the Low-preset fallback, and every other sound
  is a generated clip (`ProceduralAudio`). Swap points: `MotorcycleBuilder` / `VehicleBuilder` / `CityGenerator` for
  meshes and prefabs, `PrimitiveFactory.Lit/Emissive` for materials, `ProceduralAudio.Override(name, clip)` for clips.
* Input is the legacy Input Manager only (no Input System package). Rebinding covers one keyboard key and one
  gamepad control per action; the fixed alternate keys (Left / Right arrows, Left Shift) are not rebindable. The legacy
  Input Manager has no vibration API, so the rumble goes through XInput (`PadVibration`): Xbox-type pads on Windows
  only. No touch controls, PC only.
* The Editor assembly (`AssetGenerator`, `BuildScript`, `AlwaysIncludedShadersPreprocessor`) is compile-checked
  against a Unity 2021.1 `UnityEditor.dll`, and the URP-dependent code (`MotionBlurVolumeBinder`, the URP part of
  `AssetGenerator`) against `Tools/CompileCheck/UrpShim`, a hand-copied slice of the URP 17 API. That catches wrong
  members and signatures, not behaviour: both should be checked on first open with the real packages.
* Known per-area gaps and limitations (the difficulty ramp reaches traffic and road only through `Difficulty01`, no
  generated catalog or bindings asset is committed, and more) are collected in `Docs/areas/integration-gaps.md`, which also lists the reported gaps that have since been closed.
* Save files are plain JSON in `Application.persistentDataPath/nohesi_save.json` without checksum.

## Credits

Design, code, procedural art and audio: the No Hesi project. Built with Unity 6 and the Universal Render Pipeline,
NUnit for tests, and the dotnet SDK for the out-of-editor compile and test harness. All assets are generated at
runtime; no third-party art or audio is included.
