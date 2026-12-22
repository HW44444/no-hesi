using System;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>Inspector mirror of EngineSoundModel.Settings (every field tooltipped). Converted once in Awake.</summary>
    [Serializable]
    public sealed class EngineSoundTuning
    {
        static readonly EngineSoundModel.Settings D = EngineSoundModel.Settings.Default;

        [Tooltip("Pick firings-per-rev and tonal balance from the bike's manufacturerStyle (twin/triple/V4/inline four). Off = use the fields below as-is.")] public bool characterFromSpec = true;
        [Tooltip("Combustion events per crank revolution (4-stroke inline four = 2, twin = 1, triple = 1.5).")] public float firingsPerRev = D.FiringsPerRev;
        [Header("Layer balance (gain at idle → redline)")]
        [Tooltip("Low saw layer gain at idle.")] public float lowGainIdle = D.LowGainIdle;
        [Tooltip("Low saw layer gain at redline.")] public float lowGainRedline = D.LowGainRedline;
        [Tooltip("Mid harmonic layer gain at idle.")] public float midGainIdle = D.MidGainIdle;
        [Tooltip("Mid harmonic layer gain at redline.")] public float midGainRedline = D.MidGainRedline;
        [Tooltip("Sub-octave rumble gain at idle.")] public float rumbleGainIdle = D.RumbleGainIdle;
        [Tooltip("Sub-octave rumble gain at redline.")] public float rumbleGainRedline = D.RumbleGainRedline;
        [Tooltip("Extra mid gain added at full throttle × rpm fraction (brightness).")] public float throttleBrightness = D.ThrottleBrightness;
        [Tooltip("Overall level at closed throttle relative to full throttle.")] public float closedThrottleLevel = D.ClosedThrottleLevel;
        [Tooltip("Intake noise gain at full throttle and redline.")] public float intakeGainMax = D.IntakeGainMax;
        [Tooltip("Intake noise pitch = 1 + spread × rpm fraction.")] public float intakePitchSpread = D.IntakePitchSpread;
        [Tooltip("Pitch multiplier on every layer (1 = physical firing frequency).")] public float pitchScale = D.PitchScale;
        [Header("Filter")]
        [Tooltip("Engine low-pass cutoff at closed throttle and idle (Hz).")] public float lowpassClosedHz = D.LowpassClosedHz;
        [Tooltip("Engine low-pass cutoff at full throttle and redline (Hz).")] public float lowpassOpenHz = D.LowpassOpenHz;
        [Header("Shifts, pops, limiter")]
        [Tooltip("Gain multiplier during the ignition cut of a gear change (design: silence).")] public float shiftDipGain = D.ShiftDipGain;
        [Tooltip("Length of that cut without a quickshifter (s; design: 0.05).")] public float shiftCutS = D.ShiftCutS;
        [Tooltip("Fraction of the cut a full quickshifter saves (0..1).")] [Range(0f, 1f)] public float quickshiftCutReduction = D.QuickshiftCutReduction;
        [Tooltip("Exhaust pops of a quickshifted full-throttle upshift at high rpm (0 = none).")] [Range(0, 3)] public int quickshiftPops = D.QuickshiftPops;
        [Tooltip("How quickly the gain recovers after the cut (1/s).")] public float shiftRecoveryRate = D.ShiftRecoveryRate;
        [Tooltip("Throttle must have been above this…")] public float popThrottleFrom = D.PopThrottleFrom;
        [Tooltip("…and fall below this…")] public float popThrottleTo = D.PopThrottleTo;
        [Tooltip("…within this many seconds to arm exhaust pops.")] public float popWindowS = D.PopWindowS;
        [Tooltip("Rpm fraction of the redline above which a throttle close pops (design: 0.6).")] public float popMinRpmFraction = D.PopMinRpmFraction;
        [Tooltip("Fewest pops per throttle close.")] public int popCountMin = D.PopCountMin;
        [Tooltip("Most pops per throttle close.")] public int popCountMax = D.PopCountMax;
        [Tooltip("Quietest pop (0..1).")] public float popGainMin = D.PopGainMin;
        [Tooltip("Loudest pop (0..1).")] public float popGainMax = D.PopGainMax;
        [Tooltip("Rev-limiter stutter rate (Hz).")] public float stutterHz = D.StutterHz;
        [Tooltip("Fraction of gain removed on the off half of each stutter cycle at full limiter cut.")] public float stutterDepth = D.StutterDepth;
        [Tooltip("Exponential smoothing of layer gains (1/s).")] public float gainSmoothing = D.GainSmoothing;

        public EngineSoundModel.Settings ToSettings(EngineCharacter character)
        {
            var s = characterFromSpec ? EngineSoundModel.Settings.For(character) : EngineSoundModel.Settings.Default;
            if (!characterFromSpec)
            {
                s.FiringsPerRev = firingsPerRev;
                s.LowGainIdle = lowGainIdle; s.LowGainRedline = lowGainRedline;
                s.MidGainIdle = midGainIdle; s.MidGainRedline = midGainRedline;
                s.RumbleGainIdle = rumbleGainIdle; s.RumbleGainRedline = rumbleGainRedline;
                s.ThrottleBrightness = throttleBrightness;
                s.LowpassOpenHz = lowpassOpenHz;
            }
            s.ClosedThrottleLevel = closedThrottleLevel;
            s.IntakeGainMax = intakeGainMax; s.IntakePitchSpread = intakePitchSpread; s.PitchScale = pitchScale;
            s.LowpassClosedHz = lowpassClosedHz;
            s.ShiftDipGain = shiftDipGain; s.ShiftRecoveryRate = shiftRecoveryRate;
            s.ShiftCutS = shiftCutS; s.QuickshiftCutReduction = quickshiftCutReduction; s.QuickshiftPops = quickshiftPops;
            s.PopThrottleFrom = popThrottleFrom; s.PopThrottleTo = popThrottleTo; s.PopWindowS = popWindowS; s.PopMinRpmFraction = popMinRpmFraction;
            s.PopCountMin = popCountMin; s.PopCountMax = popCountMax; s.PopGainMin = popGainMin; s.PopGainMax = popGainMax;
            s.StutterHz = stutterHz; s.StutterDepth = stutterDepth; s.GainSmoothing = gainSmoothing;
            return s;
        }
    }

    /// <summary>Inspector mirror of WindModel.Settings.</summary>
    [Serializable]
    public sealed class WindTuning
    {
        static readonly WindModel.Settings D = WindModel.Settings.Default;
        [Tooltip("Speed (m/s) at which wind reaches full gain in third person; the gain is cubic below it.")] public float fullGainSpeedMs = D.FullGainSpeedMs;
        [Tooltip("Gain multiplier in first person (helmet cam).")] public float firstPersonBoost = D.FirstPersonBoost;
        [Tooltip("Wind low-pass cutoff at rest (Hz).")] public float cutoffMinHz = D.CutoffMinHz;
        [Tooltip("Wind low-pass cutoff at full-gain speed (Hz).")] public float cutoffMaxHz = D.CutoffMaxHz;
        [Tooltip("Helmet muffling: wind low-pass cutoff at full-gain speed in first person (Hz).")] public float helmetCutoffHz = D.HelmetCutoffHz;
        [Tooltip("Helmet resonance: level of the 180 Hz boom relative to the wind, in first person only.")] [Range(0f, 1.5f)] public float helmetResonance = D.HelmetResonance;
        [Tooltip("Speed (m/s) above which the stereo flutter starts (design: 150 km/h).")] public float flutterStartMs = D.FlutterStartMs;
        [Tooltip("Speed (m/s) at which the flutter is fully developed.")] public float flutterFullMs = D.FlutterFullMs;
        [Tooltip("Flutter rate (Hz).")] public float flutterHz = D.FlutterHz;
        [Tooltip("Flutter stereo pan depth (0..1).")] public float flutterDepth = D.FlutterDepth;
        [Tooltip("Wind loop pitch at rest.")] public float pitchMin = D.PitchMin;
        [Tooltip("Wind loop pitch at full-gain speed.")] public float pitchMax = D.PitchMax;
        [Tooltip("Gain removed when the rider is fully tucked (0..1).")] public float tuckReduction = D.TuckReduction;
        [Tooltip("Smoothing rate of gain and cutoff (1/s).")] public float smoothing = D.Smoothing;

        public WindModel.Settings ToSettings() => new WindModel.Settings
        {
            FullGainSpeedMs = fullGainSpeedMs, FirstPersonBoost = firstPersonBoost,
            CutoffMinHz = cutoffMinHz, CutoffMaxHz = cutoffMaxHz, HelmetCutoffHz = helmetCutoffHz, HelmetResonance = helmetResonance,
            FlutterStartMs = flutterStartMs, FlutterFullMs = flutterFullMs, FlutterHz = flutterHz, FlutterDepth = flutterDepth,
            PitchMin = pitchMin, PitchMax = pitchMax, TuckReduction = tuckReduction, Smoothing = smoothing,
        };
    }

    /// <summary>Inspector mirror of TyreSoundModel.Settings.</summary>
    [Serializable]
    public sealed class TyreSoundTuning
    {
        static readonly TyreSoundModel.Settings D = TyreSoundModel.Settings.Default;
        [Tooltip("Speed (m/s) at which the rolling noise reaches full gain.")] public float rollFullSpeedMs = D.RollFullSpeedMs;
        [Tooltip("Rolling gain exponent on normalised speed (1 linear, 2 quadratic).")] public float rollExponent = D.RollExponent;
        [Tooltip("Rolling loop pitch at rest.")] public float rollPitchMin = D.RollPitchMin;
        [Tooltip("Rolling loop pitch at full speed.")] public float rollPitchMax = D.RollPitchMax;
        [Tooltip("Extra rolling gain at full road wetness (spray).")] public float wetRollBoost = D.WetRollBoost;
        [Tooltip("Share of the rolling noise made by the front wheel; it drops out in a wheelie.")] [Range(0f, 1f)] public float frontRollShare = D.FrontRollShare;
        [Tooltip("Normalised slip below which there is no squeal: 1 = the tyre's friction peak (about 20 % real slip, the design's threshold); 0.85 is 98 % of the grip, a last warning.")] public float squealSlipThreshold = D.SquealSlipThreshold;
        [Tooltip("Normalised slip (1 = friction peak) at which the squeal reaches full gain at nominal load: the tyre slides.")] public float squealSlipFull = D.SquealSlipFull;
        [Tooltip("Nominal single-wheel load (N); squeal scales with load / nominal.")] public float nominalLoadN = D.NominalLoadN;
        [Tooltip("Minimum ground speed for a squeal (m/s).")] public float squealMinSpeedMs = D.SquealMinSpeedMs;
        [Tooltip("Squeal pitch at the slip threshold.")] public float squealPitchMin = D.SquealPitchMin;
        [Tooltip("Squeal pitch at full slip.")] public float squealPitchMax = D.SquealPitchMax;
        [Tooltip("Wetness above which the squeal crossfades to hiss (all hiss at 1).")] public float wetCrossfadeStart = D.WetCrossfadeStart;
        [Tooltip("Gain smoothing when rising (1/s).")] public float attackRate = D.AttackRate;
        [Tooltip("Gain smoothing when falling (1/s).")] public float releaseRate = D.ReleaseRate;
        [Tooltip("Suspension compression rate (travel fraction / s) that triggers a bump thud.")] public float bumpRateThreshold = D.BumpRateThreshold;
        [Tooltip("Compression rate at which the bump is at full gain.")] public float bumpRateFull = D.BumpRateFull;
        [Tooltip("Minimum seconds between bumps on one wheel.")] public float bumpCooldownS = D.BumpCooldownS;
        [Header("Front wheel in the air")]
        [Tooltip("Gain of the free front wheel's whirr at spinFullSpeedMs.")] [Range(0f, 1f)] public float spinMaxGain = D.SpinMaxGain;
        [Tooltip("Rim speed (m/s) at which the whirr is loudest and highest.")] public float spinFullSpeedMs = D.SpinFullSpeedMs;
        [Tooltip("Whirr pitch as the wheel comes to rest.")] public float spinPitchMin = D.SpinPitchMin;
        [Tooltip("Whirr pitch at spinFullSpeedMs.")] public float spinPitchMax = D.SpinPitchMax;
        [Tooltip("Seconds off the ground before the wheel counts as airborne.")] public float airborneMinS = D.AirborneMinS;
        [Tooltip("Touchdown chirp: difference between road and wheel speed (m/s) from which it is heard.")] public float chirpMinMismatchMs = D.ChirpMinMismatchMs;
        [Tooltip("Speed difference (m/s) at which the chirp is loudest.")] public float chirpFullMismatchMs = D.ChirpFullMismatchMs;

        public TyreSoundModel.Settings ToSettings() => new TyreSoundModel.Settings
        {
            RollFullSpeedMs = rollFullSpeedMs, RollExponent = rollExponent, RollPitchMin = rollPitchMin, RollPitchMax = rollPitchMax, WetRollBoost = wetRollBoost, FrontRollShare = frontRollShare,
            SquealSlipThreshold = squealSlipThreshold, SquealSlipFull = squealSlipFull, NominalLoadN = nominalLoadN, SquealMinSpeedMs = squealMinSpeedMs,
            SquealPitchMin = squealPitchMin, SquealPitchMax = squealPitchMax, WetCrossfadeStart = wetCrossfadeStart,
            AttackRate = attackRate, ReleaseRate = releaseRate, BumpRateThreshold = bumpRateThreshold, BumpRateFull = bumpRateFull, BumpCooldownS = bumpCooldownS,
            SpinMaxGain = spinMaxGain, SpinFullSpeedMs = spinFullSpeedMs, SpinPitchMin = spinPitchMin, SpinPitchMax = spinPitchMax,
            AirborneMinS = airborneMinS, ChirpMinMismatchMs = chirpMinMismatchMs, ChirpFullMismatchMs = chirpFullMismatchMs,
        };
    }

    /// <summary>Inspector mirror of SirenModel.Settings.</summary>
    [Serializable]
    public sealed class SirenTuning
    {
        static readonly SirenModel.Settings D = SirenModel.Settings.Default;
        [Tooltip("Threat at which the distant siren starts (design §10.4: 0.4).")] public float distantStartThreat = D.DistantStartThreat;
        [Tooltip("Threat at which the distant siren is at full gain.")] public float distantFullThreat = D.DistantFullThreat;
        [Tooltip("Distant siren maximum gain.")] public float distantMaxGain = D.DistantMaxGain;
        [Tooltip("Gain the siren swells to while the threat meter is full and the rider is being caught (design §2.4: siren crescendo).")] public float caughtGain = D.CaughtGain;
        [Tooltip("Seconds that crescendo takes; keep it inside the RunDirector's caughtDelayS (2 s).")] public float caughtRampS = D.CaughtRampS;
        [Tooltip("Pursuit vehicle siren gain before 3D attenuation.")] public float pursuitGain = D.PursuitGain;
        [Tooltip("Emitter intensity above which wail becomes yelp.")] public float yelpIntensity = D.YelpIntensity;
        [Tooltip("Hysteresis on the yelp switch.")] public float yelpHysteresis = D.YelpHysteresis;
        [Tooltip("Threat above which everything but sirens is low-passed (design: 0.7).")] public float muffleStartThreat = D.MuffleStartThreat;
        [Tooltip("Threat at which the muffle is strongest.")] public float muffleFullThreat = D.MuffleFullThreat;
        [Tooltip("Global low-pass cutoff at full muffle (Hz).")] public float muffleCutoffHz = D.MuffleCutoffHz;
        [Tooltip("Smoothing rate of siren gains (1/s).")] public float smoothing = D.Smoothing;
        [Tooltip("Distant siren pitch wobble amount (fraction).")] public float distantPitchWobble = D.DistantPitchWobble;
        [Tooltip("Distant siren pitch wobble rate (Hz).")] public float distantWobbleHz = D.DistantWobbleHz;

        public SirenModel.Settings ToSettings() => new SirenModel.Settings
        {
            DistantStartThreat = distantStartThreat, DistantFullThreat = distantFullThreat, DistantMaxGain = distantMaxGain, CaughtGain = caughtGain, CaughtRampS = caughtRampS, PursuitGain = pursuitGain,
            YelpIntensity = yelpIntensity, YelpHysteresis = yelpHysteresis, MuffleStartThreat = muffleStartThreat, MuffleFullThreat = muffleFullThreat,
            MuffleCutoffHz = muffleCutoffHz, Smoothing = smoothing, DistantPitchWobble = distantPitchWobble, DistantWobbleHz = distantWobbleHz,
        };
    }

    /// <summary>Inspector mirror of TrafficAudioModel.Settings.</summary>
    [Serializable]
    public sealed class TrafficAudioTuning
    {
        static readonly TrafficAudioModel.Settings D = TrafficAudioModel.Settings.Default;
        [Tooltip("Radius (m) within which vehicles count towards the hum bed.")] public float humRadiusM = D.HumRadiusM;
        [Tooltip("Vehicles inside the radius that give full hum gain.")] public int humFullCount = D.HumFullCount;
        [Tooltip("Hum bed maximum gain.")] public float humMaxGain = D.HumMaxGain;
        [Tooltip("Mean nearby vehicle speed (m/s) at which the hum pitch is highest.")] public float humFullSpeedMs = D.HumFullSpeedMs;
        [Tooltip("Hum pitch when traffic is slow.")] public float humPitchMin = D.HumPitchMin;
        [Tooltip("Hum pitch when traffic is fast.")] public float humPitchMax = D.HumPitchMax;
        [Tooltip("Drone pitch for a stationary vehicle (before the class multiplier).")] public float dronePitchMin = D.DronePitchMin;
        [Tooltip("Drone pitch at droneFullSpeedMs.")] public float dronePitchMax = D.DronePitchMax;
        [Tooltip("Vehicle speed (m/s) at which the drone pitch is highest.")] public float droneFullSpeedMs = D.DroneFullSpeedMs;
        [Tooltip("Drone pitch multiplier for motorcycles.")] public float bikePitch = D.BikePitch;
        [Tooltip("Drone pitch multiplier for cars.")] public float carPitch = D.CarPitch;
        [Tooltip("Drone pitch multiplier for trucks.")] public float truckPitch = D.TruckPitch;
        [Tooltip("Drone gain for motorcycles.")] public float bikeGain = D.BikeGain;
        [Tooltip("Drone gain for cars.")] public float carGain = D.CarGain;
        [Tooltip("Drone gain for trucks.")] public float truckGain = D.TruckGain;
        [Tooltip("Pass-by whoosh: lateral window around the bike (m).")] public float passLateralM = D.PassLateralM;
        [Tooltip("Pass-by whoosh: minimum relative speed (m/s).")] public float passMinRelativeMs = D.PassMinRelativeMs;
        [Tooltip("Pass-by whoosh: relative speed at full gain (m/s).")] public float passFullRelativeMs = D.PassFullRelativeMs;
        [Tooltip("Pass-by whoosh: centre-to-centre lateral distance (m) at and below which it is at full gain.")] public float passNearLateralM = D.PassNearLateralM;
        [Tooltip("Pass-by whoosh: gain left at the edge of the lateral window (0..1).")] [Range(0f, 1f)] public float passEdgeGain = D.PassEdgeGain;
        [Tooltip("Seconds before the same vehicle can whoosh again.")] public float passCooldownS = D.PassCooldownS;
        [Tooltip("Hum smoothing (1/s).")] public float smoothing = D.Smoothing;

        public TrafficAudioModel.Settings ToSettings() => new TrafficAudioModel.Settings
        {
            HumRadiusM = humRadiusM, HumFullCount = humFullCount, HumMaxGain = humMaxGain, HumFullSpeedMs = humFullSpeedMs, HumPitchMin = humPitchMin, HumPitchMax = humPitchMax,
            DronePitchMin = dronePitchMin, DronePitchMax = dronePitchMax, DroneFullSpeedMs = droneFullSpeedMs,
            BikePitch = bikePitch, CarPitch = carPitch, TruckPitch = truckPitch, BikeGain = bikeGain, CarGain = carGain, TruckGain = truckGain,
            PassLateralM = passLateralM, PassMinRelativeMs = passMinRelativeMs, PassFullRelativeMs = passFullRelativeMs, PassNearLateralM = passNearLateralM, PassEdgeGain = passEdgeGain, PassCooldownS = passCooldownS, Smoothing = smoothing,
        };
    }

    /// <summary>Inspector mirror of ImpactAudioModel.Settings.</summary>
    [Serializable]
    public sealed class ImpactAudioTuning
    {
        static readonly ImpactAudioModel.Settings D = ImpactAudioModel.Settings.Default;
        [Tooltip("Crash impact gain at severity 0.")] public float crashGainMin = D.CrashGainMin;
        [Tooltip("Crash impact gain at severity 1.")] public float crashGainMax = D.CrashGainMax;
        [Tooltip("Impact pitch for the heaviest hit.")] public float crashPitchHeavy = D.CrashPitchHeavy;
        [Tooltip("Impact pitch for the lightest hit.")] public float crashPitchLight = D.CrashPitchLight;
        [Tooltip("Collision impulse (N·s) below which secondary impacts are silent.")] public float impulseMinNs = D.ImpulseMinNs;
        [Tooltip("Collision impulse (N·s) at which secondary impacts are at full gain.")] public float impulseFullNs = D.ImpulseFullNs;
        [Tooltip("Minimum seconds between secondary impact sounds.")] public float impactCooldownS = D.ImpactCooldownS;
        [Tooltip("Physics steps a collision waits before it sounds: the crash event of the same hit follows one step later and replaces it. At least 2.")] [Range(2, 10)] public int impactHoldSteps = D.ImpactHoldSteps;
        [Tooltip("Slide speed (m/s) below which the scrape is silent (design: 2).")] public float scrapeMinSpeedMs = D.ScrapeMinSpeedMs;
        [Tooltip("Slide speed (m/s) at which the scrape is at full gain.")] public float scrapeFullSpeedMs = D.ScrapeFullSpeedMs;
        [Tooltip("Scrape loop maximum gain.")] public float scrapeMaxGain = D.ScrapeMaxGain;
        [Tooltip("Scrape pitch at the minimum slide speed.")] public float scrapePitchMin = D.ScrapePitchMin;
        [Tooltip("Scrape pitch at full slide speed.")] public float scrapePitchMax = D.ScrapePitchMax;
        [Tooltip("Ragdoll body velocity change in one physics step (m/s) that triggers a thud.")] public float thudDeltaVMin = D.ThudDeltaVMin;
        [Tooltip("Velocity change at which the thud is at full gain (m/s).")] public float thudDeltaVFull = D.ThudDeltaVFull;
        [Tooltip("Minimum seconds between thuds from one body.")] public float thudCooldownS = D.ThudCooldownS;
        [Tooltip("Minimum seconds between thuds from any body.")] public float thudGlobalCooldownS = D.ThudGlobalCooldownS;
        [Tooltip("Scrape gain smoothing (1/s).")] public float smoothing = D.Smoothing;

        public ImpactAudioModel.Settings ToSettings() => new ImpactAudioModel.Settings
        {
            CrashGainMin = crashGainMin, CrashGainMax = crashGainMax, CrashPitchHeavy = crashPitchHeavy, CrashPitchLight = crashPitchLight,
            ImpulseMinNs = impulseMinNs, ImpulseFullNs = impulseFullNs, ImpactCooldownS = impactCooldownS, ImpactHoldSteps = impactHoldSteps,
            ScrapeMinSpeedMs = scrapeMinSpeedMs, ScrapeFullSpeedMs = scrapeFullSpeedMs, ScrapeMaxGain = scrapeMaxGain, ScrapePitchMin = scrapePitchMin, ScrapePitchMax = scrapePitchMax,
            ThudDeltaVMin = thudDeltaVMin, ThudDeltaVFull = thudDeltaVFull, ThudCooldownS = thudCooldownS, ThudGlobalCooldownS = thudGlobalCooldownS, Smoothing = smoothing,
        };
    }
}
