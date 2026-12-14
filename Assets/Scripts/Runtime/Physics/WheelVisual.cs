using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Keeps a visual wheel root on the WheelCollider's simulated pose (suspension travel, steer and spin).
    /// Created by MotorcycleBuilder; the child mesh is rotated so the cylinder axis matches the axle.
    /// </summary>
    public sealed class WheelVisual : MonoBehaviour
    {
        [Tooltip("The WheelCollider this visual follows.")] public WheelCollider wheel;

        Transform cachedTransform;

        void Awake() { cachedTransform = transform; }

        void Update()
        {
            if (wheel == null) return;
            wheel.GetWorldPose(out Vector3 pos, out Quaternion rot);
            cachedTransform.SetPositionAndRotation(pos, rot);
        }
    }
}
