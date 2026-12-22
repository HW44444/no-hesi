using NoHesi.Core;
using NoHesi.Core.Traffic;
using NoHesi.Environment;
using UnityEngine;
using UnityEngine.Serialization;

namespace NoHesi.Traffic
{
    /// <summary>
    /// One pooled traffic vehicle: a kinematic Rigidbody with a box collider (layer Traffic, tag Traffic)
    /// moved along the road by its Core <see cref="TrafficBrain"/>. Keeps its own distance along the road
    /// and lane; every physics step advances the distance by speed·dt, samples the road at that distance
    /// (or the oncoming carriageway), blends between lane centres during lane changes and orients to the
    /// path it drives, with body roll for cars and lean for motorcycles. Visuals (wheels, lights, signals, spray) update in Update.
    /// Normally stepped by the <see cref="TrafficManager"/>; without one it steps itself on a free road.
    /// </summary>
    public sealed class TrafficVehicle : MonoBehaviour
    {
        [Header("Motion")]
        [Tooltip("Body roll per m/s² of lateral acceleration (deg). Cars and trucks roll out of the turn.")] [FormerlySerializedAs("rollDegPerLateralG")] public float rollDegPerMs2 = 0.45f;
        [Tooltip("Maximum body roll of cars and trucks (deg).")] public float maxRollDeg = 4f;
        [Tooltip("Maximum lean of motorcycles, which lean into the turn by the balancing angle (deg).")] public float maxBikeLeanDeg = 45f;
        [Tooltip("Yaw gain from the slope of the driven path during lane changes (1 = geometric heading).")] public float yawFromLateralGain = 1f;
        [Tooltip("Exponential smoothing rate of the path slope and lateral velocity (1/s).")] public float lateralVelocitySmoothing = 12f;
        [Tooltip("Exponential smoothing rate of the lateral acceleration that rolls the body (1/s).")] public float rollSmoothing = 6f;

        [Header("Lights")]
        [Tooltip("Turn-signal blink frequency (Hz).")] public float blinkHz = 1.5f;
        [Tooltip("Headlights on only at night / in rain (otherwise always on).")] public bool headlightsOnlyAtNight = true;

        [Header("Spray")]
        [Tooltip("Attach pooled tyre spray from RainEffects when the road is wet.")] public bool sprayEnabled = true;
        [Tooltip("Road wetness above which spray is emitted.")] public float sprayMinWetness = 0.05f;
        [Tooltip("Speed above which spray is emitted (m/s).")] public float sprayMinSpeedMs = 4f;
        [Tooltip("Only vehicles this close to the player along the road ask for one of the pooled spray emitters (m).")] public float sprayRangeM = 150f;

        [Header("Contact")]
        [Tooltip("A collision report counts as touching the bike when its contact points are at most this far apart (m). Speculative collision detection also reports pairs that only come close.")] public float contactSeparationM = 0.01f;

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
        /// <summary>Lanes closed between the median and the carriageway's lane 0 at the vehicle's last sample.</summary>
        public int InsetLanesHere { get; private set; }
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
        float pathSlope;      // metres to the right per metre driven, smoothed
        float lateralVel, lateralAccel;

        /// <summary>
        /// Builds a complete vehicle object (rigidbody, collider, visuals, this component), inactive, ready to Spawn.
        /// </summary>
        public static TrafficVehicle Create(VehicleArchetype archetype, Transform parent, int id, TrafficBrainSettings brainSettings, int colorIndex, float lodDistanceM = VehicleBuilder.DefaultLodDistanceM, float cullDistanceM = VehicleBuilder.DefaultCullDistanceM)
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
            var visuals = VehicleBuilder.Build(archetype, go.transform, color, lodDistanceM, cullDistanceM);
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
            LastPlayerContactTime = float.NegativeInfinity;
            pathSlope = 0f; lateralVel = 0f; lateralAccel = 0f;
            var road = GameServices.Road;
            var s = road != null ? Carriageway.Sample(road, distanceAlong, oncoming) : default;
            hasSample = s.Valid;
            LaneCountHere = Mathf.Clamp(s.Valid ? s.LaneCount : laneCount, 1, 4);
            InsetLanesHere = s.Valid ? Carriageway.InsetLanes(road, distanceAlong) : 0;
            Brain.Reset(Archetype, seed, cruiseSpeedMs, lane, LaneCountHere);
            IsActive = true;
            gameObject.SetActive(true);
            if (s.Valid)
            {
                lastSample = s;
                LaneWidthHere = s.LaneWidth;
                var pos = s.LaneCenter(Brain.Lane);
                var rot = Quaternion.LookRotation(s.Forward, s.Up);
                transform.SetPositionAndRotation(pos, rot);
                Body.position = pos; Body.rotation = rot;
                lastPos = pos;
                Forward = s.Forward; Right = s.Right;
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

        void Place(IRoadNetwork road, float dt)
        {
            RoadSample s = road != null ? Carriageway.Sample(road, DistanceAlong, IsOncoming) : default;
            if (!s.Valid)
            {
                // Off the generated road (or no road at all): keep going straight.
                var p = Body.position + Forward * (SpeedMs * dt);
                Body.MovePosition(p);
                Velocity = Forward * SpeedMs;
                lastPos = p;
                return;
            }
            if (!hasSample || s.LaneCount != LaneCountHere || s.SegmentIndex != lastSample.SegmentIndex)
            {
                // Where the integer lane count switches, lane 0 may be another lane than before: the lanes closed next to
                // the median say by how much the indices shift, for drops and gains, in both directions of travel. The
                // brain keeps the vehicle where it is (lane centres are continuous across the taper).
                int inset = Carriageway.InsetLanes(road, DistanceAlong);
                if (s.LaneCount != LaneCountHere) Brain.ShiftLanes(hasSample ? InsetLanesHere - inset : 0, s.LaneCount);
                InsetLanesHere = inset;
            }
            var o = Brain.Last;
            LaneCountHere = s.LaneCount;
            LaneWidthHere = s.LaneWidth;
            lastSample = s;

            Vector3 a = s.LaneCenter(o.Lane);
            Vector3 b = o.TargetLane != o.Lane ? s.LaneCenter(o.TargetLane) : a;
            Vector3 pos = Vector3.LerpUnclamped(a, b, o.LateralBlend) + s.Right * o.LateralDriftM;

            // Everything lateral comes from the world positions: offsets from the carriageway centre jump where the lane count changes.
            Vector3 moved = hasSample ? pos - lastPos : s.Forward * (SpeedMs * dt);
            float lateralMs = Vector3.Dot(moved, s.Right) / dt, forwardMs = Vector3.Dot(moved, s.Forward) / dt;
            float smooth = 1f - Mathf.Exp(-lateralVelocitySmoothing * dt);
            // The nose points along the path; a vehicle that stops half way through a lane change stays at that angle.
            if (forwardMs > 0.1f) pathSlope = Mathf.Lerp(pathSlope, Mathf.Clamp(lateralMs / forwardMs, -1f, 1f), smooth * Mathf.Min(1f, forwardMs / 3f));
            float previous = lateralVel;
            lateralVel = Mathf.Lerp(lateralVel, lateralMs, smooth);
            float accel = SpeedMs * SpeedMs * s.Curvature + (lateralVel - previous) / dt;
            lateralAccel = Mathf.Lerp(lateralAccel, accel, 1f - Mathf.Exp(-rollSmoothing * dt));

            float yaw = Mathf.Atan(pathSlope * yawFromLateralGain) * Mathf.Rad2Deg;
            float roll = VehicleAttitude.RollDeg(Archetype.Class, lateralAccel, rollDegPerMs2, maxRollDeg, maxBikeLeanDeg);
            var rot = Quaternion.LookRotation(s.Forward, s.Up) * Quaternion.Euler(0f, yaw, roll);

            Body.MovePosition(pos);
            Body.MoveRotation(rot);
            Velocity = moved / dt;
            hasSample = true;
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
            bool nearPlayer = Manager == null || !Manager.HasPlayer || Mathf.Abs(DistanceAlong - Manager.PlayerDistance) < sprayRangeM;
            if (sprayEnabled && nearPlayer && weather != null && weather.Wetness > sprayMinWetness && SpeedMs > sprayMinSpeedMs)
                RainEffects.VehicleSpray(Visuals.SprayAnchor, SpeedMs * Archetype.SprayScale);
        }

        void OnCollisionEnter(Collision c) { NoteContact(c); }
        void OnCollisionStay(Collision c) { NoteContact(c); }

        void NoteContact(Collision c)
        {
            if (c.collider == null) return;
            var other = c.collider.gameObject;
            if (other.layer != Layers.Bike && other.layer != Layers.Rider && !c.collider.CompareTag(Tags.Player)) return;
            bool touching = c.impulse.sqrMagnitude > 1e-4f;
            for (int i = 0; i < c.contactCount && !touching; i++) touching = c.GetContact(i).separation <= contactSeparationM;
            if (touching) LastPlayerContactTime = Time.time;
        }

        /// <summary>
        /// Lateral gap between the vehicle's side and the bike's (m), measured at the tyres and at bar height: a leaning bike
        /// reaches over. bikeUp is the bike's own up axis.
        /// </summary>
        public float SideGapTo(Vector3 bikePosition, Vector3 bikeUp, float bikeHalfWidth, float barHeightM)
        {
            LocalOffsetOf(bikePosition, out float atTyres, out _);
            LocalOffsetOf(bikePosition + bikeUp * Mathf.Min(barHeightM, Archetype.HeightM), out float atBars, out _);
            return ProximityRules.SideGap(atTyres, atBars, Archetype.HalfWidth, bikeHalfWidth);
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
