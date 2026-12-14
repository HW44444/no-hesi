using NoHesi.Core;
using NoHesi.Core.Traffic;
using UnityEngine;

namespace NoHesi.Traffic
{
    /// <summary>
    /// One pooled traffic vehicle: a kinematic Rigidbody with a box collider (layer Traffic, tag Traffic)
    /// moved along the road by its Core <see cref="TrafficBrain"/>. Keeps its own distance along the road
    /// and lane; every physics step advances the distance by speed·dt, samples the road at that distance
    /// (or the oncoming carriageway), blends between lane centres during lane changes and orients to the
    /// road tangent with a small roll in curves. Visuals (wheels, lights, signals, spray) update in Update.
    /// Normally stepped by the <see cref="TrafficManager"/>; without one it steps itself on a free road.
    /// </summary>
    public sealed class TrafficVehicle : MonoBehaviour
    {
        [Header("Motion")]
        [Tooltip("Body roll per m/s² of lateral acceleration in curves (deg). Cars roll outward.")] public float rollDegPerLateralG = 0.45f;
        [Tooltip("Maximum body roll in curves (deg).")] public float maxRollDeg = 4f;
        [Tooltip("Yaw gain from lateral velocity during lane changes (1 = geometric heading).")] public float yawFromLateralGain = 1f;
        [Tooltip("Exponential smoothing rate of the lateral velocity estimate used for yaw (1/s).")] public float lateralVelocitySmoothing = 12f;

        [Header("Lights")]
        [Tooltip("Turn-signal blink frequency (Hz).")] public float blinkHz = 1.5f;
        [Tooltip("Headlights on only at night / in rain (otherwise always on).")] public bool headlightsOnlyAtNight = true;

        [Header("Spray")]
        [Tooltip("Attach pooled tyre spray from RainEffects when the road is wet.")] public bool sprayEnabled = true;
        [Tooltip("Road wetness above which spray is emitted.")] public float sprayMinWetness = 0.05f;
        [Tooltip("Speed above which spray is emitted (m/s).")] public float sprayMinSpeedMs = 4f;

        public int Id { get; private set; }
        public VehicleArchetype Archetype { get; private set; }
        public TrafficBrain Brain { get; private set; }
        public Rigidbody Body { get; private set; }
        public BoxCollider Box { get; private set; }
        public VehicleVisuals Visuals { get; private set; }
        public TrafficManager Manager { get; set; }
        /// <summary>Distance along the road network (metres). Oncoming vehicles decrease it.</summary>
        public float DistanceAlong { get; set; }
        public float SpeedMs { get; set; }
        public bool IsOncoming { get; private set; }
        public bool IsActive { get; private set; }
        /// <summary>Lane count of the road at the vehicle's last sample.</summary>
        public int LaneCountHere { get; private set; } = 1;
        public float LaneWidthHere { get; private set; } = 3.6f;
        public RoadSample LastSample => lastSample;
        /// <summary>World velocity from the last move (m/s).</summary>
        public Vector3 Velocity { get; private set; }
        public Vector3 Forward { get; private set; } = Vector3.forward;
        public Vector3 Right { get; private set; } = Vector3.right;
        /// <summary>Time.time of the last physical contact with the player's bike (−∞ when none).</summary>
        public float LastPlayerContactTime { get; private set; } = float.NegativeInfinity;
        public BrainOutput LastOutput => Brain.Last;
        /// <summary>Index of this vehicle in the manager's registry for the current step (manager use).</summary>
        public int RegistryIndex { get; set; } = -1;

        RoadSample lastSample;
        bool hasSample;
        Vector3 lastPos;
        float lastLateral, lateralVel;
        float lastDt = 0.01f;

        /// <summary>
        /// Builds a complete vehicle object (rigidbody, collider, visuals, this component), inactive, ready to Spawn.
        /// </summary>
        public static TrafficVehicle Create(VehicleArchetype archetype, Transform parent, int id, TrafficBrainSettings brainSettings, int colorIndex)
        {
            var go = new GameObject("Traffic_" + archetype.Name);
            go.layer = Layers.Traffic;
            try { go.tag = Tags.Traffic; } catch (UnityException) { }
            if (parent != null) go.transform.SetParent(parent, false);
            var rb = go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            rb.mass = archetype.MassKg;
            var box = VehicleBuilder.AddCollider(go, archetype);
            var palette = archetype.Palette;
            var color = palette != null && palette.Length > 0 ? VehicleBuilder.ToColor(palette[Mathf.Abs(colorIndex) % palette.Length]) : Color.gray;
            var visuals = VehicleBuilder.Build(archetype, go.transform, color);
            var v = go.AddComponent<TrafficVehicle>();
            v.Id = id;
            v.Archetype = archetype;
            v.Body = rb;
            v.Box = box;
            v.Visuals = visuals;
            v.Brain = new TrafficBrain(brainSettings, archetype, id, archetype.CruiseSpeedMeanMs, 0, 1);
            go.SetActive(false);
            return v;
        }

        /// <summary>Places the vehicle on the road and activates it.</summary>
        public void Spawn(float distanceAlong, int lane, float speedMs, float cruiseSpeedMs, int laneCount, bool oncoming, int seed)
        {
            DistanceAlong = distanceAlong;
            SpeedMs = Mathf.Max(0f, speedMs);
            IsOncoming = oncoming;
            LaneCountHere = Mathf.Clamp(laneCount, 1, 4);
            Brain.Reset(Archetype, seed, cruiseSpeedMs, lane, LaneCountHere);
            LastPlayerContactTime = float.NegativeInfinity;
            hasSample = false;
            lateralVel = 0f;
            IsActive = true;
            gameObject.SetActive(true);
            var road = GameServices.Road;
            if (road != null)
            {
                var s = SampleRoad(road, distanceAlong);
                if (s.Valid)
                {
                    lastSample = s; hasSample = true;
                    LaneCountHere = s.LaneCount; LaneWidthHere = s.LaneWidth;
                    Brain.ShiftLanes(0, s.LaneCount);
                    var pos = s.LaneCenter(Brain.Lane);
                    var rot = Quaternion.LookRotation(s.Forward, s.Up);
                    transform.SetPositionAndRotation(pos, rot);
                    Body.position = pos; Body.rotation = rot;
                    lastPos = pos; lastLateral = Vector3.Dot(pos - s.Center, s.Right);
                    Forward = s.Forward; Right = s.Right;
                }
            }
            Velocity = Forward * SpeedMs;
        }

        public void Despawn()
        {
            IsActive = false;
            RegistryIndex = -1;
            gameObject.SetActive(false);
        }

        /// <summary>One physics step with inputs prepared by the manager.</summary>
        public void Step(in BrainInputs inputs, float dt, IRoadNetwork road)
        {
            if (!IsActive || dt <= 0f) return;
            lastDt = dt;
            var o = Brain.Step(in inputs, dt);
            SpeedMs = Mathf.Max(0f, SpeedMs + o.Acceleration * dt);
            DistanceAlong += (IsOncoming ? -SpeedMs : SpeedMs) * dt;
            Place(road, dt);
        }

        /// <summary>Step without a manager: free road, neighbours unknown, lane drops from the sample flag.</summary>
        public void StepStandalone(float dt)
        {
            var inp = BrainInputs.FreeRoad(SpeedMs, LaneCountHere, LaneWidthHere);
            inp.Left = Brain.Lane > 0 ? LaneGaps.Empty : LaneGaps.Missing;
            inp.Right = Brain.Lane < LaneCountHere - 1 ? LaneGaps.Empty : LaneGaps.Missing;
            if (hasSample && !IsOncoming && lastSample.LaneCountAhead < lastSample.LaneCount)
            {
                inp.LaneDropDistanceM = TrafficManager.FallbackLaneDropDistanceM;
                inp.LaneDropsOnLeft = lastSample.LaneDropsOnLeft;
            }
            var road = GameServices.Road;
            Step(in inp, dt, road);
        }

        RoadSample SampleRoad(IRoadNetwork road, float distance)
        {
            if (IsOncoming) return OppositeCarriageway.Sample(road, distance);
            return road.SampleAt(distance);
        }

        void Place(IRoadNetwork road, float dt)
        {
            var o = Brain.Last;
            RoadSample s = road != null ? SampleRoad(road, DistanceAlong) : default;
            if (!s.Valid)
            {
                // Off the generated road (or no road at all): keep going straight.
                var p = Body.position + Forward * (SpeedMs * dt);
                Body.MovePosition(p);
                Velocity = Forward * SpeedMs;
                lastPos = p;
                return;
            }
            if (hasSample && s.LaneCount != LaneCountHere)
            {
                // The integer lane count switched under us. A drop on the left removes lane 0, so the
                // surviving lanes' indices shift down (the previous sample's flag says which side). For a
                // lane gain the sample carries no side, so keep whichever new index is nearest to where the
                // vehicle physically is (lane centres are continuous across the taper).
                int delta = 0;
                if (!IsOncoming)
                {
                    if (s.LaneCount < LaneCountHere) delta = lastSample.LaneDropsOnLeft ? -(LaneCountHere - s.LaneCount) : 0;
                    else
                    {
                        float physicalLateral = Vector3.Dot(lastPos - s.Center, s.Right);
                        int nearest = Mathf.Clamp(Mathf.RoundToInt(physicalLateral / Mathf.Max(0.1f, s.LaneWidth) + (s.LaneCount - 1) * 0.5f), 0, s.LaneCount - 1);
                        delta = nearest - Brain.Lane;
                    }
                }
                Brain.ShiftLanes(delta, s.LaneCount);
                o = Brain.Last;
            }
            LaneCountHere = s.LaneCount;
            LaneWidthHere = s.LaneWidth;
            lastSample = s;
            hasSample = true;

            Vector3 a = s.LaneCenter(o.Lane);
            Vector3 b = o.TargetLane != o.Lane ? s.LaneCenter(o.TargetLane) : a;
            Vector3 pos = Vector3.LerpUnclamped(a, b, o.LateralBlend) + s.Right * o.LateralDriftM;

            float lateral = Vector3.Dot(pos - s.Center, s.Right);
            float rawLatVel = hasSample ? (lateral - lastLateral) / dt : 0f;
            lateralVel = Mathf.Lerp(lateralVel, rawLatVel, 1f - Mathf.Exp(-lateralVelocitySmoothing * dt));
            lastLateral = lateral;

            float yaw = Mathf.Atan2(lateralVel * yawFromLateralGain, Mathf.Max(SpeedMs, 2f)) * Mathf.Rad2Deg;
            float lateralAccel = SpeedMs * SpeedMs * s.Curvature;
            float roll = Mathf.Clamp(lateralAccel * rollDegPerLateralG, -maxRollDeg, maxRollDeg);
            var rot = Quaternion.LookRotation(s.Forward, s.Up) * Quaternion.Euler(0f, yaw, roll);

            Body.MovePosition(pos);
            Body.MoveRotation(rot);
            Velocity = (pos - lastPos) / dt;
            lastPos = pos;
            Forward = s.Forward;
            Right = s.Right;
        }

        void FixedUpdate()
        {
            if (Manager == null && IsActive) StepStandalone(Time.fixedDeltaTime);
        }

        void Update()
        {
            if (!IsActive || Visuals == null) return;
            var o = Brain.Last;
            bool blink = Mathf.Repeat(Time.time * Mathf.Max(0.1f, blinkHz), 1f) < 0.5f;
            Visuals.SetSignal(o.Signal, blink);
            Visuals.SetBrake(o.BrakeLights);
            Visuals.Spin(SpeedMs, Time.deltaTime);
            var weather = GameServices.Weather;
            bool lights = !headlightsOnlyAtNight || weather == null || weather.IsNight || weather.Kind == WeatherKind.Rain || weather.TimeOfDay01 < 0.3f || weather.TimeOfDay01 > 0.72f;
            Visuals.SetHeadlights(lights);
            if (sprayEnabled && weather != null && weather.Wetness > sprayMinWetness && SpeedMs > sprayMinSpeedMs && Visuals.RearWheel != null)
                VehicleSprayBinding.Spray(Visuals.RearWheel, SpeedMs * Archetype.SprayScale);
        }

        void OnCollisionEnter(Collision c)
        {
            if (c.collider == null) return;
            if (c.collider.gameObject.layer == Layers.Bike || c.collider.gameObject.layer == Layers.Rider || c.collider.CompareTag(Tags.Player))
                LastPlayerContactTime = Time.time;
        }

        void OnCollisionStay(Collision c)
        {
            if (c.collider == null) return;
            if (c.collider.gameObject.layer == Layers.Bike || c.collider.gameObject.layer == Layers.Rider || c.collider.CompareTag(Tags.Player))
                LastPlayerContactTime = Time.time;
        }

        /// <summary>Lateral and longitudinal position of a world point in the vehicle's road frame (metres).</summary>
        public void LocalOffsetOf(Vector3 worldPoint, out float lateral, out float longitudinal)
        {
            var d = worldPoint - Body.position;
            lateral = Vector3.Dot(d, Right);
            longitudinal = Vector3.Dot(d, Forward);
        }
    }
}
