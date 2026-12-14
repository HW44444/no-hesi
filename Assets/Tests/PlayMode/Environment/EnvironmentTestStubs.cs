using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Tests.PlayMode.Environment
{
    /// <summary>Minimal player stand-in so the environment systems can be tested without the physics area.</summary>
    public sealed class TestPlayerStub : MonoBehaviour, IPlayerMotorcycle
    {
        public Vector3 velocity;
        public BikeSpec spec = new BikeSpec();
        public MotorcycleTelemetry telemetry;
        public bool crashed;

        public Transform Transform => transform;
        public Rigidbody Body => null;
        public MotorcycleTelemetry Telemetry => telemetry;
        public BikeSpec Spec => spec;
        public Vector3 Velocity => velocity;
        public bool IsCrashed => crashed;

        public void ResetTo(Vector3 position, Quaternion rotation, float speedMs)
        {
            transform.SetPositionAndRotation(position, rotation);
            velocity = rotation * Vector3.forward * speedMs;
        }

        void Update()
        {
            // Integrate so the road tracker sees the stub moving along the road.
            transform.position += velocity * Time.deltaTime;
        }

        void Awake() { GameServices.Register<IPlayerMotorcycle>(this); }
        void OnDestroy() { if (ReferenceEquals(GameServices.Get<IPlayerMotorcycle>(), this)) GameServices.Unregister<IPlayerMotorcycle>(); }
    }
}
