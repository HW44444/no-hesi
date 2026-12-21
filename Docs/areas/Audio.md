# Audio area – procedural engine, wind, tyres, rain, sirens, impacts

Owner files: `Assets/Scripts/Core/Audio/`, `Assets/Scripts/Runtime/Audio/`, `Assets/Tests/EditMode/Audio/`,
`Assets/Tests/PlayMode/Audio/`.

No audio assets exist, so every sound is synthesised once at start-up into an `AudioClip` and then only pitched,
gained and filtered. Nothing allocates per frame after the clips are built.

## 1. Design

```
Core (NoHesi.Core.Audio, no UnityEngine)            Runtime (NoHesi.Audio)
 Synth        oscillators/noise/filters/envelopes    ProceduralAudio   static clip cache (AudioClip.Create + SetData), WarmAll, Override
 SynthClips   one recipe per sound (asset swap pt)   AudioSourceFactory
 EngineSoundModel  rpm/throttle/shift → layers       EngineAudio   on the bike: real-time voice (EngineSynthFilter) or 4 loops + low-pass; clack/pop one-shots
 EngineSynth  per-cylinder pulse train, airbox      EngineSynthFilter  OnAudioFilterRead → EngineSynth.Render
 WindModel, TyreSoundModel                           BikeAudio     wind, tyre roll, squeal/hiss, suspension bumps, rain-on-helmet
 TrafficAudioModel (hum, drones, pass-by)            WorldAudio    hum bed, 8 pooled 3D drones, whoosh, horn (needs TrafficManager, optional)
 SirenModel                                          PoliceAudio   distant 2D siren by threat, 3D wail/yelp on ISirenSource emitters, global muffle
 ImpactAudioModel                                    CrashAudio    crash impact, relay impacts, scrape loop, ragdoll thuds (+ CollisionImpulseRelay)
 WeatherAudioModel (thunder delay, visor ticks)      WeatherAudio  thunder after WeatherSystem.LightningStruck, visor droplet ticks in first person
                                                     AudioSettingsApplier  GameSettingsData volumes → AudioMix / AudioListener.volume
                                                     AudioRig.Create(bike) one-call bootstrap
```

Per frame (`LateUpdate`, after physics and camera): each MonoBehaviour reads `IPlayerMotorcycle.Telemetry`
(and weather / traffic / threat), steps its Core model with `Time.deltaTime`, and writes `pitch`, `volume`,
`panStereo` and filter cutoffs. One-shots go through `PlayOneShot` on a dedicated source whose `pitch` is set
first. All Core models are deterministic and bounded (gains 0..1) and are what the EditMode tests cover.

### Clips (SynthClips → ProceduralAudio names)

| Name | Recipe | Loop / shot |
|---|---|---|
| `engine_low[@ref]` | polyBLEP saw + pulse at the reference fundamental, resonant "airbox" low-pass, soft clip | exact-cycle loop, 1 s |
| `engine_mid[@ref]` | partials 2–6 with a +6 dB peak near the exhaust note | exact-cycle loop |
| `engine_rumble[@ref]` | low-passed pulse at half the reference (sub octave) | exact-cycle loop |
| `engine_intake` | pink noise band-passed 450 Hz–2.2 kHz | cross-faded loop |
| `wind` | white noise < 1.5 kHz (runtime adds its own speed low-pass) | cross-faded loop, 2 s |
| `tyre_roll` | brown noise 80 Hz–1.2 kHz with 7 Hz flutter | cross-faded loop |
| `tyre_squeal` / `tyre_hiss` | 1.8 kHz tone with vibrato + band noise / white noise 3–7 kHz | loops |
| `rain` | sparse impulses through a 3.5 kHz band-pass over a pink bed | cross-faded loop |
| `traffic_hum` | brown+pink < 400 Hz with slow swell | cross-faded loop, 3 s |
| `vehicle_drone` | pulse + saw + sub at 60 Hz, low-passed | exact-cycle loop |
| `siren_wail` / `siren_yelp` | triangle sweep 640→1280 Hz over 3 s / 700→1400 Hz over 0.35 s, detuned chorus voice, both snapped to whole cycles | phase-exact loops |
| `scrape` | band-passed noise 2.6 kHz + 4.2 kHz peak, 23 Hz flutter | cross-faded loop |
| `impact`, `body_thud`, `suspension_bump` | noise burst + decaying resonant modes (75/130/1250/2700 Hz; 110/190 Hz; 60 Hz) | one-shots |
| `gear_clack`, `exhaust_pop`, `whoosh`, `horn`, `ui_blip` | click + ring; low-passed burst; band-pass sweeping 2 kHz→300 Hz; two-tone square; sine | one-shots |

Loops are seamless by construction: periodic recipes render a whole number of cycles (`Synth.LoopLength` /
`LoopFrequency`), noise recipes render `n + fade` samples and `Synth.MakeSeamless` cross-fades the overflow into
the head so sample `n-1` → sample `0` is the original continuation. The EditMode test checks every loop's seam
step against its largest internal step.

### Engine (`EngineSoundModel`, `EngineSynth`, `EngineAudio`)

Two renderers share the model below; `EngineAudio.synthesis` picks one (Auto = real-time, loops on the Low preset).

* **Real-time voice (design §14, default).** `EngineSynthFilter` sits beside an AudioSource playing a silent carrier
  loop and replaces the buffer in `OnAudioFilterRead` with the Core `EngineSynth`: a per-cylinder pulse train (each
  cylinder fires once per 720° of crank at its place in the firing order and contributes a pulse-windowed saw whose
  leading edge is band-limited with a polyBLEP), a DC blocker, a resonant "airbox" state-variable band-pass whose
  centre climbs with rpm, white noise through a second band-pass for the intake, a one-pole low-pass and a soft clip.
  Layouts (`EngineSynth.Voice.For`): twin = 2 cylinders at 0° / 270° (270 / 450 intervals: the thump), triple = 3 at
  even 240° (the howl), inline four = 4 at even 180° with a little cylinder-to-cylinder spread (the scream plus a
  half-order rumble), V4 = 4 at 0° / 90° / 290° / 380° (two close pairs: the bark). Firing frequency =
  `rpm/60 · cylinders/2`. `EngineAudio` calls `SetTargets(rpm, throttle, rpmFraction, OverallLevel·gain,
  IntakeGain·gain, cutoff)` every frame; the audio thread smooths every parameter per sample (12 ms), never
  allocates and calls no Unity API.
* **Loop layers (Low preset fallback).** Four pre-rendered looping clips pitched and gained by the model, as
  described in the bullets below.

* Fundamental `f = rpm / 60 × firingsPerRev` (inline four 2, twin 1, triple 1.5, picked from the catalog's
  `manufacturerStyle` by `CharacterFromStyle`). Layer pitch = `f / ReferenceHz` (240 Hz for fours, 180 for the
  triple, 120 for twins) so idle..redline stays inside Unity's 0.1..3 pitch window; the engine clips are
  rendered per reference and cached under `engine_low@120` etc.
* Gains: rumble dominates at idle, mid harmonics at redline; throttle adds brightness (`ThrottleBrightness × r`)
  and the intake noise (`IntakeGainMax × throttle × (0.3 + 0.7 r)`); closed throttle sits at
  `ClosedThrottleLevel`. Gains are exponentially smoothed then multiplied by the shift dip and limiter stutter.
* Low-pass cutoff `lerp(LowpassClosedHz, LowpassOpenHz, open²)`, `open = 0.65·throttle + 0.35·r`.
* Shift: when `IsShifting` rises (or the gear number changes between non-neutral gears) the gain drops to
  `ShiftDipGain` and recovers at `ShiftRecoveryRate` once the shift ends; `Events.ShiftClack` fires once.
* Pops: throttle above `PopThrottleFrom`, then below `PopThrottleTo` within `PopWindowS`, at `r ≥ 0.6` arms
  1–4 pops spread over 0.1–0.4 s (seeded rng, no re-arm until the throttle opens again).
* Limiter: `RevLimiterCut > 0` modulates all gains with a square wave at `StutterHz` of depth `StutterDepth × cut`.
* `EngineAudio` also writes the side-chain `AudioMix.EnvironmentDuck = 1 − 0.3·r·throttle` (≈ −3 dB).

### Wind, tyres, bumps, rain (`WindModel`, `TyreSoundModel`, `BikeAudio`)

* Wind gain `(v / FullGainSpeedMs)³`, × `FirstPersonBoost` in first person, × `(1 − TuckReduction·tuck)`;
  cutoff `lerp(CutoffMin, CutoffMax, √x)` capped at `HelmetCutoffHz` in first person; stereo flutter
  (`panStereo`) above `FlutterStartMs` (150 km/h). View comes from an `ICameraViewSource` service if the
  Camera area registers one, else from `GameServices.Save.Data.settings.cameraMode`, or the `viewMode` override.
* Rolling gain `x^RollExponent`, `x = v / RollFullSpeedMs`, boosted by wetness (spray); pitch follows speed.
* Squeal per wheel: `0` while grounded slip ≤ `SquealSlipThreshold` (0.2) or speed < 1.5 m/s, else
  `clamp01(inverseLerp(threshold, SquealSlipFull, slip) × clamp(load / NominalLoadN, 0.25, 1.5))`; the two
  wheels sum. Wetness cross-fades squeal → hiss (`WetMix`), with `squeal + hiss ≤ 1` guaranteed. Attack is
  faster than release.
* Bumps: compression rate of `SuspensionFront01/Rear01` above `BumpRateThreshold` (2.5 travel/s) while grounded
  fires a thud (gain from the rate, per-wheel cooldown, extension ignored).
* Rain: `IWeatherState.RainIntensity × rainGain`, × 1.5 in first person, × 0.15 in tunnels (road sampled every
  0.1 s), pitch rising a little with speed, helmet low-pass in first person.

### Traffic (`TrafficAudioModel`, `WorldAudio`)

* Hum gain `HumMaxGain × min(1, nearby / HumFullCount)` for vehicles within `HumRadiusM`; pitch from their mean speed.
* Drones: the `dronePoolSize` (8) nearest vehicles get a 3D source each (log rolloff 4–90 m, doppler 1),
  pitched `lerp(DronePitchMin, DronePitchMax, v / DroneFullSpeedMs) × class multiplier` (bike 2.2, car 1,
  truck 0.55). Slots stay with their vehicle while it remains among the nearest and cross-fade on reassignment.
* Pass-by: every vehicle within `trackRadiusM` is tracked in the bike frame; when its longitudinal offset changes
  sign with `|lateral| ≤ PassLateralM` (3 m) and `|relative speed| ≥ PassMinRelativeMs` a whoosh plays, panned to
  the vehicle's side, louder and higher with relative speed. `RunEvents.NearMiss` also whooshes and honks the
  nearest vehicle with probability `hornChance`.

### Police (`SirenModel`, `PoliceAudio`)

* Threat = max(`RunEvents.PoliceThreatChanged`, `IRunClock.PoliceThreat`). Distant 2D siren gain
  `DistantMaxGain × smoothstep(inverseLerp(0.25, 0.7, threat))` with a slow pitch wobble; pattern wail/yelp with
  hysteresis around `YelpIntensity`.
* Pursuit: emitters implement `ISirenSource { SirenOn, Intensity, Transform }` and are registered in
  `GameServices.Get<ISirenSourceRegistry>()` (PoliceAudio registers a `SirenSourceRegistry` if the Police area
  did not). Each gets a 3D wail+yelp pair (6–250 m, doppler) cross-faded by its intensity.
* Muffle: `AudioMix.GlobalLowpassHz = lerp(22 kHz, MuffleCutoffHz, inverseLerp(0.7, 1, threat))`; engine, wind
  and rain clamp their filters to it (design §14: low-pass everything but the sirens at threat > 0.7).

### Crash (`ImpactAudioModel`, `CrashAudio`)

* `RunEvents.Crashed` → impact one-shot, gain `lerp(0.45, 1, Severity)`, pitch lower for heavier hits; the
  rider-layer rigidbodies within `riderSearchRadiusM` are cached (`OverlapSphereNonAlloc`, no allocation).
* `CollisionImpulseRelay` (added to the player's root by CrashAudio) forwards `OnCollisionEnter` impulses:
  secondary impacts above `ImpulseMinNs` (150 N·s), full at 4000 N·s, 0.15 s cooldown, suppressed for 0.3 s
  after the crash event so the big hit is not doubled.
* Scrape loop while `IsCrashed` and the bike moves faster than `ScrapeMinSpeedMs` (2 m/s), full at 20 m/s.
* Ragdoll thuds: in `FixedUpdate` each cached body's velocity is fed to the model; a change ≥ `ThudDeltaVMin`
  (2.5 m/s) in one step thuds (per-body 0.25 s and global 0.06 s cooldowns). No Crash-area type is referenced.

### Mix

`AudioMix` holds channel volumes (Master, Engine, Environment, Effects, Music, Ui). `AudioSettingsApplier`
copies `GameSettingsData.masterVolume / engineVolume / environmentVolume / effectsVolume / uiVolume / musicVolume`
(re-read every 0.5 s from `GameServices.Save`, or `Apply(...)` directly), puts the master on `AudioListener.volume`
and multiplies the environment / effects / UI settings with their Inspector trims. No AudioMixer asset exists; all
levels are plain `AudioSource.volume` scaling.

### Weather one-shots (`WeatherAudioModel`, `WeatherAudio`)

* **Thunder** (design §5.6): `WeatherAudio` subscribes to `WeatherSystem.LightningStruck(distance)`; the Core model
  queues the strike (up to 8) and reports it `distance / 343` seconds later with a gain (1 at ≤ 300 m → 0.25 at
  ≥ 4 km) and a low-pass cutoff (6 kHz → 500 Hz) that make a near strike a crack and a far one a roll, and a random
  pitch 0.8–1.15. The clip (`SynthClips.Thunder`, 4.5 s) is a broadband crack with two later reports over a brown
  noise rumble under 160 Hz that swells and decays. Two voices overlap.
* **Visor droplet ticks** (design §14): in first person (`ICameraViewSource`, else the saved camera mode) the model
  fires irregular ticks at `16/s × IWeatherState.VisorDroplets` (none below 0.03), each with its own gain, pan and
  one of three pitch voices; `SynthClips.DropletTick` is a 30 ms click through a 4.2 kHz band-pass with a short
  ring. Both play on the Environment channel.

## 2. Tuning guide

| Field (component) | What it does | Typical |
|---|---|---|
| `EngineAudio.masterGain`, `lowLayerGain`, `midLayerGain`, `rumbleLayerGain`, `intakeLayerGain` | Layer balance before the Engine channel | 0.85 / 1 / 0.8 / 0.9 / 0.6 |
| `EngineAudio.tuning.characterFromSpec` | Take firings/rev, reference and tonal balance from the bike style | on |
| `…lowpassClosedHz` / `lowpassOpenHz` | Engine filter at closed throttle / full throttle | 900 / 6500–10000 Hz |
| `…shiftDipGain`, `shiftRecoveryRate` | Depth and recovery of the gear-change cut | 0.35, 14 /s |
| `…popMinRpmFraction`, `popCountMin/Max`, `popGainMin/Max` | Overrun pops | 0.6, 1–4, 0.35–0.9 |
| `…stutterHz`, `stutterDepth` | Rev-limiter stutter | 24 Hz, 0.85 |
| `EngineAudio.environmentDuck` | Side-chain amount at full throttle and redline | 0.3 (−3 dB) |
| `BikeAudio.wind.fullGainSpeedMs` | Speed for full wind (cubic below) | 70 m/s |
| `…wind.firstPersonBoost`, `helmetCutoffHz` | Helmet-cam loudness and muffling | 1.6, 2200 Hz |
| `…wind.flutterStartMs`, `flutterHz`, `flutterDepth` | High-speed stereo flutter | 41.7 m/s, 11 Hz, 0.35 |
| `BikeAudio.tyres.squealSlipThreshold` / `squealSlipFull` | Slip where squeal starts / peaks (dry) | 0.2 / 0.6 |
| `…tyres.wetCrossfadeStart` | Wetness where squeal becomes hiss | 0.2 |
| `…tyres.bumpRateThreshold` / `bumpRateFull` | Suspension compression rate for a thud | 2.5 / 8 travel/s |
| `BikeAudio.rainGain`, `rainFirstPersonBoost`, `rainTunnelFactor` | Rain bed level | 0.6, 1.5, 0.15 |
| `WorldAudio.dronePoolSize`, `droneMinDistanceM`, `droneMaxDistanceM`, `droneDoppler` | Vehicle drones | 8, 4 m, 90 m, 1 |
| `WorldAudio.tuning.humRadiusM`, `humFullCount`, `humMaxGain` | Hum bed | 120 m, 12, 0.5 |
| `…tuning.passLateralM`, `passMinRelativeMs`, `passFullRelativeMs` | Pass-by whoosh window | 3 m, 8 m/s, 30 m/s |
| `WorldAudio.hornChance`, `hornCooldownS` | Honks on near misses | 0.35, 2.5 s |
| `PoliceAudio.tuning.distantStartThreat` / `distantFullThreat` / `distantMaxGain` | Tier-1 distant siren | 0.25 / 0.7 / 0.35 |
| `…tuning.yelpIntensity`, `yelpHysteresis` | Wail→yelp switch | 0.65, 0.08 |
| `…tuning.muffleStartThreat`, `muffleCutoffHz` | Global low-pass at high threat | 0.7, 1800 Hz |
| `PoliceAudio.sirenMinDistanceM` / `sirenMaxDistanceM` | Pursuit siren rolloff | 6 / 250 m |
| `CrashAudio.tuning.crashGainMin/Max`, `crashPitchHeavy/Light` | Crash impact scaling by severity | 0.45–1, 0.75–1.15 |
| `…tuning.impulseMinNs` / `impulseFullNs` | Relay impact threshold / full gain | 150 / 4000 N·s |
| `…tuning.scrapeMinSpeedMs` / `scrapeFullSpeedMs` / `scrapeMaxGain` | Slide scrape | 2 / 20 m/s, 0.8 |
| `…tuning.thudDeltaVMin` / `thudDeltaVFull` | Ragdoll thud sensitivity | 2.5 / 10 m/s |
| `CrashAudio.crashSuppressS`, `riderSearchRadiusM`, `maxRiderBodies` | Relay suppression, ragdoll search | 0.3 s, 12 m, 16 |
| `AudioSettingsApplier.reapplyIntervalS`, `masterOnListener` | Live settings, where master is applied | 0.5 s, on |
| `ProceduralAudio.DefaultSampleRate` | Clip sample rate (set before `WarmAll`) | 44100 |

Asset swap: `ProceduralAudio.Override(AudioClipNames.X, clip)` before the components start (or any time; they
re-fetch on enable) replaces a synthesised clip with an authored one of any length; loops must still loop
cleanly on their own. The engine layers are expected at `EngineSoundModel.Settings.ReferenceHz` fundamental.

## 3. Verification

* `Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Audio` – 112 EditMode tests: generators and
  filters (bounds, pass/stop bands, stability over 20 s of noise), every loop seamless and audible, every one-shot
  ending silent, engine pitch monotonic in rpm and inside 0.08..3 for all four characters, gains bounded over
  20 000 random steps, shift dip/clack once, limiter stutter rate, pops only at high rpm, wind cubic/monotonic,
  squeal silent at or below the threshold, wet hiss crossfade, bumps with cooldown, siren tiers and hysteresis,
  pass-by detection and slot recycling, impact thresholds/cooldowns, thud detection.
* `Assets/Tests/PlayMode/Audio/AudioPlayTests.cs` – 15 `[UnityTest]`s (run inside Unity): clip cache and
  override, engine pitch/filter/duck from scripted telemetry, shift dip, no-player silence, wind by speed and view
  (saved camera mode fallback), squeal/hiss by slip and wetness, rain by weather, crash impact/scrape/relay
  suppression/ragdoll thud via a Rider-layer rigidbody, distant siren and global muffle by threat, pursuit slot
  assignment through the registry, near-miss whoosh without traffic, settings applier, `AudioRig.Create`; the
  real-time engine path (default; firing frequency and gain from telemetry, the bike's cylinder layout, live fall
  back to the loops on the Low preset) and the weather one-shots (thunder one second after a 343 m strike, visor
  ticks only in first person and only in rain).
* EditMode additions: `EngineSynthTests` (cylinder counts and firing orders, output bounded and periodic with the
  engine cycle, even firing repeats at the firing interval while the twin and V4 do not, pitch follows rpm,
  throttle / gain / intake, block-boundary continuity, stereo interleave, parameter glide, extreme rpm, reset) and
  `WeatherAudioModelTests` (thunder delay, distance gain and cutoff, queue, tick rate, irregularity and bounds,
  determinism, the two clips).

## 4. Limitations

* Everything is synthesised: it reads as a stylised engine/wind/siren, not a recording. The recipes are the swap
  point; authored clips drop in by name.
* The real-time engine is one voice per bike layout (pulse train + airbox + intake noise); exhaust pops and gear
  clacks are still one-shots, and the wind stays a filtered loop rather than a second streaming generator. On the
  Low preset the pitched loops play, where very low pitches (< 0.15, twin idle) sound grainy.
* `OnAudioFilterRead` only runs with an audio device: on a host without one `EngineSynthFilter.RenderedFrames`
  stays 0 and the PlayMode tests assert the targets, not the rendered samples (those are covered in EditMode).
* No AudioMixer: the threat muffle is applied by each component's own `AudioLowPassFilter` (the engine synth takes
  it through its cutoff), so sources from other areas are not muffled.
* Thunder is not occluded or reverberated by tunnels; the rain bed itself is cut there by the weather values.
* Pass-by and horn directions use `panStereo`, not HRTF; vehicle drones use Unity's logarithmic rolloff.
* `WorldAudio` reads `TrafficManager.Active` and `FindNearest` (Traffic area); without it the hum, drones and
  horn are silent but near-miss whooshes still play from `RunEvents`.
* Pursuit sirens appear only if the Police area registers `ISirenSource` emitters in the registry; otherwise only
  the distant threat siren plays.
* First-person detection and the rider tuck come from the Camera area's `RiderCamera` (`ICameraViewSource`); with
  no rider camera in the scene the saved camera mode is used and the tuck is 0.
* `AudioRig.EnsureListener` uses `FindFirstObjectByType` once at bootstrap (one allocation, documented); the
  crash-time ragdoll search is `OverlapSphereNonAlloc` and allocation-free.
* PlayMode tests are compile-checked here and execute only inside Unity.
