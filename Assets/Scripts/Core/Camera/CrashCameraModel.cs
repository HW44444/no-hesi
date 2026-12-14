namespace NoHesi.Core
{
    /// <summary>Tunables of the crash cinematic. Mirrored by the Runtime inspector block (CrashCameraTuning).</summary>
    public struct CrashCameraSettings
    {
        public float FreeFlightS;        // keeps the world velocity for this long after the crash (design: 0.3 s)
        public float FreeFlightDecay;    // 1/s decay of that velocity
        public float OrbitRateDegS;      // slow orbit around the focus
        public float OrbitRadiusStartM;  // radius when the orbit begins (zoom starts here)
        public float OrbitRadiusEndM;    // radius after ZoomS (slow zoom in)
        public float OrbitHeightM;       // camera height above the focus
        public float ZoomS;              // duration of the radius / FOV ease
        public float FovEndDeg;          // narrower FOV at the end of the zoom
        public float FollowOmega;        // rad/s of the spring that carries the camera onto the orbit
        public float LookHeightM;        // look point above the focus
        public float FocusDampLambda;    // 1/s smoothing of the focus point (ragdolls jitter)

        public static CrashCameraSettings Default => new CrashCameraSettings
        {
            FreeFlightS = 0.3f, FreeFlightDecay = 4f, OrbitRateDegS = 18f, OrbitRadiusStartM = 7f, OrbitRadiusEndM = 4.5f,
            OrbitHeightM = 2.2f, ZoomS = 2.5f, FovEndDeg = 50f, FollowOmega = 5f, LookHeightM = 0.4f, FocusDampLambda = 8f,
        };
    }

    /// <summary>
    /// Crash cinematic: on Begin the camera detaches with its world velocity, flies freely for a short
    /// time, then settles (critically damped) onto a slow orbit around the crash focus while the orbit
    /// radius shrinks and the FOV narrows (slow zoom). The focus (midpoint of bike and rider) is smoothed.
    /// </summary>
    public sealed class CrashCameraModel
    {
        CrashCameraSettings s;
        CamVec3 position, springVel, flightVel, focus;
        float elapsed;
        float orbitAngleDeg;
        float fov, fovStart;
        bool active;

        public CrashCameraModel() : this(CrashCameraSettings.Default) { }
        public CrashCameraModel(CrashCameraSettings settings) { s = settings; }

        public CrashCameraSettings Settings { get => s; set => s = value; }
        public bool Active => active;
        public float Elapsed => elapsed;
        public float OrbitAngleDeg => orbitAngleDeg;
        public CamVec3 Position => position;
        public CamVec3 Focus => focus;
        public bool InFreeFlight => active && elapsed < s.FreeFlightS;

        /// <summary>Starts the cinematic from the current camera state.</summary>
        public void Begin(CamVec3 cameraPosition, CamVec3 cameraVelocity, CamVec3 focusPoint, float currentFovDeg)
        {
            position = cameraPosition;
            flightVel = cameraVelocity;
            springVel = CamVec3.Zero;
            focus = focusPoint;
            fov = fovStart = currentFovDeg;
            elapsed = 0f;
            // Continue from the direction the camera already sits in so the orbit does not jump.
            var rel = (cameraPosition - focusPoint).HorizontalOr(-CamVec3.Forward);
            orbitAngleDeg = MathUtil.Atan2(rel.Z, rel.X) * MathUtil.Rad2Deg;
            active = true;
        }

        public void End() { active = false; }

        /// <summary>Radius of the orbit at a time since the orbit started (metres).</summary>
        public float Radius(float orbitTime) => MathUtil.Lerp(s.OrbitRadiusStartM, s.OrbitRadiusEndM, MathUtil.SmoothStep(s.ZoomS <= 0f ? 1f : orbitTime / s.ZoomS));

        /// <summary>Ideal orbit point for a given angle / orbit time around the smoothed focus.</summary>
        public CamVec3 OrbitPoint(float angleDeg, float orbitTime)
        {
            float a = angleDeg * MathUtil.Deg2Rad;
            float r = Radius(orbitTime);
            return focus + new CamVec3(MathUtil.Cos(a) * r, s.OrbitHeightM, MathUtil.Sin(a) * r);
        }

        public CameraPose Step(CamVec3 focusPoint, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            if (!active) return new CameraPose { Position = position, LookTarget = focusPoint, RollDeg = 0f, FovDeg = fov };

            elapsed += dt;
            focus = dt > 0f ? CamVec3.Lerp(focus, focusPoint, 1f - MathUtil.Exp(-s.FocusDampLambda * dt)) : focusPoint;

            if (elapsed < s.FreeFlightS)
            {
                position += flightVel * dt;
                float k = MathUtil.Exp(-s.FreeFlightDecay * dt);
                flightVel = flightVel * k;
                springVel = flightVel;
            }
            else
            {
                float orbitTime = elapsed - s.FreeFlightS;
                orbitAngleDeg = MathUtil.WrapAngle(orbitAngleDeg + s.OrbitRateDegS * dt);
                var target = OrbitPoint(orbitAngleDeg, orbitTime);
                CriticallyDampedSpring.Step(ref position, ref springVel, target, s.FollowOmega, dt);
                float zoomT = s.ZoomS <= 0f ? 1f : MathUtil.SmoothStep(orbitTime / s.ZoomS);
                fov = MathUtil.Lerp(fovStart, s.FovEndDeg, zoomT);
            }

            return new CameraPose
            {
                Position = position,
                LookTarget = focus + CamVec3.Up * s.LookHeightM,
                RollDeg = 0f,
                FovDeg = fov,
            };
        }
    }
}
