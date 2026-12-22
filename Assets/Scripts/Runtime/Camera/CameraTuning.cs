using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>Inspector mirror of ChaseCameraSettings (Core). Every field maps 1:1; ToSettings() hands them to the model.</summary>
    [Serializable]
    public sealed class ChaseCameraTuning
    {
        [Header("Offset")]
        [Tooltip("Distance behind the bike at rest (m). Design: 2.6.")] public float baseDistanceM = 2.6f;
        [Tooltip("Extra distance at the reference speed (m); the camera backs off slightly as speed rises.")] public float distanceGainAtSpeedM = 0.7f;
        [Tooltip("Height above the bike's centre of mass at rest (m). Design: 1.05 (about 1.67 m above the road).")] public float baseHeightM = 1.05f;
        [Tooltip("Height lost at the reference speed (m); a lower camera emphasises speed, but above about 0.1 the tucked rider hides the lane ahead. Design: constant height.")] public float heightDropAtSpeedM = 0f;
        [Tooltip("Speed at which the speed-driven offsets and the FOV saturate (m/s). 70 m/s = 252 km/h.")] public float speedRefMs = 70f;
        [Header("Field of view")]
        [Tooltip("FOV at rest (deg). Design: 65.")] public float fovMinDeg = 65f;
        [Tooltip("FOV at and above the reference speed (deg). Design: 78.")] public float fovMaxDeg = 78f;
        [Header("Lean")]
        [Tooltip("Camera roll as a fraction of the bike lean (design: 0.7 = 70 %).")] [Range(0f, 1f)] public float leanFollow = 0.7f;
        [Tooltip("Exponential smoothing rate of the roll and of the yaw into the corner (1/s); higher = snappier.")] public float rollDampLambda = 10f;
        [Tooltip("Yaw of the whole view into the corner per degree of lean (deg/deg).")] public float lookYawPerLeanDeg = 0.15f;
        [Tooltip("Cap of the view yaw into the corner (deg). Design: 6.")] public float maxLookYawDeg = 6f;
        [Header("Look target")]
        [Tooltip("Look point height above the bike's centre of mass (m). Also the pivot of the collision sphere-cast.")] public float lookHeightM = 0.45f;
        [Tooltip("Look-ahead along the velocity in seconds of travel.")] public float lookAheadS = 0.08f;
        [Tooltip("Cap of the look-ahead distance (m).")] public float lookAheadMaxM = 4f;
        [Header("Follow spring")]
        [Tooltip("Natural frequency of the critically damped follow at rest (rad/s).")] public float omegaAtRest = 10f;
        [Tooltip("Extra natural frequency per m/s of speed (rad/s per m/s); keeps the lag below 0.4 m at 80 m/s.")] public float omegaPerSpeed = 0.8f;
        [Tooltip("Fraction of the bike velocity carried directly by the camera (1 = rigid, 0 = pure spring).")] [Range(0f, 1f)] public float velocityFeedForward = 0.85f;
        [Header("Acceleration lag")]
        [Tooltip("Extra distance per m/s² of longitudinal acceleration (m per m/s²).")] public float lagPerAccelM = 0.06f;
        [Tooltip("Cap of the lag when accelerating (m). Design: 0.6.")] public float lagMaxAccelM = 0.6f;
        [Tooltip("Cap of the pull-in when braking (m).")] public float lagMaxBrakeM = 0.3f;
        [Tooltip("Smoothing rate of the lag (1/s).")] public float lagDampLambda = 6f;
        [Header("Wheelie reaction")]
        [Tooltip("Look target pitches up by this fraction of the bike pitch (0.4 = 40 %).")] [Range(0f, 1f)] public float wheeliePitchFollow = 0.4f;
        [Tooltip("Extra distance at the reference wheelie pitch (m).")] public float wheeliePullBackM = 0.6f;
        [Tooltip("Extra height at the reference wheelie pitch (m) so the front wheel stays in frame.")] public float wheelieHeightRaiseM = 0.25f;
        [Tooltip("Pitch at which the wheelie reaction saturates (deg).")] public float wheelieRefPitchDeg = 45f;

        public ChaseCameraSettings ToSettings() => new ChaseCameraSettings
        {
            BaseDistanceM = baseDistanceM, DistanceGainAtSpeedM = distanceGainAtSpeedM, BaseHeightM = baseHeightM, HeightDropAtSpeedM = heightDropAtSpeedM, SpeedRefMs = speedRefMs,
            FovMinDeg = fovMinDeg, FovMaxDeg = fovMaxDeg,
            LeanFollow = leanFollow, RollDampLambda = rollDampLambda, LookYawPerLeanDeg = lookYawPerLeanDeg, MaxLookYawDeg = maxLookYawDeg,
            LookHeightM = lookHeightM, LookAheadS = lookAheadS, LookAheadMaxM = lookAheadMaxM,
            OmegaAtRest = omegaAtRest, OmegaPerSpeed = omegaPerSpeed, VelocityFeedForward = velocityFeedForward,
            LagPerAccelM = lagPerAccelM, LagMaxAccelM = lagMaxAccelM, LagMaxBrakeM = lagMaxBrakeM, LagDampLambda = lagDampLambda,
            WheeliePitchFollow = wheeliePitchFollow, WheeliePullBackM = wheeliePullBackM, WheelieHeightRaiseM = wheelieHeightRaiseM, WheelieRefPitchDeg = wheelieRefPitchDeg,
        };
    }

    /// <summary>Inspector mirror of FirstPersonSettings (Core).</summary>
    [Serializable]
    public sealed class FirstPersonTuning
    {
        [Header("Eye")]
        [Tooltip("Eye point ahead of the rider's head bone / HeadAnchor (m). Design: 0.05.")] public float eyeForwardOffsetM = 0.05f;
        [Tooltip("FOV at rest (deg). Design: 75.")] public float fovMinDeg = 75f;
        [Tooltip("FOV at the reference speed (deg). Design: 88 at 300 km/h.")] public float fovMaxDeg = 88f;
        [Tooltip("Speed at which the FOV saturates (m/s). 83.3 = 300 km/h.")] public float fovSpeedMaxMs = 83.3f;
        [Header("Roll")]
        [Tooltip("Head follows this fraction of the bike lean (1 = 100 %).")] [Range(0f, 1.5f)] public float leanFollow = 1f;
        [Tooltip("Rider counter-rotation subtracted from the roll (design: 0.6 → the horizon tilts 40 % of the lean, 22° at a 55° lean).")] [Range(0f, 1f)] public float counterLean = 0.6f;
        [Tooltip("Smoothing rate of the roll (1/s).")] public float rollDampLambda = 14f;
        [Header("Head movement")]
        [Tooltip("Pitch per m/s² of longitudinal acceleration (deg); braking nods the head forward.")] public float nodPerAccelDeg = 0.6f;
        [Tooltip("Cap of the nod (deg).")] public float maxNodDeg = 7f;
        [Tooltip("Head turn into the corner per degree of lean (deg/deg). Design: 0.35.")] public float leadYawPerLeanDeg = 0.35f;
        [Tooltip("Cap of the head turn (deg); 22 leaves the 35 % lead unclipped up to a 62° lean.")] public float maxLeadYawDeg = 22f;
        [Tooltip("Natural frequency of the nod / turn springs (rad/s).")] public float headOmega = 12f;
        [Tooltip("Seconds to flip the view 180° for look-back. Design: 0.15.")] public float lookBackBlendS = 0.15f;
        [Header("Bumps")]
        [Tooltip("Head offset per unit of mean suspension compression change (m); negative = the head lags the bike.")] public float bumpGainM = -0.4f;
        [Tooltip("Natural frequency of the bob spring (rad/s).")] public float bumpOmega = 18f;
        [Tooltip("Clamp of the bob offset (m).")] public float bumpMaxM = 0.06f;
        [Header("High-speed shake")]
        [Tooltip("Speed at which the shake starts (m/s).")] public float shakeStartMs = 40f;
        [Tooltip("Speed at which the shake reaches full amplitude (m/s).")] public float shakeFullMs = 80f;
        [Tooltip("Shake amplitude at full speed (m).")] public float shakeMaxM = 0.006f;
        [Tooltip("Base shake frequency (Hz).")] public float shakeHz = 11f;

        public FirstPersonSettings ToSettings() => new FirstPersonSettings
        {
            EyeForwardOffsetM = eyeForwardOffsetM, FovMinDeg = fovMinDeg, FovMaxDeg = fovMaxDeg, FovSpeedMaxMs = fovSpeedMaxMs,
            LeanFollow = leanFollow, CounterLean = counterLean, RollDampLambda = rollDampLambda,
            NodPerAccelDeg = nodPerAccelDeg, MaxNodDeg = maxNodDeg, LeadYawPerLeanDeg = leadYawPerLeanDeg, MaxLeadYawDeg = maxLeadYawDeg, HeadOmega = headOmega, LookBackBlendS = lookBackBlendS,
            BumpGainM = bumpGainM, BumpOmega = bumpOmega, BumpMaxM = bumpMaxM,
            ShakeStartMs = shakeStartMs, ShakeFullMs = shakeFullMs, ShakeMaxM = shakeMaxM, ShakeHz = shakeHz,
        };
    }

    /// <summary>Inspector mirror of CrashCameraSettings (Core).</summary>
    [Serializable]
    public sealed class CrashCameraTuning
    {
        [Tooltip("The camera keeps its world velocity for this long after the crash (s). Design: 0.3.")] public float freeFlightS = 0.3f;
        [Tooltip("Decay rate of that velocity (1/s).")] public float freeFlightDecay = 4f;
        [Tooltip("Orbit rate around the crash focus (deg/s).")] public float orbitRateDegS = 18f;
        [Tooltip("Orbit radius when the orbit starts (m).")] public float orbitRadiusStartM = 7f;
        [Tooltip("Orbit radius at the end of the zoom (m).")] public float orbitRadiusEndM = 4.5f;
        [Tooltip("Camera height above the focus (m).")] public float orbitHeightM = 2.2f;
        [Tooltip("Duration of the slow zoom (s). Design: 2.5.")] public float zoomS = 2.5f;
        [Tooltip("FOV at the end of the zoom (deg).")] public float fovEndDeg = 50f;
        [Tooltip("Natural frequency of the spring carrying the camera onto the orbit (rad/s).")] public float followOmega = 5f;
        [Tooltip("Look point above the focus (m).")] public float lookHeightM = 0.4f;
        [Tooltip("Smoothing rate of the focus point (1/s); ragdolls jitter.")] public float focusDampLambda = 8f;
        [Tooltip("The focus is the rider, drawn half way towards the bike but by no more than this (m), so the rider stays in shot when the two separate.")] public float focusBikePullM = 2f;
        [Tooltip("Smoothing rate of the view turning towards the crash and levelling out (1/s); lower = the camera keeps its pre-crash roll and direction for longer.")] public float lookDampLambda = 7f;
        [Header("First person")]
        [Tooltip("In first person the camera rides the rider's head for this long before it detaches and orbits (s). 0 = detach at once; 10 = stay in the helmet for the whole crash.")] public float headCamS = 0.35f;
        [Tooltip("Smoothing rate of the head-cam rotation and FOV (1/s).")] public float headFollowLambda = 10f;
        [Tooltip("Eye offset from the rider head body centre (m, in the view's own frame).")] public Vector3 headEyeOffset = new Vector3(0f, 0.04f, 0.08f);
        [Header("Impact shake")]
        [Tooltip("Camera offset at severity 1 (m); scales with the crash severity (design §8.3). Keep it below the collision sphere radius.")] public float shakeMaxM = 0.15f;
        [Tooltip("Camera roll at severity 1 (deg).")] public float shakeMaxRollDeg = 3.5f;
        [Tooltip("The shake has died out after this long (s).")] public float shakeDurationS = 0.6f;
        [Tooltip("Base frequency of the shake (Hz).")] public float shakeHz = 9f;

        public CrashCameraSettings ToSettings() => new CrashCameraSettings
        {
            FreeFlightS = freeFlightS, FreeFlightDecay = freeFlightDecay, OrbitRateDegS = orbitRateDegS, OrbitRadiusStartM = orbitRadiusStartM, OrbitRadiusEndM = orbitRadiusEndM,
            OrbitHeightM = orbitHeightM, ZoomS = zoomS, FovEndDeg = fovEndDeg, FollowOmega = followOmega, LookHeightM = lookHeightM, FocusDampLambda = focusDampLambda,
        };

        public ImpactShakeSettings ToShakeSettings() => new ImpactShakeSettings { MaxOffsetM = shakeMaxM, MaxRollDeg = shakeMaxRollDeg, DurationS = shakeDurationS, Hz = shakeHz };
    }

    /// <summary>Speed → motion blur mapping (design §4.1: 0 at 60 km/h to 0.6 at 300 km/h in first person).</summary>
    [Serializable]
    public sealed class MotionBlurTuning
    {
        [Tooltip("Speed below which there is no blur (m/s). 16.7 = 60 km/h.")] public float startMs = 16.7f;
        [Tooltip("Speed at which the blur reaches its maximum (m/s). 83.3 = 300 km/h.")] public float fullMs = 83.3f;
        [Tooltip("Maximum intensity (0..1) in first person.")] [Range(0f, 1f)] public float maxIntensity = 0.6f;
        [Tooltip("Multiplier of the intensity in third person.")] [Range(0f, 1f)] public float thirdPersonScale = 0.6f;
        [Tooltip("Ignore the Low graphics tier / settings toggle (debug).")] public bool ignoreSettings = false;
    }
}
