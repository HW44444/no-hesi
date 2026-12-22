using NoHesi.Audio;
using UnityEngine;

namespace NoHesi.Police
{
    /// <summary>
    /// Siren emitter as the Police brief names it. It is the Audio area's <see cref="ISirenSource"/>
    /// (bool SirenOn, float Intensity, Transform), which PoliceAudio spatialises through the
    /// <see cref="ISirenSourceRegistry"/> service; pursuit vehicles implement and register it.
    /// </summary>
    public interface ISirenEmitter : ISirenSource { }

    /// <summary>
    /// A procedural black-and-white patrol sedan: kinematic Rigidbody + BoxCollider on the Police layer,
    /// primitive body, a red/blue strobing light bar (emissive lenses that show at every distance, plus two point
    /// Lights that only run within <see cref="PoliceVisualTuning.lightRangeM"/> of the player) and a siren the Audio area reads
    /// through <see cref="ISirenSource"/>. The PoliceSystem moves it along the road from a PursuitBrain.
    /// </summary>
    public sealed class PoliceVehicle : MonoBehaviour, ISirenEmitter
    {
        PoliceVisualTuning vis;
        Rigidbody body;
        BoxCollider box;
        Light redLight, blueLight;
        MeshRenderer redLens, blueLens;
        Material redOn, redOff, blueOn, blueOff;
        float strobePhase;
        bool lightsNear;
        bool sirenOn;
        float intensity;
        Vector3 lastPos;
        float pathSlope;      // metres to the right per metre driven, smoothed

        public bool IsActive { get; private set; }
        public float DistanceAlong { get; private set; }
        public float LaneFloat { get; private set; }
        public float SpeedMs { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Rigidbody Body => body;
        public BoxCollider Box => box;
        public int Index { get; private set; }

        // ---- ISirenSource
        public bool SirenOn => IsActive && sirenOn;
        public float Intensity => intensity;
        public Transform Transform => this != null ? transform : null;

        /// <summary>Builds a patrol car under a parent, inactive until spawned.</summary>
        public static PoliceVehicle Create(Transform parent, int index, PoliceVisualTuning visuals)
        {
            var go = new GameObject("PoliceCar_" + index);
            go.layer = Layers.Police;
            try { go.tag = Tags.Police; } catch (UnityException) { }
            if (parent != null) go.transform.SetParent(parent, false);
            var v = go.AddComponent<PoliceVehicle>();
            v.Index = index;
            v.vis = visuals ?? new PoliceVisualTuning();
            v.Build();
            go.SetActive(false);
            return v;
        }

        void Build()
        {
            var size = vis.bodySize;
            float w = size.x, h = size.y, l = size.z, r = vis.wheelRadiusM;
            body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            box = gameObject.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, h * 0.5f, 0f);
            box.size = new Vector3(w, h, l);

            var black = PrimitiveFactory.Lit(vis.bodyColor, 0.6f, 0.2f);
            var white = PrimitiveFactory.Lit(vis.panelColor, 0.5f);
            var glass = PrimitiveFactory.Lit(vis.glassColor, 0.9f, 0.3f);
            var tyre = PrimitiveFactory.Lit(new Color(0.06f, 0.06f, 0.06f), 0.2f);
            var head = PrimitiveFactory.Emissive(vis.headlightColor, 3f);
            var tail = PrimitiveFactory.Emissive(new Color(0.9f, 0.05f, 0.02f), 2f);

            var detail = new GameObject("Detail").transform;
            detail.SetParent(transform, false);
            float floor = r * 0.9f;
            float lowerH = h * 0.42f, upperH = h * 0.36f;
            // Lower body: black bonnet/boot, white doors.
            PrimitiveFactory.Box("Bonnet", detail, new Vector3(0f, floor + lowerH * 0.5f, l * 0.33f), new Vector3(w, lowerH, l * 0.34f), black);
            PrimitiveFactory.Box("Doors", detail, new Vector3(0f, floor + lowerH * 0.5f, 0f), new Vector3(w, lowerH, l * 0.34f), white);
            PrimitiveFactory.Box("Boot", detail, new Vector3(0f, floor + lowerH * 0.5f, -l * 0.33f), new Vector3(w, lowerH, l * 0.34f), black);
            // Cabin: glass with a white roof.
            PrimitiveFactory.Box("Cabin", detail, new Vector3(0f, floor + lowerH + upperH * 0.5f, -l * 0.05f), new Vector3(w * 0.9f, upperH, l * 0.5f), glass);
            PrimitiveFactory.Box("Roof", detail, new Vector3(0f, floor + lowerH + upperH + 0.02f, -l * 0.05f), new Vector3(w * 0.9f, 0.04f, l * 0.5f), white);
            // Lights.
            var headL = PrimitiveFactory.Box("HeadL", detail, new Vector3(-w * 0.35f, floor + lowerH * 0.6f, l * 0.5f + 0.01f), new Vector3(0.35f, 0.14f, 0.03f), head);
            var headR = PrimitiveFactory.Box("HeadR", detail, new Vector3(w * 0.35f, floor + lowerH * 0.6f, l * 0.5f + 0.01f), new Vector3(0.35f, 0.14f, 0.03f), head);
            var tailL = PrimitiveFactory.Box("TailL", detail, new Vector3(-w * 0.35f, floor + lowerH * 0.6f, -l * 0.5f - 0.01f), new Vector3(0.35f, 0.12f, 0.03f), tail);
            var tailR = PrimitiveFactory.Box("TailR", detail, new Vector3(w * 0.35f, floor + lowerH * 0.6f, -l * 0.5f - 0.01f), new Vector3(0.35f, 0.12f, 0.03f), tail);
            // Wheels.
            var wheelRot = Quaternion.Euler(0f, 0f, 90f);
            float wx = w * 0.5f - 0.02f, wz = l * 0.32f;
            PrimitiveFactory.Cylinder("WheelFL", detail, new Vector3(-wx, r, wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelFR", detail, new Vector3(wx, r, wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelRL", detail, new Vector3(-wx, r, -wz), wheelRot, r, 0.22f, tyre);
            PrimitiveFactory.Cylinder("WheelRR", detail, new Vector3(wx, r, -wz), wheelRot, r, 0.22f, tyre);
            // Light bar: base + two lenses, each with a point light.
            float barY = floor + lowerH + upperH + 0.05f;
            PrimitiveFactory.Box("LightBar", detail, new Vector3(0f, barY + 0.06f, -l * 0.05f), new Vector3(w * 0.75f, 0.12f, 0.3f), black);
            redOn = PrimitiveFactory.Emissive(vis.redColor, vis.lensEmissive);
            blueOn = PrimitiveFactory.Emissive(vis.blueColor, vis.lensEmissive);
            redOff = PrimitiveFactory.Lit(vis.redColor * 0.5f, 0.8f);
            blueOff = PrimitiveFactory.Lit(vis.blueColor * 0.5f, 0.8f);
            var redGo = PrimitiveFactory.Box("LensRed", detail, new Vector3(-w * 0.2f, barY + 0.13f, -l * 0.05f), new Vector3(w * 0.3f, 0.1f, 0.26f), redOff);
            var blueGo = PrimitiveFactory.Box("LensBlue", detail, new Vector3(w * 0.2f, barY + 0.13f, -l * 0.05f), new Vector3(w * 0.3f, 0.1f, 0.26f), blueOff);
            redLens = redGo.GetComponent<MeshRenderer>();
            blueLens = blueGo.GetComponent<MeshRenderer>();
            redLight = MakeLight(redGo.transform, vis.redColor);
            blueLight = MakeLight(blueGo.transform, vis.blueColor);

            if (vis.useLod)
            {
                // From afar: a dark lower body with a white cabin, and every lamp of the detailed car.
                var coarseBody = PrimitiveFactory.Box("CoarseBody", transform, new Vector3(0f, floor + lowerH * 0.5f, 0f), new Vector3(w, lowerH, l), black);
                var coarseCabin = PrimitiveFactory.Box("CoarseCabin", transform, new Vector3(0f, floor + lowerH + upperH * 0.5f, -l * 0.05f), new Vector3(w * 0.9f, upperH, l * 0.5f), white);
                var lod = gameObject.AddComponent<LODGroup>();
                var fine = detail.GetComponentsInChildren<Renderer>(true);
                lod.SetLODs(new[]
                {
                    new LOD(vis.lodScreenHeight, fine),
                    new LOD(Mathf.Min(vis.cullScreenHeight, vis.lodScreenHeight * 0.5f), new[]
                    {
                        coarseBody.GetComponent<Renderer>(), coarseCabin.GetComponent<Renderer>(), redLens, blueLens,
                        headL.GetComponent<Renderer>(), headR.GetComponent<Renderer>(), tailL.GetComponent<Renderer>(), tailR.GetComponent<Renderer>(),
                    }),
                });
                lod.RecalculateBounds();
            }
        }

        Light MakeLight(Transform parent, Color color)
        {
            var go = new GameObject("Strobe");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0.6f, 0f);
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = color;
            light.intensity = vis.lightIntensity;
            light.range = vis.lightRangeOfPointLightM;
            light.shadows = LightShadows.None;
            light.enabled = false;
            return light;
        }

        // ------------------------------------------------------------------ spawn / move

        /// <summary>Places the car on the road at a sample of it and activates it.</summary>
        public void Spawn(in RoadSample road, float distanceAlong, float lane, float speedMs)
        {
            DistanceAlong = distanceAlong; LaneFloat = lane; SpeedMs = Mathf.Max(0f, speedMs);
            IsActive = true; sirenOn = true; intensity = 0.5f;
            pathSlope = 0f;
            lastPos = PositionOn(in road, lane);
            var rot = HeadingOn(in road);
            // In place before it is switched on, so the body does not sweep from where it was parked.
            transform.SetPositionAndRotation(lastPos, rot);
            gameObject.SetActive(true);
            body.position = lastPos; body.rotation = rot;
            Velocity = transform.forward * SpeedMs;
        }

        public void Despawn()
        {
            IsActive = false; sirenOn = false;
            if (redLight != null) redLight.enabled = false;
            if (blueLight != null) blueLight.enabled = false;
            gameObject.SetActive(false);
        }

        /// <summary>
        /// Moves the car to a road position for this physics step (kinematic MovePosition/MoveRotation); road is the sample
        /// at that distance. The nose points along the path, so the car steers into a lane change instead of sliding sideways.
        /// </summary>
        public void Apply(in RoadSample road, float distanceAlong, float laneFloat, float speedMs, float dt)
        {
            DistanceAlong = distanceAlong; LaneFloat = laneFloat; SpeedMs = speedMs;
            var pos = PositionOn(in road, laneFloat);
            Vector3 moved = pos - lastPos;
            lastPos = pos;
            if (dt > 0f)
            {
                Velocity = moved / dt;
                float forward = Vector3.Dot(moved, road.Forward), side = Vector3.Dot(moved, road.Right);
                // A car that comes to rest keeps the angle it stopped at.
                if (forward > 0.1f * dt)
                    pathSlope = Mathf.Lerp(pathSlope, Mathf.Clamp(side / forward, -0.5f, 0.5f), (1f - Mathf.Exp(-vis.yawSmoothing * dt)) * Mathf.Min(1f, speedMs / 3f));
            }
            body.MovePosition(pos);
            body.MoveRotation(HeadingOn(in road) * Quaternion.Euler(0f, Mathf.Atan(pathSlope) * Mathf.Rad2Deg, 0f));
        }

        static Vector3 PositionOn(in RoadSample s, float lane) => s.Center + s.Right * ((lane - (Mathf.Max(1, s.LaneCount) - 1) * 0.5f) * s.LaneWidth);

        static Quaternion HeadingOn(in RoadSample s) => Quaternion.LookRotation(
            s.Forward.sqrMagnitude > 1e-6f ? s.Forward : Vector3.forward, s.Up.sqrMagnitude > 1e-6f ? s.Up : Vector3.up);

        /// <summary>Siren urgency 0..1 (threat), read by PoliceAudio.</summary>
        public void SetIntensity(float value) { intensity = Mathf.Clamp01(value); }
        public void SetSiren(bool on) { sirenOn = on; }

        // ------------------------------------------------------------------ presentation

        void Update()
        {
            if (!IsActive) return;
            float dt = Time.deltaTime;
            var player = GameServices.Player;
            bool near = true;
            if (player != null && player.Transform != null)
            {
                float range = vis.lightRangeM;
                near = (player.Transform.position - transform.position).sqrMagnitude <= range * range;
            }
            lightsNear = near;
            strobePhase += dt * Mathf.Max(0.1f, vis.strobeHz);
            if (strobePhase > 1f) strobePhase -= Mathf.Floor(strobePhase);
            // Double-flash pattern: red twice in the first half, blue twice in the second half.
            bool redOnNow = strobePhase < 0.5f && ((strobePhase * 8f) % 2f) < 1f;
            bool blueOnNow = strobePhase >= 0.5f && (((strobePhase - 0.5f) * 8f) % 2f) < 1f;
            if (redLight != null && redLight.enabled != (near && redOnNow)) redLight.enabled = near && redOnNow;
            if (blueLight != null && blueLight.enabled != (near && blueOnNow)) blueLight.enabled = near && blueOnNow;
            var redMat = redOnNow ? redOn : redOff;
            var blueMat = blueOnNow ? blueOn : blueOff;
            if (redLens != null && !ReferenceEquals(redLens.sharedMaterial, redMat)) redLens.sharedMaterial = redMat;
            if (blueLens != null && !ReferenceEquals(blueLens.sharedMaterial, blueMat)) blueLens.sharedMaterial = blueMat;
        }

        public bool LightsNear => lightsNear;
    }
}
