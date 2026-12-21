using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Keeps a visual wheel root on the WheelCollider's simulated pose (suspension travel, steer and spin).
    /// Created by MotorcycleBuilder; the child mesh is rotated so the cylinder axis matches the axle.
    /// Unity's WheelCollider ray tilts with the bike's pitch, so during a wheelie or stoppie the simulated hub of the
    /// grounded wheel sinks to radius × cos(pitch) above the road; the visual is pushed back out, IN THE WHEEL'S OWN
    /// PLANE, until the hub is one radius from the road again. Measured in the wheel plane a leaned wheel is already
    /// one radius from the road (its hub is lower only because the wheel is tilted), so cornering does not lift the
    /// wheel off the bike.
    /// </summary>
    public sealed class WheelVisual : MonoBehaviour
    {
        [Tooltip("The WheelCollider this visual follows.")] public WheelCollider wheel;
        [Tooltip("Keep the visual hub at least one wheel radius from the road, measured in the wheel's own plane (hides the ray-tilt sinking during wheelies and stoppies; a leaned wheel is left where it is).")] public bool clampToGround = true;

        /// <summary>Below this cosine of the wheel's camber to the road (a bike lying on its side) the clamp is skipped.</summary>
        const float MinCamberCos = 0.2f;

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
                // Direction, within the wheel plane, straight away from the road, and the hub's distance to the road along it.
                Vector3 axle = rot * Vector3.right;
                Vector3 inPlane = hit.normal - axle * Vector3.Dot(hit.normal, axle);
                float camberCos = inPlane.magnitude;
                if (camberCos > MinCamberCos)
                {
                    inPlane /= camberCos;
                    float lift = wheel.radius - Vector3.Dot(pos - hit.point, hit.normal) / camberCos;
                    if (lift > 0f) { pos += inPlane * lift; LastLiftM = lift; }
                }
            }
            cachedTransform.SetPositionAndRotation(pos, rot);
        }
    }
}
