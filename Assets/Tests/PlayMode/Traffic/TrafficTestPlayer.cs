using NoHesi.Core;
using UnityEngine;

namespace NoHesi.Tests.PlayMode.Traffic
{
    /// <summary>Minimal player stand-in that rides along the road at a fixed speed so traffic systems can be tested alone.</summary>
    public sealed class TrafficTestPlayer : MonoBehaviour, IPlayerMotorcycle
    {
        public Vector3 velocity;
        public BikeSpec spec = new BikeSpec();
        public MotorcycleTelemetry telemetry;
        public bool crashed;
        /// <summary>Nose-up pitch (deg) the stand-in holds: a wheelie. Its velocity stays along the road.</summary>
        public float pitchDeg;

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

        void FixedUpdate()
        {
            // Follow the road so the traffic window and the road streaming see the stub moving.
            var road = GameServices.Road;
            if (road != null)
            {
                var s = road.Sample(transform.position);
                if (s.Valid)
                {
                    float speed = velocity.magnitude;
                    velocity = s.Forward * speed;
                    transform.rotation = Quaternion.LookRotation(s.Forward, s.Up) * Quaternion.Euler(-pitchDeg, 0f, 0f);
                }
            }
            transform.position += velocity * Time.fixedDeltaTime;
        }

        void Awake() { GameServices.Register<IPlayerMotorcycle>(this); }
        void OnDestroy() { if (ReferenceEquals(GameServices.Get<IPlayerMotorcycle>(), this)) GameServices.Unregister<IPlayerMotorcycle>(); }
    }
}
