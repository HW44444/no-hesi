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
    /// Crash cinematic: on Begin the camera detaches with its world velocity, flies freely for a short time, then
    /// settles (critically damped) onto a slow orbit around the crash focus while the orbit radius shrinks and the
    /// FOV narrows (slow zoom). The focus is smoothed, and because the rider usually slides on at speed for the whole
    /// cinematic, the focus velocity is tracked and the orbit moves with it instead of trailing metres behind.
    /// The Runtime sweeps the free flight through the world and calls Block when it hits something.
    /// </summary>
    public sealed class CrashCameraModel
    {
        /// <summary>Closer to the focus than this (m, horizontally) the camera's own direction says nothing about where to orbit from.</summary>
        const float MinDirectionM = 1f;

        CrashCameraSettings s;
        CamVec3 position, springVel, flightVel, focus, focusVel, prevFocusPoint;
        float elapsed;
        float orbitAngleDeg;
        float fov, fovStart;
        bool active, orbiting, blocked;

        public CrashCameraModel() : this(CrashCameraSettings.Default) { }
        public CrashCameraModel(CrashCameraSettings settings) { s = settings; }

        public CrashCameraSettings Settings { get => s; set => s = value; }
        public bool Active => active;
        public float Elapsed => elapsed;
        public float OrbitAngleDeg => orbitAngleDeg;
        public CamVec3 Position => position;
        /// <summary>The smoothed focus.</summary>
        public CamVec3 Focus => focus;
        /// <summary>Tracked horizontal velocity of the focus (m/s).</summary>
        public CamVec3 FocusVelocity => focusVel;
        public bool InFreeFlight => active && elapsed < s.FreeFlightS;

        /// <summary>
        /// Starts the cinematic from the current camera state. 'travel' is the velocity (or direction) of the ride before
        /// the crash; 'freeFlight' false goes straight to the orbit (the helmet view has already ridden along with the rider).
        /// </summary>
        public void Begin(CamVec3 cameraPosition, CamVec3 cameraVelocity, CamVec3 focusPoint, CamVec3 focusVelocity, CamVec3 travel, float currentFovDeg, bool freeFlight = true)
        {
            position = cameraPosition;
            flightVel = cameraVelocity;
            springVel = CamVec3.Zero;
            focus = prevFocusPoint = focusPoint;
            focusVel = new CamVec3(focusVelocity.X, 0f, focusVelocity.Z);
            fov = fovStart = currentFovDeg;
            elapsed = freeFlight ? 0f : MathUtil.Max(0f, s.FreeFlightS);
            orbiting = blocked = false;
            // Orbit from the side of the focus the camera is on, so nothing jumps. Practically at the focus (coming out of
            // the helmet) that side means nothing: back off the way the rider came, never into what they hit.
            if (!TryAngleFromFocus(out orbitAngleDeg)) orbitAngleDeg = AngleDeg((-travel).HorizontalOr((position - focus).HorizontalOr(-CamVec3.Forward)));
            active = true;
        }

        public void End() { active = false; }

        /// <summary>The free flight ran into something at 'at': the camera stops there and backs off to the side it came from.</summary>
        public void Block(CamVec3 at) { position = at; flightVel = CamVec3.Zero; blocked = true; }

        static float AngleDeg(CamVec3 dir) => MathUtil.Atan2(dir.Z, dir.X) * MathUtil.Rad2Deg;

        /// <summary>Orbit angle of the camera's present position; false when it is too close to the focus to say.</summary>
        bool TryAngleFromFocus(out float angleDeg)
        {
            var rel = position - focus;
            rel.Y = 0f;
            angleDeg = AngleDeg(rel);
            return rel.Magnitude >= MinDirectionM;
        }

        /// <summary>Radius of the orbit at a time since the orbit started (metres).</summary>
        public float Radius(float orbitTime) => MathUtil.Lerp(s.OrbitRadiusStartM, s.OrbitRadiusEndM, MathUtil.SmoothStep(s.ZoomS <= 0f ? 1f : orbitTime / s.ZoomS));

        /// <summary>Ideal orbit point for a given angle / orbit time around the smoothed focus.</summary>
        public CamVec3 OrbitPoint(float angleDeg, float orbitTime)
        {
            float a = angleDeg * MathUtil.Deg2Rad;
            float r = Radius(orbitTime);
            return focus + new CamVec3(MathUtil.Cos(a) * r, s.OrbitHeightM, MathUtil.Sin(a) * r);
        }

        /// <summary>Smooths the focus with its horizontal velocity carried along, so a sliding rider is not lagged behind.</summary>
        void TrackFocus(CamVec3 focusPoint, float dt)
        {
            float k = 1f - MathUtil.Exp(-s.FocusDampLambda * dt);
            var raw = (focusPoint - prevFocusPoint) * (1f / dt);
            raw.Y = 0f;                                  // a tumbling body bounces: height is only smoothed
            prevFocusPoint = focusPoint;
            focusVel = CamVec3.Lerp(focusVel, raw, k);
            focus = CamVec3.Lerp(focus + focusVel * dt, focusPoint, k);
        }

        public CameraPose Step(CamVec3 focusPoint, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            if (!active) return new CameraPose { Position = position, LookTarget = focusPoint, RollDeg = 0f, FovDeg = fov };

            if (dt > 0f)
            {
                elapsed += dt;
                var focusBefore = focus;
                TrackFocus(focusPoint, dt);

                if (elapsed < s.FreeFlightS)
                {
                    position += flightVel * dt;
                    flightVel = flightVel * MathUtil.Exp(-s.FreeFlightDecay * dt);
                }
                else
                {
                    if (!orbiting)
                    {
                        orbiting = true;
                        springVel = flightVel - focusVel;     // the spring works in the frame of the moving focus
                        // From wherever the flight ended, not back over the rider; but not on the far side of an obstacle.
                        if (!blocked && TryAngleFromFocus(out float angle)) orbitAngleDeg = angle;
                    }
                    position += focus - focusBefore;
                    float orbitTime = elapsed - s.FreeFlightS;
                    orbitAngleDeg = MathUtil.WrapAngle(orbitAngleDeg + s.OrbitRateDegS * dt);
                    CriticallyDampedSpring.Step(ref position, ref springVel, OrbitPoint(orbitAngleDeg, orbitTime), s.FollowOmega, dt);
                    fov = MathUtil.Lerp(fovStart, s.FovEndDeg, s.ZoomS <= 0f ? 1f : MathUtil.SmoothStep(orbitTime / s.ZoomS));
                }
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
