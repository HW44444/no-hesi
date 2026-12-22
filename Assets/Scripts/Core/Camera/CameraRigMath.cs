namespace NoHesi.Core
{
    /// <summary>
    /// Stateless camera maths shared by the chase, first-person, crash and minimap rigs:
    /// speed → FOV, lean → roll fractions, speed → motion blur / shake amplitude, headings and
    /// mode-blend weights. The stateful rigs (ChaseCameraModel, FirstPersonCameraModel,
    /// CrashCameraModel) build on these; the Runtime RiderCamera applies the results.
    /// Sign conventions follow MotorcycleTelemetry: lean + = right, pitch + = nose up.
    /// </summary>
    public static class CameraRigMath
    {
        // ------------------------------------------------------------------ field of view

        /// <summary>FOV widening with speed: 'fovMin' at rest, 'fovMax' at and above 'speedMax' m/s, smooth-stepped in between.</summary>
        public static float FovBySpeed(float speedMs, float fovMin, float fovMax, float speedMax)
        {
            if (speedMax <= 0f) return fovMax;
            float t = MathUtil.SmoothStep(MathUtil.Abs(speedMs) / speedMax);
            return MathUtil.Lerp(fovMin, fovMax, t);
        }

        /// <summary>Chase camera FOV: 65° at rest widening to 78° at 70 m/s (design §4.2).</summary>
        public static float ChaseFov(float speedMs) => FovBySpeed(speedMs, 65f, 78f, 70f);

        /// <summary>Helmet camera FOV: 75° at rest widening to 88° at 300 km/h (design §4.1).</summary>
        public static float FirstPersonFov(float speedMs) => FovBySpeed(speedMs, 75f, 88f, 83.3f);

        // ------------------------------------------------------------------ roll fractions

        /// <summary>Chase camera roll: a fraction of the bike lean (70 % by default, design §4.2). Same sign as the lean.</summary>
        public static float ChaseRollDeg(float leanDeg, float leanFollow) => leanDeg * leanFollow;

        /// <summary>
        /// Helmet roll: the head follows 'leanFollow' (100 %) of the bike lean minus the 'counterLean'
        /// the rider applies (60 %, design §4.1), so a 55° lean shows a 22° horizon tilt.
        /// </summary>
        public static float HelmetRollDeg(float leanDeg, float leanFollow, float counterLean) => leanDeg * (leanFollow - counterLean);

        /// <summary>Head roll relative to the bike frame (what the Runtime adds on top of the bike rotation).</summary>
        public static float HelmetRollRelativeToBikeDeg(float leanDeg, float leanFollow, float counterLean) =>
            HelmetRollDeg(leanDeg, leanFollow, counterLean) - leanDeg;

        // ------------------------------------------------------------------ speed effects

        /// <summary>
        /// Motion blur intensity 0..1: zero below 'startMs', 'maxIntensity' at 'fullMs' (design: 0 at 60 km/h → 0.6 at 300 km/h),
        /// scaled by 'modeScale' (first person 1, chase lower) and forced to 0 when disabled or during the crash view.
        /// </summary>
        public static float MotionBlurIntensity(float speedMs, float startMs, float fullMs, float maxIntensity, float modeScale, bool enabled, bool crashView)
        {
            if (!enabled || crashView) return 0f;
            float t = MathUtil.InverseLerp(startMs, fullMs, MathUtil.Abs(speedMs));
            return MathUtil.Clamp01(MathUtil.Lerp(0f, maxIntensity, t) * modeScale);
        }

        /// <summary>High-speed shake amplitude (metres): 0 below 'startMs', 'maxAmplitude' at and above 'fullMs', smooth-stepped.</summary>
        public static float ShakeAmplitude(float speedMs, float startMs, float fullMs, float maxAmplitude)
        {
            float t = MathUtil.SmoothStep(MathUtil.InverseLerp(startMs, fullMs, MathUtil.Abs(speedMs)));
            return MathUtil.Max(0f, maxAmplitude) * t;
        }

        /// <summary>
        /// Deterministic bounded shake sample in [−1, 1]: two incommensurate sines per axis (phase-shifted per axis)
        /// so the motion never repeats visibly and stays strictly within the amplitude.
        /// </summary>
        public static float ShakeNoise(float time, float hz, float phase)
        {
            float w = time * hz * MathUtil.TwoPi;
            return 0.62f * MathUtil.Sin(w + phase) + 0.38f * MathUtil.Sin(w * 1.731f + phase * 2.3f + 1.1f);
        }

        /// <summary>
        /// How far the rider is tucked out of the wind, 0..1 (the Audio area's wind mix reads it): fully with the
        /// weight forward over the tank, fully in the automatic high-speed tuck (which the mounted rider pose only
        /// takes with the weight neutral or forward), and 'backFraction' when sitting low and back.
        /// </summary>
        public static float RiderTuck01(float riderWeight, float speedMs, float autoTuckStartMs, float autoTuckFullMs, float backFraction)
        {
            float w = MathUtil.Clamp(riderWeight, -1f, 1f);
            if (w < 0f) return MathUtil.Clamp01(-w * MathUtil.Clamp01(backFraction));
            float auto = autoTuckFullMs > autoTuckStartMs ? MathUtil.InverseLerp(autoTuckStartMs, autoTuckFullMs, MathUtil.Abs(speedMs)) : 0f;
            return MathUtil.Clamp01(MathUtil.Max(w, auto));
        }

        /// <summary>Helmet-aperture narrowing (0..1) above 'startMs' (design: 8 % above 200 km/h).</summary>
        public static float TunnelVision(float speedMs, float startMs, float fullMs) =>
            MathUtil.SmoothStep(MathUtil.InverseLerp(startMs, fullMs, MathUtil.Abs(speedMs)));

        // ------------------------------------------------------------------ mode blending

        /// <summary>Smooth-stepped blend weight 0..1 for a switch that started 'elapsed' seconds ago and lasts 'blendS'.</summary>
        public static float BlendWeight(float elapsed, float blendS)
        {
            if (blendS <= 0f) return 1f;
            return MathUtil.SmoothStep(elapsed / blendS);
        }

        /// <summary>Look-back blend (0 = forward, 1 = 180°) advanced towards the held state at 1/blendS per second.</summary>
        public static float StepLookBack(float current, bool held, float blendS, float dt)
        {
            float rate = blendS <= 0f ? float.PositiveInfinity : dt / blendS;
            return MathUtil.MoveTowards(current, held ? 1f : 0f, rate);
        }

        // ------------------------------------------------------------------ cuts and crash focus

        /// <summary>
        /// True when the bike moved further in one frame than riding can explain: a ResetTo / respawn. The camera then
        /// cuts to the new place instead of flying there. 'minM' covers slow bikes and frame jitter, 'speedFactor' is
        /// the margin over speed × dt.
        /// </summary>
        public static bool IsTeleport(float movedM, float speedMs, float dt, float minM, float speedFactor) =>
            movedM > MathUtil.Max(minM, speedFactor * MathUtil.Abs(speedMs) * MathUtil.Max(0f, dt));

        /// <summary>
        /// What the crash camera looks at (design §4.3: it orbits the ragdoll): the rider, drawn half way towards the
        /// bike but by no more than 'maxPullM', so the bike is in shot while it is near and the rider stays in shot
        /// when the two end up tens of metres apart.
        /// </summary>
        public static CamVec3 CrashFocus(CamVec3 rider, CamVec3 bike, float maxPullM)
        {
            var pull = (bike - rider) * 0.5f;
            float m = pull.Magnitude;
            maxPullM = MathUtil.Max(0f, maxPullM);
            return m > maxPullM ? rider + pull * (maxPullM / m) : rider + pull;
        }

        // ------------------------------------------------------------------ headings / minimap

        /// <summary>Compass heading in degrees (Unity yaw: 0 = +Z, 90 = +X) of a horizontal direction; 0 for a degenerate vector.</summary>
        public static float HeadingDeg(float forwardX, float forwardZ)
        {
            if (MathUtil.Abs(forwardX) < 1e-6f && MathUtil.Abs(forwardZ) < 1e-6f) return 0f;
            return MathUtil.Atan2(forwardX, forwardZ) * MathUtil.Rad2Deg;
        }

        /// <summary>Minimap half-extent in metres: 'sizeMin' at rest growing to 'sizeMax' at 'speedMax' so the map shows ~1 km ahead at speed.</summary>
        public static float MinimapOrthoSize(float speedMs, float sizeMin, float sizeMax, float speedMax)
        {
            if (speedMax <= 0f) return sizeMax;
            return MathUtil.Lerp(sizeMin, sizeMax, MathUtil.Abs(speedMs) / speedMax);
        }

        /// <summary>Exponential smoothing of a heading angle that is continuous across the ±180° wrap.</summary>
        public static float DampHeading(float currentDeg, float targetDeg, float lambda, float dt)
        {
            float delta = MathUtil.DeltaAngle(currentDeg, targetDeg);
            return MathUtil.WrapAngle(currentDeg + delta * (1f - MathUtil.Exp(-lambda * dt)));
        }
    }
}
