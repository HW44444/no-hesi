using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Keeps a visual wheel root on the WheelCollider's simulated pose (suspension travel, steer and spin).
    /// Created by MotorcycleBuilder; the child mesh is rotated so the cylinder axis matches the axle.
    /// Unity's WheelCollider ray tilts with the bike's pitch, so during a wheelie or stoppie the simulated hub of the
    /// grounded wheel sinks to radius × cos(pitch) above the road; the visual is pushed back up along the ground normal
    /// so the tyre never renders inside the surface.
    /// </summary>
    public sealed class WheelVisual : MonoBehaviour
    {
        [Tooltip("The WheelCollider this visual follows.")] public WheelCollider wheel;
        [Tooltip("Keep the visual hub at least one wheel radius above the ground contact along the contact normal (hides the ray-tilt sinking during wheelies and stoppies).")] public bool clampToGround = true;

        Transform cachedTransform;
        WheelHit hit;

        /// <summary>How far (m) the visual was lifted out of the road on the last frame (debug).</summary>
        public float LastLiftM { get; private set; }

        void Awake() { cachedTransform = transform; }

        void Update()
        {
            if (wheel == null) return;
            wheel.GetWorldPose(out Vector3 pos, out Quaternion rot);
            LastLiftM = 0f;
            if (clampToGround && wheel.GetGroundHit(out hit))
            {
                float above = Vector3.Dot(pos - hit.point, hit.normal);
                float lift = wheel.radius - above;
                if (lift > 0f) { pos += hit.normal * lift; LastLiftM = lift; }
            }
            cachedTransform.SetPositionAndRotation(pos, rot);
        }
    }
}
