# Audio area – procedural engine, wind, tyres, rain, sirens, impacts

Owner files: `Assets/Scripts/Core/Audio/`, `Assets/Scripts/Runtime/Audio/`, `Assets/Tests/EditMode/Audio/`,
`Assets/Tests/PlayMode/Audio/`.

No audio assets exist, so every sound is synthesised once at start-up into an `AudioClip` and then only pitched,
gained and filtered. Nothing allocates per frame after the clips are built.

## 1. Design

```
Core (NoHesi.Core.Audio, no UnityEngine)            Runtime (NoHesi.Audio)
 Synth        oscillators/noise/filters/envelopes    ProceduralAudio   static clip cache (AudioClip.Create + SetData), WarmAll, Override
 SynthClips   one recipe per sound (asset swap pt)   AudioSourceFactory, OneShotPool (overlapping one-shots), MuffledSource (threat low-pass)
 EngineSoundModel  rpm/throttle/shift → layers       EngineAudio   on the bike: real-time voice (EngineSynthFilter) or 4 loops + low-pass; clack/pop one-shots
 EngineSynth  per-cylinder pulse train, airbox      EngineSynthFilter  OnAudioFilterRead → EngineSynth.Render
 WindModel, TyreSoundModel                           BikeAudio     wind + helmet boom, tyre roll, squeal/hiss, free front wheel, bumps, rain, tunnel amount
 TrafficAudioModel (hum, drones, pass-by)            WorldAudio    hum bed, 8 pooled 3D drones, whoosh, horn (needs TrafficManager, optional)
 SirenModel                                          PoliceAudio   distant 2D siren by threat, 3D wail/yelp on ISirenSource emitters, global muffle
 ImpactAudioModel                                    CrashAudio    crash impact, relay impacts, scrape loop, ragdoll thuds (+ CollisionImpulseRelay)
 WeatherAudioModel (thunder delay, visor ticks)      WeatherAudio  thunder after WeatherSystem.LightningStruck, visor droplet ticks in first person
 OutputLimiter, MixMath                              ListenerMix   master stage on the AudioListener: tunnel reverb, limiter
                                                     UiAudio       menu clicks and blips (survives scene loads and the listener pause)
                                                     AudioSettingsApplier  GameSettingsData volumes → AudioMix / AudioListener.volume
                                                     AudioRig.Create(bike) one-call bootstrap
```

Per frame (`LateUpdate`, after physics and camera): each MonoBehaviour reads `IPlayerMotorcycle.Telemetry`
(and weather / traffic / threat), steps its Core model with `Time.deltaTime`, and writes `pitch`, `volume`,
`panStereo` and filter cutoffs. What depends on single physics steps (suspension bumps, the front wheel's
touchdown, collision impulses, ragdoll thuds) is detected in `FixedUpdate`, so it does not vary with the frame rate.
One-shots that can overlap go through a `OneShotPool`: pitch and pan belong to the AudioSource and act on everything
still sounding on it, so each shot gets the voice that has been idle longest. All Core models are deterministic and bounded (gains 0..1) and are what the EditMode tests cover.

### Clips (SynthClips → ProceduralAudio names)

| Name | Recipe | Loop / shot |
|---|---|---|
| `engine_low[@ref]` | polyBLEP saw + pulse at the reference fundamental, resonant "airbox" low-pass, soft clip | exact-cycle loop, 1 s |
| `engine_mid[@ref]` | partials 2–6 with a +6 dB peak near the exhaust note | exact-cycle loop |
| `engine_rumble[@ref]` | low-passed pulse at half the reference (sub octave) | exact-cycle loop |
| `engine_intake` | pink noise band-passed 450 Hz–2.2 kHz | cross-faded loop |
| `wind` | white noise 60 Hz–8 kHz, brighter than it is ever heard: the runtime low-pass shapes it with speed | cross-faded loop, 2 s |
| `helmet_boom` | white noise through a narrow (Q 4, twice) band-pass at 180 Hz | cross-faded loop, 2 s |
| `wheel_whirr` | 320 + 640 Hz tread hum over 1.5 kHz noise beating once per wheel turn | loop, 1.5 s |
| `tyre_roll` | brown noise 80 Hz–1.2 kHz with 7 Hz flutter | cross-faded loop |
| `tyre_squeal` / `tyre_hiss` | 1.8 kHz tone with vibrato + band noise / white noise 3–7 kHz | loops |
| `rain` | sparse impulses through a 3.5 kHz band-pass over a pink bed | cross-faded loop |
| `traffic_hum` | brown+pink < 400 Hz with slow swell | cross-faded loop, 3 s |
| `vehicle_drone` | pulse + saw + sub at 60 Hz, low-passed | exact-cycle loop |
| `siren_wail` / `siren_yelp` | triangle sweep 640→1280 Hz over 3 s / 700→1400 Hz over 0.35 s, detuned chorus voice, both snapped to whole cycles | phase-exact loops |
| `scrape` | band-passed noise 2.6 kHz + 4.2 kHz peak, 23 Hz flutter | cross-faded loop |
| `impact`, `body_thud`, `suspension_bump` | noise burst + decaying resonant modes (75/130/1250/2700 Hz; 110/190 Hz; 60 Hz) | one-shots |
| `gear_clack`, `exhaust_pop`, `whoosh`, `horn`, `ui_blip`, `ui_click`, `tyre_chirp` | click + ring; low-passed burst; band-pass sweeping 2 kHz→300 Hz; two-tone square; sine; 1.3 kHz tick; squeal falling 2.1→1.3 kHz | one-shots |

Loops are seamless by construction: periodic recipes render a whole number of cycles (`Synth.LoopLength` /
`LoopFrequency`), noise recipes render `n + fade` samples and `Synth.MakeSeamless` cross-fades the overflow into
the head so sample `n-1` → sample `0` is the original continuation. Oscillator phases are accumulated in double
precision, or the last cycle would drift against the first. The EditMode test compares the samples around the seam of
the periodic loops with those one period earlier, bounds the bend of the waveform at the seam for the others, and
checks that loops cut to a wrong length fail.

**Output device changes.** Unity restarts its audio system when the output device changes (headphones, HDMI): all sources
stop, and clips generated by script may lose their samples. `ProceduralAudio` subscribes to
`AudioSettings.OnAudioConfigurationChanged`, fills every generated clip again and raises `ClipsRestored`; each component
then fetches its clips and starts its loops (the same `FetchAndPlay` that runs in `OnEnable`).

### Engine (`EngineSoundModel`, `EngineSynth`, `EngineAudio`)

Two renderers share the model below; `EngineAudio.synthesis` picks one (Auto = real-time, loops on the Low preset).

* **Real-time voice (design §14, default).** `EngineSynthFilter` sits beside an AudioSource playing a silent carrier
  loop and replaces the buffer in `OnAudioFilterRead` with the Core `EngineSynth`: a per-cylinder pulse train (each
  cylinder fires once per 720° of crank at its place in the firing order and contributes a pulse-windowed saw whose
  leading edge is band-limited with a polyBLEP of half the textbook size, because it steps by 1 and not by 2; the energy
  between the harmonics is 45 dB down or better), a DC blocker, a resonant "airbox" state-variable band-pass whose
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
  `ShiftDipGain` (near silence) for `ShiftCutS` (50 ms), shortened by `QuickshiftCutReduction × quickshifter` (20 ms with
  a full one), and recovers at `ShiftRecoveryRate`. A clutch shift then stays at the closed-throttle level for as long as
  the physics keep the throttle cut. `Events.ShiftClack` fires once, with a `ClutchChirp` of `1 − quickshifter`.
* Pops: throttle above `PopThrottleFrom`, then below `PopThrottleTo` within `PopWindowS`, at `r ≥ 0.6` arms
  1–4 pops spread over 0.1–0.4 s (seeded rng, no re-arm until the throttle opens again). The applied throttle also
  drops in the gearbox and limiter cuts; those neither arm pops nor use up the window. A quickshifted full-throttle
  upshift at `r ≥ 0.6` cracks `QuickshiftPops` (1) times as the ignition returns.
* Limiter: `RevLimiterCut > 0` modulates all gains with a square wave at `StutterHz` of depth `StutterDepth × cut`.
* `EngineAudio` also writes the side-chain `AudioMix.EnvironmentDuck = 1 − 0.3·r·throttle` (≈ −3 dB).

### Wind, tyres, bumps, rain (`WindModel`, `TyreSoundModel`, `BikeAudio`)

* Wind gain `(v / FullGainSpeedMs)³`, × `FirstPersonBoost` in first person, × `(1 − TuckReduction·tuck)`;
  cutoff `lerp(CutoffMin, CutoffMax, x)`, in first person up to `HelmetCutoffHz` only (it still opens with speed); the
  helmet's 180 Hz resonance is a second loop at `HelmetResonance × wind gain`, first person only; stereo flutter
  (`panStereo`) above `FlutterStartMs` (150 km/h). View comes from an `ICameraViewSource` service if the
  Camera area registers one, else from `GameServices.Save.Data.settings.cameraMode`, or the `viewMode` override.
* Rolling gain `x^RollExponent`, `x = v / RollFullSpeedMs`, boosted by wetness (spray); pitch follows speed. The front
  wheel makes `FrontRollShare` of it, the rear the rest, each only while it is on the ground.
* Squeal per wheel: `0` while grounded slip ≤ `SquealSlipThreshold` or speed < 1.5 m/s, else
  `clamp01(inverseLerp(threshold, SquealSlipFull, slip) × clamp(load / NominalLoadN, 0.25, 1.5))`; the two
  wheels sum. Slip is the telemetry's normalised value (`TireModel.CombinedSlip`: **1 = the friction peak**, which is the
  design's 20 % slip ratio, ~2.4 = sliding). The threshold 0.85 is 98 % of the available grip, so a faint squeal warns
  of the limit and the full one (1.8) means the tyre has let go. The wetness under the wheels (telemetry, drier in
  tunnels) cross-fades squeal → hiss (`WetMix`), with `squeal + hiss ≤ 1` guaranteed. Attack is faster than release.
* Wheelie (design §7.7): once the front wheel has been off the ground for `AirborneMinS`, its share of the rolling noise
  is gone and a whirr follows its own rim speed (`MotorcycleTelemetry.FrontWheelSpeedMs`) as it spins down. On touchdown
  the tyre chirps by the difference between road speed and the speed the wheel had in the air (2–14 m/s, weak on wet).
* Bumps: compression rate of `SuspensionFront01/Rear01` above `BumpRateThreshold` (2.5 travel/s) while grounded
  fires a thud (gain from the rate, per-wheel cooldown, extension ignored). `StepContact` runs once per physics step.
* Rain: `rainGain ×` the rain under the open sky (`WeatherSystem.OpenAirRainIntensity`) to the power of
  `rainLevelExponent` (0.5: the intensity is a drop rate, a third of full for a downpour at a standstill, and the
  amplitude of noise goes with the root of the rate), × 1.5 in first person, faded to
  `rainTunnelFactor` with the tunnel amount, smoothed, pitch rising a little with speed, helmet low-pass in first person.
  `IWeatherState.RainIntensity` itself falls to 0 in one step at the portal, so it is used only without a WeatherSystem.
* Tunnel amount (`AudioMix.Tunnel01`): `WeatherSystem.Tunnel01`, else a road sample every 0.1 s, smoothed. The listener's
  reverb and the thunder read it.

### Traffic (`TrafficAudioModel`, `WorldAudio`)

* Hum gain `HumMaxGain × min(1, nearby / HumFullCount)` for vehicles within `HumRadiusM`; pitch from their mean speed.
* Drones: the `dronePoolSize` (8) nearest vehicles get a 3D source each (log rolloff 4–90 m, doppler 1),
  pitched `lerp(DronePitchMin, DronePitchMax, v / DroneFullSpeedMs) × class multiplier` (bike 2.2, car 1,
  truck 0.55). Slots stay with their vehicle while it remains among the nearest and cross-fade on reassignment.
* Pass-by: every vehicle within `trackRadiusM` is tracked in the bike frame; when its longitudinal offset changes
  sign with `|lateral| ≤ PassLateralM` (3 m) and `|relative speed| ≥ PassMinRelativeMs` a whoosh plays, louder and
  higher with relative speed, louder the closer the vehicle (`PassNearLateralM`, `PassEdgeGain`), sweeping out to its
  side over `whooshSweepS`. The offsets are taken in the level frame of the bike's heading, not in its leaned axes.
* `RunEvents.NearMiss` arrives when the bike has cleared the vehicle, up to 0.3 s after it drew level. It names the
  vehicle (`VehicleId`, `SideSign`), so it whooshes only if that vehicle's crossing did not, and makes that driver honk
  with probability `hornChance`. The horn stays with the vehicle.
* A pooled 3D source handed to another vehicle jumps; Unity would turn the jump into a doppler glitch, so
  `AudioSourceFactory.Follow` keeps its doppler off for two frames (drones, horn, pursuit sirens).

### Police (`SirenModel`, `PoliceAudio`)

* Threat = max(`RunEvents.PoliceThreatChanged`, `IRunClock.PoliceThreat`). Distant 2D siren gain
  `DistantMaxGain × smoothstep(inverseLerp(0.4, 0.8, threat))` with a slow pitch wobble; pattern wail/yelp with
  hysteresis around `YelpIntensity`.
* Caught (design §2.4): while the threat stands at 1 (the RunDirector holds it there for the 2 s CAUGHT overlay) the
  distant siren swells to `CaughtGain` over `CaughtRampS`, and falls back in half that time.
* Pursuit: emitters implement `ISirenSource { SirenOn, Intensity, Transform }` and are registered in
  `GameServices.Get<ISirenSourceRegistry>()` (PoliceAudio registers a `SirenSourceRegistry` if the Police area
  did not). Each gets a 3D wail+yelp pair (6–250 m, doppler) cross-faded by its intensity.
* Muffle: `AudioMix.GlobalLowpassHz = lerp(22 kHz, MuffleCutoffHz, inverseLerp(0.7, 1, threat))`. Engine loops, wind,
  rain and thunder clamp their own filters to it; every other source carries a `MuffledSource`, whose filter is switched
  off below the threshold (design §14: low-pass everything but the sirens at threat > 0.7). It sits on the sources and
  not on the listener, because sources that bypass the listener's effects would also bypass its limiter.

### Crash (`ImpactAudioModel`, `CrashAudio`)

* `RunEvents.Crashed` → impact one-shot, gain `lerp(0.45, 1, Severity)`, pitch lower for heavier hits.
* `CollisionImpulseRelay` (added to the player's root by CrashAudio) forwards `OnCollisionEnter` impulses:
  secondary impacts above `ImpulseMinNs` (150 N·s), full at 4000 N·s, 0.15 s cooldown. The CrashSystem raises the crash
  of a collision one physics step after the callback, so an impulse is held for `ImpactHoldSteps` (2) and discarded if
  the crash event arrives, which has its own sound; after it, impulses are ignored for 0.3 s.
* Scrape loop while `IsCrashed`, the frame touched something within `contactMemoryS` (the relay's `OnCollisionStay`) and
  its sliding speed along that surface is above `ScrapeMinSpeedMs` (2 m/s), full at 20 m/s. A riderless bike still
  rolling, or one in the air, does not scrape.
* Ragdoll thuds: `CrashAudio` listens to `RiderRagdoll.Impact` (the registered ragdoll), which every released body part
  raises when it hits something; from `ThudDeltaVMin` (2.5 m/s of impulse per kilogram) it thuds, at most once per
  `ThudCooldownS` (0.06 s: the parts of a body landing together are one). Independent of `RunEvents.Crashed` and of who
  subscribed to it first.

### Mix

`AudioMix` holds channel volumes (Master, Engine, Environment, Effects, Music, Ui). `AudioSettingsApplier`
copies `GameSettingsData.masterVolume / engineVolume / environmentVolume / effectsVolume / uiVolume / musicVolume`
(re-read every 0.5 s from `GameServices.Save`, or `Apply(...)` directly), puts the master on `AudioListener.volume`
and multiplies the environment / effects / UI settings with their Inspector trims. No AudioMixer asset exists; all
levels are plain `AudioSource.volume` scaling. The music channel has no source and no slider yet.

`ListenerMix` on the AudioListener is the master stage (`AudioRig.EnsureListener` attaches it): an `AudioReverbFilter`
that fades in with `AudioMix.Tunnel01` and is off in the open, then the Core `OutputLimiter`. A peak follower turns the
mix down while it stays above 0.8 and a soft knee above the same level catches what is faster; below it nothing changes.
At the shipped gains (rendered offline from the Core recipes, master 0.8, 200 km/h, 90 % revs, first person) cruising
peaks at 0.88, one siren at the bike at 1.32 and two with rain at 1.58, which come out at 0.86, 0.93 and 0.94.

Unity plays 32 real voices and drops the rest by priority, so the bike's own sources have priority 0, sirens 40, beds 64,
effects 96 and traffic drones 160.

`UiAudio` clicks on activated buttons and toggles and blips when the highlight moves (UI channel). It lives outside the
scenes, ignores the listener pause and bypasses the listener's effects.

### Weather one-shots (`WeatherAudioModel`, `WeatherAudio`)

* **Thunder** (design §5.6): `WeatherAudio` subscribes to `WeatherSystem.LightningStruck(distance)`; the Core model
  queues the strike (up to 8) and reports it `distance / 343` seconds later with a gain (1 at ≤ 300 m → 0.25 at
  ≥ 4 km) and a low-pass cutoff (6 kHz → 500 Hz) that make a near strike a crack and a far one a roll, and a random
  pitch 0.8–1.15. The clip (`SynthClips.Thunder`, 4.5 s) is a broadband crack with two later reports over a brown
  noise rumble under 160 Hz that swells and decays. Two voices overlap. Inside a tunnel it is quieter and only the
  rumble is left.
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
| `…shiftDipGain`, `shiftCutS`, `quickshiftCutReduction`, `shiftRecoveryRate` | Depth, length, quickshifter share and recovery of the gear-change cut | 0.05, 0.05 s, 0.6, 35 /s |
| `…quickshiftPops`; `EngineAudio.clutchChirpGain` | Crack of a quickshifted upshift; chirp of a clutch shift | 1; 0.18 |
| `…popMinRpmFraction`, `popCountMin/Max`, `popGainMin/Max` | Overrun pops | 0.6, 1–4, 0.35–0.9 |
| `…stutterHz`, `stutterDepth` | Rev-limiter stutter | 24 Hz, 0.85 |
| `EngineAudio.environmentDuck` | Side-chain amount at full throttle and redline | 0.3 (−3 dB) |
| `BikeAudio.wind.fullGainSpeedMs` | Speed for full wind (cubic below) | 70 m/s |
| `BikeAudio.windGain`, `helmetResonanceGain` | Wind bed, helmet boom | 0.85, 0.5 |
| `…wind.firstPersonBoost`, `helmetCutoffHz`, `helmetResonance` | Helmet-cam loudness, muffling and boom | 2.2, 1800 Hz, 0.8 |
| `…wind.flutterStartMs`, `flutterHz`, `flutterDepth` | High-speed stereo flutter | 41.7 m/s, 11 Hz, 0.35 |
| `BikeAudio.tyres.squealSlipThreshold` / `squealSlipFull` | Normalised slip (1 = friction peak) where squeal starts / is loudest | 0.85 / 1.8 |
| `…tyres.frontRollShare`, `spinMaxGain`, `spinFullSpeedMs`; `BikeAudio.wheelSpinGain`, `touchdownChirpGain` | Wheelie: lost rolling noise, free front wheel, landing chirp | 0.4, 0.6, 50 m/s; 0.6, 0.5 |
| `…tyres.wetCrossfadeStart` | Wetness where squeal becomes hiss | 0.2 |
| `…tyres.bumpRateThreshold` / `bumpRateFull` | Suspension compression rate for a thud | 2.5 / 8 travel/s |
| `BikeAudio.rainGain`, `rainLevelExponent`, `rainFirstPersonBoost`, `rainTunnelFactor` | Rain bed level | 0.6, 0.5, 1.5, 0.1 |
| `WorldAudio.dronePoolSize`, `droneMinDistanceM`, `droneMaxDistanceM`, `droneDoppler` | Vehicle drones | 8, 4 m, 90 m, 1 |
| `WorldAudio.tuning.humRadiusM`, `humFullCount`, `humMaxGain` | Hum bed | 120 m, 12, 0.5 |
| `WorldAudio.humGain`, `droneGain` | Traffic levels | 0.6, 0.45 |
| `WorldAudio.whooshVoices`, `whooshCooldownS`, `whooshSweepS` | Overlapping passes, spacing between vehicles, stereo sweep | 4, 0.05 s, 0.2 s |
| `…tuning.passLateralM`, `passMinRelativeMs`, `passFullRelativeMs` | Pass-by whoosh window | 3 m, 8 m/s, 30 m/s |
| `WorldAudio.hornChance`, `hornCooldownS` | Honks on near misses | 0.35, 2.5 s |
| `PoliceAudio.tuning.distantStartThreat` / `distantFullThreat` / `distantMaxGain` | Distant siren | 0.4 / 0.8 / 0.35 |
| `…tuning.caughtGain`, `caughtRampS`, `pursuitGain` | Caught crescendo; siren of a pursuit car at the bike | 0.75, 1.8 s; 0.55 |
| `…tuning.yelpIntensity`, `yelpHysteresis` | Wail→yelp switch | 0.65, 0.08 |
| `…tuning.muffleStartThreat`, `muffleCutoffHz` | Global low-pass at high threat | 0.7, 1800 Hz |
| `PoliceAudio.sirenMinDistanceM` / `sirenMaxDistanceM` | Pursuit siren rolloff | 6 / 250 m |
| `CrashAudio.tuning.crashGainMin/Max`, `crashPitchHeavy/Light` | Crash impact scaling by severity | 0.45–1, 0.75–1.15 |
| `…tuning.impulseMinNs` / `impulseFullNs` | Relay impact threshold / full gain | 150 / 4000 N·s |
| `…tuning.scrapeMinSpeedMs` / `scrapeFullSpeedMs` / `scrapeMaxGain` | Slide scrape | 2 / 20 m/s, 0.8 |
| `…tuning.thudDeltaVMin` / `thudDeltaVFull`, `thudCooldownS` | Ragdoll thud sensitivity | 2.5 / 10 m/s, 0.06 s |
| `…tuning.impactHoldSteps`, `CrashAudio.contactMemoryS` | Wait for the crash event of the same hit; scrape across bounces | 2 steps, 0.08 s |
| `CrashAudio.crashSuppressS` | Relay suppression after the crash event | 0.3 s |
| `ListenerMix.limiterThreshold`, `limiterReleaseS` | Output limiter | 0.8, 0.25 s |
| `ListenerMix.tunnelWet`, `tunnelDry`, `tunnelDecayS` | Tunnel echo | 0.6, 0.85, 2.8 s |
| `UiAudio.clickGain`, `focusGain` | Menu sounds (created at runtime; defaults in the script) | 0.5, 0.22 |
| `AudioSettingsApplier.reapplyIntervalS`, `masterOnListener` | Live settings, where master is applied | 0.5 s, on |
| `ProceduralAudio.DefaultSampleRate` | Clip sample rate (set before `WarmAll`) | 44100 |

Asset swap: `ProceduralAudio.Override(AudioClipNames.X, clip)` before the components start (or any time; they
fetch their clips again when they are enabled) replaces a synthesised clip with an authored one of any length; loops must still loop
cleanly on their own. The engine layers are expected at `EngineSoundModel.Settings.ReferenceHz` fundamental.

## 3. Verification

* `Tools/CoreTests/test.sh --filter FullyQualifiedName~NoHesi.Tests.Audio` (EditMode): generators and filters (bounds,
  pass/stop bands, stability over 20 s of noise), every loop seamless and audible, every one-shot ending silent, engine
  pitch proportional to rpm and inside 0.08..3 for all four characters, gains bounded over 20 000 random steps, shift cut
  length with and without a quickshifter, clack and chirp, limiter stutter rate, pops on a closed throttle only (not on
  the gearbox or limiter cut), wind cubic, the filtered wind clip brightening with speed in both views, helmet resonance,
  squeal on the tyre model's slip scale, wet hiss crossfade, bumps independent of the frame rate, wheelie spin-down and
  touchdown chirp, siren tiers, hysteresis and caught crescendo, pass-by detection, closeness and the near-miss
  hand-over, impact thresholds, cooldowns and the crash hand-over, thud detection. `EngineSynthTests`: firing orders,
  periodicity, band-limited firing edge, parameters, block boundaries. `OutputLimiterTests`: transparent below the
  threshold, never reaching full scale, no distortion once settled. `WeatherAudioModelTests`: thunder and visor ticks.
* `Assets/Tests/PlayMode/Audio/AudioPlayTests.cs` (run inside Unity): clip cache, override and the refill after a device
  change; both engine paths; wind, helmet, squeal, bumps, wheelie, rain and tunnel (reverb on the listener) of the bike;
  crash impact in the order the game raises it, scrape by contact, ragdoll thuds; siren crescendo and the muffle on every
  other source; pursuit slots; near-miss whooshes on both sides; menu sounds while paused; settings applier; `AudioRig`;
  thunder delay and visor ticks.

## 4. Limitations

* Everything is synthesised: it reads as a stylised engine/wind/siren, not a recording. The recipes are the swap
  point; authored clips drop in by name.
* The real-time engine is one voice per bike layout (pulse train + airbox + intake noise); exhaust pops and gear
  clacks are still one-shots, and the wind stays a filtered loop rather than a second streaming generator. On the
  Low preset the pitched loops play, where very low pitches (< 0.15, twin idle) sound grainy.
* `OnAudioFilterRead` only runs with an audio device: on a host without one `EngineSynthFilter.RenderedFrames`
  stays 0 and the PlayMode tests assert the targets, not the rendered samples (those are covered in EditMode).
* No AudioMixer: a source created by another area is not muffled at high threat unless it calls `MuffledSource.Attach`.
* The tunnel echo is one reverb on the whole mix, sirens and distant traffic included.
* The free front wheel is as good as the WheelCollider's own spin-down (`wheelDampingRate`).
* Pass-by and horn directions use `panStereo`, not HRTF; vehicle drones use Unity's logarithmic rolloff.
* `WorldAudio` reads `TrafficManager.Active` and `FindNearest` (Traffic area); without it the hum, drones and
  horn are silent but near-miss whooshes still play from `RunEvents`.
* Pursuit sirens appear only if the Police area registers `ISirenSource` emitters in the registry; otherwise only
  the distant threat siren plays.
* First-person detection and the rider tuck come from the Camera area's `RiderCamera` (`ICameraViewSource`); with
  no rider camera in the scene the saved camera mode is used and the tuck is 0.
* `AudioRig.EnsureListener` uses `FindFirstObjectByType` once at bootstrap (one allocation, documented).
* PlayMode tests are compile-checked here and execute only inside Unity.
