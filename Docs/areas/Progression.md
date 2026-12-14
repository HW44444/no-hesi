# Progression area

Catalogs, economy, save system and shop service. Owner folders: `Assets/Scripts/Core/Progression`,
`Assets/Scripts/Runtime/Progression`, `Assets/Tests/EditMode/Progression`, `Assets/Tests/PlayMode/Progression`.
Design sources: `Docs/design.md` §7.9 (wheelie money), §9.5/§9.6 (lane split / near miss money), §12 (economy,
roster, upgrades, gear, save schema), §16 scenarios 14, 15 and the save/load half of 16.

## 1. Design

### Core (no UnityEngine)

| Class | Role |
|---|---|
| `BikeCatalog` | The six bikes of §12.3 as complete `BikeSpec`s (`vespo400`, `kestrel650`, `strada900`, `raiton1000r`, `corsav4s`, `hyperion1400r`). `Get(id)` / `All` return clones, so nothing can corrupt the roster. The numbers are self-consistent and tested: the normalised torque curve × peak torque peaks at the listed hp (±5 %), the drag-limited top speed solved from `0.5·ρ·CdA·v³ + Crr·m·g·v = P·η` (`EstimateTopSpeedMs`, ρ = 1.2, η = 0.9) is within 1 % of the listed figure, the top gear reaches that speed near the power peak, `atan(cgRearFraction·wheelbase / cgHeight)` equals the listed balance point (the rear fraction is derived from the balance angle in `Build`), and the Physics area's `LongitudinalSimulator` reproduces the top speeds and the 0–100 ladder. Curve shapes: the 400 twin and litre bikes peak high (power peak in the top third of the range), the hyperbike holds ≥ 85 % torque from 3 000 to 10 000 rpm. The Raiton is the reference litre bike and mirrors the stock `BikeSpec` the Physics tests use (plus a slightly taller power peak so 198 hp is honest). The Corsa has negative `liftCoefficient` (winglets). |
| `UpgradeCatalog` | Six tracks × three tiers (§12.4). `Price(bikePrice, cat, nextLevel)` = 8 / 15 / 25 % of the bike price, floored at a `MinimumBikeValue` of 6 000 so the free starter bike costs 480 / 900 / 1 500 per tier, rounded to tens. `Apply(spec, state)` clones and applies every category; the input is never touched. Effects (all multiplicative, all monotonic): **Engine** +6/12/18 % torque and power (+300 rpm at tier 3, `topSpeedKmh` rescaled by the cube root of the power gain); **ECU** fills torque-curve dips (50/75/100 % of the way to the neighbours' mean, never lowers a key), tier 2 sets `quickshifter = 1` and `shiftTimeS` ≤ 0.05, tier 3 adds +200 rpm limiter headroom and −15 % engine braking; **Suspension** +10/20/30 % spring, +15/30/45 % damper, +0/4/8 % travel, +5/10/15 % `leanRateDegPerS` (τ_lean −5/−10/−15 % — see the note on the lean model below); **Brakes** +10/20/30 % front and rear torque, ABS +0.08/+0.16/+0.25 (clamped at 1); **Tyres** dry grip ×1.032/1.064/1.104 (1.25 → 1.29/1.33/1.38), wet ×1.065/1.113/1.161 (0.62 → 0.66/0.69/0.72), stiffness +5/10/15 %, warm-up −10/20/35 %; **Handling** tier 1 steering damper (+15 % `leanDamping`), tier 2 lighter wheels (−8 % wheel mass, −2.5 kg), tier 3 race geometry (+35 % `leanRateDegPerS`, +10 % steer response, +10 % countersteer gain, +10 % self-righting, −5 kg). All gains live in `UpgradeCatalog.Settings` (`UpgradeCatalog.Current`). |
| `GearCatalog` / `GearItem` | 5 helmets, 5 jackets, 4 pants, 3 gloves, 3 boots, 3 full outfits with the §12.5 prices. Ids are `slot.name`; the five defaults are free. Each item has `colorHex`/`accentHex` (for the Crash area's rider materials), `protectionRating` 0..1, `dragBonus` (fractional CdA change, race kit −2 %, open-face +1.5 %), `visorAperture` (helmets; the retro lid lets in more rain, the carbon lid less) and, for outfits, the `pieceIds` they unlock. |
| `Economy` / `EconomySettings` | Every money formula of the design with its defaults in a settings object: `DistanceMoney` (100 · km · speedBonus, speedBonus = 1 + 0.5·clamp((avg − 120)/120)), `MilestoneMoney` (200/500/1 000/2 500 at 5/10/20/40 km, cumulative), `Reward(WheelieResult)` (distance·2·angleFactor·speedFactor + 50 per 5 s capped at 400; loop-out forfeits, landing quality ≤ 0.25 halves), `Reward(NearMissInfo, combo, duringWheelie)` (25·(1 + (rel − 40)/100)·proximity(1 at 0.6 m → 2 at 0.15 m)·combo, +40 during a wheelie), `Reward(LaneSplitInfo, combo)` (10 + 15·(1 − clearance/1.4), clearance = vehicle gap − 0.8 m bike width). `RunStats` + `ComboTracker` accumulate a run (`RecordWheelie/NearMiss/LaneSplit` advance the shared ×1.1-per-step combo, capped ×2, 2 s window); `LiveMoney(stats)` is the HUD figure; `BuildSummary(stats[, target])` fills a `RunSummary` with the breakdown (the §12.1 example yields 3 995); `ApplyRunToSave(save, summary)` credits the wallet and lifetime stats and sets `IsNewBestDistance`. Shop: `BuyBike` (owns and selects), `SelectBike`, `BuyUpgrade`, `NextUpgradePrice`, `BuyGear` (pieces equip immediately; outfits unlock and equip every piece), `EquipGear`, `IsOutfitEquipped`, each returning a `PurchaseResult` (`Success`, `InvalidId`, `AlreadyOwned`, `NotOwned`, `InsufficientFunds`, `MaxLevel`, `WrongSlot`) and never touching the save on failure. Gear effects: `GetProtection(save)` (helmet 40 %, jacket 25 %, pants 15 %, gloves and boots 10 % each — the Crash area multiplies severity by `1 − k·protection`), `GetDragMultiplier(save)` (1 + Σ dragBonus, ±15 %), `GetVisorAperture`, `ResolveSpec(stock, save)` / `ResolveSelectedSpec(save)` (upgrades + gear drag applied to a copy). `NewGame()` and `EnsureValid(save)` seed/repair a document (starter bike owned and selected, default outfit owned and equipped, dangling ids dropped, levels clamped). |
| `Json` (`JsonNode`, `JsonParser`, `JsonWriter`, `JsonParseException`) | Hand-written recursive-descent JSON (RFC 8259, depth ≤ 64, strict: no trailing commas, no NaN/∞) into a generic tree with tolerant typed accessors (`AsInt(def)`, `GetFloat(key, def)`, …) and a culture-invariant writer (floats in shortest round-trip form, longs exact). No reflection. |
| `SaveSerializer` | Explicit `SaveData` ↔ JSON mapping. Field order is stable, so re-serialising a loaded file is byte-identical. The reader ignores unknown members, keeps defaults for missing ones, accepts numeric strings, numbers or names for enums, and accepts the design document's spellings as aliases (`selectedBike`, `ownedBikes`, `ownedGear`, an `upgrades` object keyed by bike id with `tyres`, an `equippedGear` object keyed by slot, `units`, `qualityPreset`, `totalDistanceKm`, `topSpeedKmh`, …). `Deserialize` returns null for anything that is not a JSON object (never throws); `JsonParser.Parse` throws the typed `JsonParseException`. |
| `SaveMigrations` | `Upgrade(data)` steps `version` up one at a time (v0 → v1 back-fills `totalEarned` from the wallet) and ends with `Economy.EnsureValid`. Files from a newer build keep their version and are only repaired. |

### Runtime

* **`SaveSystem : MonoBehaviour, ISaveService`** (`DefaultExecutionOrder -450`, `SaveSystem.Instance`, `EnsureExists()`). Registers as `ISaveService` in `Awake`, `DontDestroyOnLoad` when `persistAcrossScenes`, duplicate instances destroy themselves. `Load()` reads `SavePath` (default `persistentDataPath/nohesi_save.json`; settable for tests): a missing file starts a new game (`LastLoadWasFresh`), an unreadable or corrupt file is moved to `.bak`, a new game is started, `LastLoadRecoveredFromCorruption` is set and a `RunEvents.Notification` toast is raised. `Save()` runs `EnsureValid`, writes `.tmp`, then `File.Replace` (previous file → `.bak`; copy/delete/move fallback), raises `RunEvents.MoneyChanged` and `Saved`; failures land in `LastError` and never throw. Subscribes to `RunEvents.RunEnded` in `OnEnable` and, with `autoSaveOnRunEnd`, calls `ApplyRunSummary` (credit + save) — the file is written before the summary screen (§2.5). Saves on quit and on pause. `ResetAll()` starts over and persists. `Economy` property (defaults to `Economy.Default`).
* **`ShopService`** (plain class, `new ShopService(save?, economy?)` — null resolves `GameServices.Save` or creates a `SaveSystem`). Pre-sized row lists rebuilt in place by `Refresh()`: `Bikes` (`BikeRow`: owned/selected/affordable flags, upgraded `Spec` for stat bars), `Upgrades` for `InspectedBikeId` (`UpgradeRow`: level, next tier name/description/price, affordable, maxed), `Gear` (`GearRow`: owned/equipped/affordable; `GetGearRows(slot, list)` per slot). Actions `BuyBike`, `SelectBike`, `BuyUpgrade(category)`, `BuyGear`, `EquipGear` call the Economy, save on success, refresh and raise `Changed`; `ActionCompleted(result, message)` fires on every attempt with player-facing text (`Describe`). `PreviewNextUpgrade(category)` / `CurrentInspectedSpec()` give before/after specs for delta display.
* **`BikeSpecAsset`** (`CreateAssetMenu "No Hesi/Bike Spec"`): holds a `BikeSpec`; `ToSpec()` clones out, `FromSpec()` clones in, `Create(spec)` builds one in memory.
* **`CatalogAsset`** (`"No Hesi/Catalog"`): list of `BikeSpecAsset`s; `CatalogAsset.Active` is what the bootstrap assigns, else `Resources/NoHesiCatalog`, else none. `Find(id)` clones; `PopulateFromCore()` / `CreateFromCore()` mirror the Core roster (the editor `AssetGenerator` can call these).
* **`CurrentBikeProvider`** (static): `GetSelectedSpec()` = catalog bike (asset catalog, else `BikeCatalog`, else starter) for `SaveData.selectedBikeId` with upgrades and gear drag applied; `GetStockSpec(id)`, `GetSpec(id, save)`, `CurrentSave()`, `GetProtection()`, `GetVisorAperture()`, `GetEquipped(slot)`. Never null, works without any save service (new-game defaults).

### Data flow

```
RunDirector (Police area): stats.Advance(dt, speed, lean) each step
  RunEvents.WheelieEnded  → economy.RecordWheelie(stats, result)       → HUD toast with the reward
  RunEvents.NearMiss      → economy.RecordNearMiss(stats, info, now)   (shared combo)
  RunEvents.LaneSplit     → economy.RecordLaneSplit(stats, info, now)
  HUD money               = economy.LiveMoney(stats)
  run ends                → summary = economy.BuildSummary(stats); RunEvents.RaiseRunEnded(summary)
SaveSystem.OnRunEnded     → economy.ApplyRunToSave(Data, summary); Save()   (before the summary screen)
Shop                      → new ShopService(); rows; actions → Economy → Save()
GameplayBootstrap         → CurrentBikeProvider.GetSelectedSpec() → MotorcycleBuilder
CrashSystem               → CurrentBikeProvider.GetProtection() scales severity
```

## 2. Tuning guide

### SaveSystem (Inspector)
| Field | Effect | Typical |
|---|---|---|
| `fileName` | File inside `persistentDataPath`. | `nohesi_save.json` |
| `backupSuffix` / `tempSuffix` | Names of the previous-file backup and the atomic temp file. | `.bak` / `.tmp` |
| `prettyJson` | Indented output (≈ 2× size, human-readable). | on |
| `loadOnAwake` | Load in `Awake`. Off when a bootstrap or test sets `SavePath` first. | on |
| `autoSaveOnRunEnd` | Credit and write on `RunEvents.RunEnded`. | on |
| `saveOnQuit` / `saveOnPause` | Extra write points. | on |
| `persistAcrossScenes` | `DontDestroyOnLoad` singleton. | on (off in tests) |
| `notifyOnRecovery` / `recoveryMessage` | Toast when a corrupt file was replaced. | on |

### EconomySettings (code, `new Economy(settings)`)
| Field | Effect | Default |
|---|---|---|
| `DistanceMoneyPerKm` | Base distance pay. | 100 |
| `SpeedBonusMax`, `SpeedBonusStartKmh`, `SpeedBonusRangeKmh` | Up to +50 % between 120 and 240 km/h average. | 0.5, 120, 120 |
| `MilestoneKm` / `MilestoneMoney` | Long-run bonuses (parallel arrays). | 5/10/20/40 km → 200/500/1 000/2 500 |
| `WheelieMoneyPerMeter`, `WheelieAngleFactorMax`, `WheelieAngleStartDeg` | Distance pay and the angle factor (1 at 15°, max at the balance point). | 2, 2, 15 |
| `WheelieSpeedFactorMax`, `WheelieSpeedStartKmh`, `WheelieSpeedRangeKmh` | Speed factor 1 → 1.5 between 60 and 200 km/h. | 1.5, 60, 140 |
| `WheelieDurationBlockS`, `WheelieDurationBonusPerBlock`, `WheelieDurationBonusMax` | Held-time bonus. | 5 s, 50, 400 |
| `WheelieSlamLandingQuality`, `WheelieSlamPayoutScale` | Landing quality at/below which the payout is scaled. | 0.25, 0.5 |
| `WheelieDefaultBalancePointDeg`, `WheelieAverageFromMaxFraction` | Fallbacks when the Wheelie area leaves the averaged fields at 0. | 47°, 0.75 |
| `NearMissBase`, `NearMissSpeedStartKmh`, `NearMissSpeedPerKmh` | 25 · (1 + (rel − 40)/100). | 25, 40, 0.01 |
| `NearMissOuterGapM`, `NearMissInnerGapM`, `NearMissProximityMax` | Proximity factor 1 → 2 from 0.6 m to 0.15 m. | 0.6, 0.15, 2 |
| `NearMissWheelieBonus` | Flat "no-hands" bonus. | 40 |
| `LaneSplitBase`, `LaneSplitTightBonus`, `LaneSplitMaxClearanceM`, `LaneSplitBikeWidthM` | 10 + 15·(1 − clearance/1.4); clearance = reported gap − bike width. Set the width to 0 if the Traffic area reports clearance directly. | 10, 15, 1.4, 0.8 |
| `ComboTracker.WindowS`, `StepGain`, `MaxMultiplier` (on `RunStats.Combo`) | Chain window and growth. | 2 s, 0.1, 2 |

### UpgradeCatalog.Settings (`UpgradeCatalog.Current`)
Per-tier arrays (index 0 = tier 1). `PriceFractions` 0.08/0.15/0.25, `MinimumBikeValue` 6 000, `EngineTorqueGain`, `EngineTier3RedlineRpm` 300, `EcuCurveSmoothing`, `EcuQuickshifterShiftTimeS` 0.05, `EcuTier3RedlineHeadroomRpm` 200, `EcuTier3EngineBrakingScale` 0.85, `Suspension{Spring,Damper,Travel,LeanRate}Gain`, `Brake{Torque,Abs}Gain`, `Tire{DryGrip,WetGrip,Stiffness}Gain`, `TireWarmupReduction`, `Handling{LeanRate,SteerResponse,Countersteer,Damping,SelfRighting}Gain`, `HandlingMassReductionKg`, `HandlingWheelMassReduction`. Keep every array non-decreasing so tiers stay monotonic (the tests check this on every bike).

**Note on τ_lean.** In the Physics area's `LeanModel` the 45° step response at 100 km/h is governed by the roll-rate cap (`leanRateDegPerS`); raising `leanResponse` (stiffness) or `leanDamping` makes it slightly *slower*, and raising `countersteerGain` lengthens the counter-lean phase. The "τ_lean −x %" effects of the Suspension and Handling tracks are therefore implemented on `leanRateDegPerS`, and Handling tier 3 needs +35 % to deliver the ≥ 10 % quicker response that design scenario 5 asks for (0.439 s → 0.385 s on the Raiton, measured at 1 ms steps).

### BikeCatalog
Edit a bike in `BikeCatalog.Build`. Keep `peakPowerHp` equal to the curve's peak (`CurvePeakPowerWatts`), keep `topSpeedKmh` equal to `EstimateTopSpeedMs` (adjust `dragCdA`), make the top gear hit that speed near the power peak (`GroundSpeedToRpm(vTop, 6)`), and set `balancePointDeg` — the rear fraction follows. `BikeCatalogTests` will tell you which rule you broke. Prices: 0 / 9 500 / 22 000 / 48 000 / 85 000 / 140 000 (design §12.3).

## 3. Tests

EditMode (dotnet, 151 tests): `BikeCatalogTests` (ids, prices, headline numbers, curve/power coherence, drag-limited top speed ±8 %, top gear at the power peak, rpm/ratio consistency, 1st-gear range, geometry balance point, plausibility ranges, class ladder, agreement with `LongitudinalSimulator`), `UpgradeCatalogTests` (immutability, clamping, every design percentage, ECU dip filling, tyre targets from the design's reference values, handling response −10 %, monotonicity on every bike and category, field isolation, full build faster in the simulator, prices incl. the starter floor), `GearCatalogTests` (slot counts, unique prefixed ids, defaults free, design prices, outfits cover every slot once, protection/drag ordering), `EconomyTests` (every formula with the design's concrete numbers: speed bonus table, $1 364 distance, milestones, the $676 wheelie, duration bonus table, loop-out/slam, near-miss and lane-split tables, combo, the $3 995 summary, run credit and personal bests, new game, repair, every purchase path incl. insufficient funds / already owned / invalid id / max level / not owned / wrong slot, protection weights), `JsonTests` (all kinds, escapes, 22 malformed inputs → typed exception, depth limit, exact longs, float round trip, culture invariance, 2 000 random trees), `SaveSerializerTests` (scenario 15: full round trip byte-identical, 1 500 random saves, corrupt → null without throwing, truncation at every 37th character, unknown/missing/wrong-typed fields, v0 upgrade, migration idempotence, the design-document sample, enum aliases, German culture).

PlayMode (Unity only, `Assets/Tests/PlayMode/Progression`): `SaveSystemPlayModeTests` — save → destroy → fresh `SaveSystem` loads and serialises identically (plus `.bak` on the next save), corrupt file backed up and replaced, `RunEvents.RunEnded` credits and writes the file, `ShopService` persists purchases and `CurrentBikeProvider` follows the selection. Each test uses a unique file under `Application.temporaryCachePath` and cleans up.

## 4. Limitations

* The ECU tier-3 "launch control / traction control toggle" of §12.4 has no `BikeSpec` field to land on; the tier instead adds limiter headroom and softer engine braking. A TC slip target would belong to the Physics area's `EngineModel`/`TireModel`.
* `WheelieResult` gained `AverageAngleDeg`, `AverageSpeedMs` and `BalancePointDeg` (append-only). Until the Wheelie area fills them the payout falls back to 0.75 × max angle, a 47° balance point and no speed bonus, so wheelie money is slightly conservative, never absent.
* `LaneSplitInfo.GapM` is treated as the gap between the two vehicles and 0.8 m of bike width is subtracted. If the Traffic area reports the clearance itself, set `EconomySettings.LaneSplitBikeWidthM = 0`.
* Rewards are computed by the Economy from the event structs; the `Reward` fields the structs carry are not read (the Traffic/Wheelie areas may fill them for their own toasts via `Economy.Reward`).
* The save file is plain JSON with no checksum or encryption; editing it is trivial. Corruption is detected only as malformed JSON — a valid file with wrong values is repaired by `EnsureValid` (ids dropped, levels clamped, money floored at 0) but not rejected.
* `File.Replace` is atomic on Windows and POSIX; the copy/delete/move fallback used where it is unsupported has a short non-atomic window.
* The JSON parser is strict: comments, trailing commas, single quotes and NaN are rejected (and therefore treated as corruption).
* No `CatalogAsset` is shipped in `Resources`; the Scenes area's `AssetGenerator` can create one with `CatalogAsset.CreateFromCore()`. Without it the Core catalog is used, which is the same data.
