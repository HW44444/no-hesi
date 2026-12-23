using System;
using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Builds the motorcycle's rigidbody hierarchy procedurally from a BikeSpec: root Rigidbody with a
    /// low-friction frame box, two WheelColliders, primitive visuals, wheel visuals that follow the
    /// WheelCollider poses, and the RiderAnchor / HeadAnchor / ChaseAnchor transforms. The root's
    /// local origin is on the ground at mid-wheelbase (x right, y up, z forward), matching the Core
    /// WeightTransferModel frame.
    /// </summary>
    public static class MotorcycleBuilder
    {
        /// <summary>Everything about the built hierarchy that is not in the BikeSpec.</summary>
        [Serializable]
        public sealed class BuildSettings
        {
            [Header("Rigidbody")]
            [Tooltip("Roll inertia about the CoM (kg·m²) for a 275 kg bike+rider; scaled by total mass. Larger = lazier roll.")] public float rollInertia = 25f;
            [Tooltip("Pitch inertia about the CoM (kg·m²) for 275 kg; scaled by total mass. Governs wheelie dynamics.")] public float pitchInertia = 60f;
            [Tooltip("Yaw inertia about the CoM (kg·m²) for 275 kg; scaled by total mass.")] public float yawInertia = 48f;
            [Tooltip("Rigidbody.maxAngularVelocity (rad/s).")] public float maxAngularVelocity = 30f;
            [Tooltip("Rigidbody.solverIterations.")] public int solverIterations = 16;
            [Tooltip("Rigidbody.solverVelocityIterations.")] public int solverVelocityIterations = 8;

            [Header("Frame collider")]
            [Tooltip("Width of the frame box collider (m).")] public float frameWidthM = 0.42f;
            [Tooltip("Height of the frame box collider (m) when its bottom sits at frameBottomM; the top stays where that puts it.")] public float frameHeightM = 0.55f;
            [Tooltip("Lowest the bottom of the frame box may sit above the ground (m). The builder raises it per bike so the box's lower edge clears the road up to spec.maxLeanDeg + frameLeanClearanceDeg (cornering compression included).")] public float frameBottomM = 0.33f;
            [Tooltip("Degrees past the spec's maximum lean that the frame box must still clear the road, so the tyres and not a collider edge decide what happens at full lean. Negative = do not raise the box.")] public float frameLeanClearanceDeg = 3f;
            [Tooltip("Smallest height (m) the frame box may be squeezed to when its bottom is raised.")] public float frameMinHeightM = 0.25f;
            [Tooltip("Frame box length as a fraction of the wheelbase.")] public float frameLengthFraction = 0.72f;
            [Tooltip("Static/dynamic friction of the frame against whatever it slides on (the frame material combines by Minimum, so this is the value in force on any grippier surface). About 0.35 is a faired bike sliding on asphalt.")] public float frameFriction = 0.35f;

            [Header("Wheels")]
            [Tooltip("Where the WheelCollider forces act, as a fraction of the wheel radius above the contact patch. 0 = contact patch (physically correct; drive/brake forces act below the CoM so wheelies and stoppies are emergent).")] [Range(0f, 1f)] public float forceAppPointFraction = 0f;
            [Tooltip("WheelCollider.wheelDampingRate.")] public float wheelDampingRate = 0.25f;
            [Tooltip("Speed threshold (m/s) for WheelCollider sub-stepping.")] public float substepSpeedThreshold = 5f;
            [Tooltip("WheelCollider sub-steps below the threshold.")] public int substepsBelowThreshold = 12;
            [Tooltip("WheelCollider sub-steps above the threshold.")] public int substepsAboveThreshold = 15;
            [Tooltip("Direction of WheelCollider's JointSpring.targetPosition. The Unity manual says 1 = fully extended and 0 = fully compressed, so by default (unticked) the builder sets the rest point to 1 - sag/travel: the wheel rests 'sag' into its travel with droop below and compression travel above. Tick only if the editor shows the wheels parked at the wrong end (telemetry SuspensionFront01/Rear01 near 1 at rest); the rest point is then sag/travel.")] public bool targetPositionZeroIsExtended = false;

            [Header("Haptics")]
            [Tooltip("Add a RumbleDriver and a PadVibration to the bike (gamepad rumble from engine load, tyre slip, bumps, near misses and police threat; its intensity slider and tuning live on that component).")] public bool addRumbleDriver = true;

            [Header("Anchors (local, origin on the ground at mid-wheelbase)")]
            [Tooltip("Rider seat anchor offset from (0, seatHeight, 0).")] public Vector3 riderAnchorOffset = new Vector3(0f, 0f, -0.15f);
            [Tooltip("Head anchor offset from (0, seatHeight, 0) for the first-person camera.")] public Vector3 headAnchorOffset = new Vector3(0f, 0.75f, 0.1f);
            [Tooltip("Chase camera anchor (local).")] public Vector3 chaseAnchor = new Vector3(0f, 1.4f, -4.5f);

            [Header("Visuals")]
            [Tooltip("Main body colour.")] public Color bodyColor = new Color(0.85f, 0.1f, 0.12f);
            [Tooltip("Frame / engine colour.")] public Color frameColor = new Color(0.12f, 0.12f, 0.13f);
            [Tooltip("Tyre colour.")] public Color tyreColor = new Color(0.08f, 0.08f, 0.08f);
            [Tooltip("Rim colour.")] public Color rimColor = new Color(0.55f, 0.55f, 0.58f);
            [Tooltip("Front tyre width (m).")] public float frontTyreWidthM = 0.12f;
            [Tooltip("Rear tyre width (m).")] public float rearTyreWidthM = 0.19f;
        }

        /// <summary>Creates a complete bike under 'parent' and returns its controller (already awake).</summary>
        public static MotorcycleController Build(BikeSpec spec, Transform parent, bool withVisuals = true) => Build(spec, parent, withVisuals, null);

        public static MotorcycleController Build(BikeSpec spec, Transform parent, bool withVisuals, BuildSettings settings)
        {
            if (spec == null) spec = new BikeSpec();
            var root = new GameObject("Motorcycle");
            root.SetActive(false);                              // so Awake runs after Configure
            if (parent != null) root.transform.SetParent(parent, false);
            root.layer = Layers.Bike;
            SetTagSafe(root, Tags.Player);
            var controller = root.AddComponent<MotorcycleController>();
            controller.Configure(spec, settings ?? new BuildSettings(), withVisuals);
            root.SetActive(true);
            return controller;
        }

        /// <summary>Builds the rigidbody, colliders, visuals and anchors under the controller's GameObject.
        /// Called by MotorcycleController.Awake when the hierarchy does not exist yet.</summary>
        public static void Populate(MotorcycleController controller, BikeSpec spec, BuildSettings s, bool withVisuals)
        {
            if (s == null) s = new BuildSettings();
            var go = controller.gameObject;
            var root = go.transform;
            go.layer = Layers.Bike;
            SetTagSafe(go, Tags.Player);

            float wb = Mathf.Max(0.5f, spec.wheelbaseM);
            float r = Mathf.Max(0.1f, spec.wheelRadiusM);
            float mass = spec.TotalMassKg;
            float g = MathUtil.Gravity;

            // ---- Rigidbody ----
            var rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = mass;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.maxAngularVelocity = s.maxAngularVelocity;
            rb.solverIterations = s.solverIterations;
            rb.solverVelocityIterations = s.solverVelocityIterations;
            rb.useGravity = true;

            // ---- Frame collider (low friction so a downed bike slides) ----
            var box = go.GetComponent<BoxCollider>();
            if (box == null) box = go.AddComponent<BoxCollider>();
            float frameBottom = FrameBottomM(spec, s);
            float frameTop = Mathf.Max(s.frameBottomM + s.frameHeightM, frameBottom + Mathf.Max(0.05f, s.frameMinHeightM));
            box.center = new Vector3(0f, 0.5f * (frameBottom + frameTop), 0f);
            box.size = new Vector3(s.frameWidthM, frameTop - frameBottom, wb * s.frameLengthFraction);
            var frameMat = box.material;                        // per-collider instance (type name differs across Unity versions)
            if (frameMat != null)
            {
                frameMat.name = "BikeFrame";
                frameMat.dynamicFriction = s.frameFriction;
                frameMat.staticFriction = s.frameFriction;
                frameMat.bounciness = 0f;
                // Minimum: the frame's own friction is the one in force against the road (Average with the road's default
                // 0.6 would more than double a low value). The combine enum's type name differs across Unity versions
                // (PhysicMaterialCombine / PhysicsMaterialCombine; Minimum = 2 in both), hence the inferred conversion.
                frameMat.frictionCombine = CombineMode(frameMat.frictionCombine, CombineMinimum);
            }

            // Explicit inertia tensor: the box alone underestimates the real bike+rider inertia.
            ApplyInertia(rb, s, mass);
            rb.centerOfMass = new Vector3(0f, spec.cgHeightM, (spec.cgRearFraction - 0.5f) * wb);

            // ---- Wheels ----
            float staticFront = mass * g * Mathf.Clamp01(spec.cgRearFraction);
            float staticRear = mass * g - staticFront;
            var front = CreateWheel(root, "FrontWheel", new Vector3(0f, 0f, wb * 0.5f), spec, s, r,
                spec.frontTravelM, spec.frontSpringN, spec.frontDamperNs, spec.frontWheelMassKg, staticFront, spec.frontTireStiffness);
            var rear = CreateWheel(root, "RearWheel", new Vector3(0f, 0f, -wb * 0.5f), spec, s, r,
                spec.rearTravelM, spec.rearSpringN, spec.rearDamperNs, spec.rearWheelMassKg, staticRear, spec.rearTireStiffness);
            ConfigureSubsteps(rear, s);

            // ---- Anchors ----
            var riderAnchor = Anchor(root, "RiderAnchor", new Vector3(0f, spec.seatHeightM, 0f) + s.riderAnchorOffset);
            var headAnchor = Anchor(root, "HeadAnchor", new Vector3(0f, spec.seatHeightM, 0f) + s.headAnchorOffset);
            var chaseAnchor = Anchor(root, "ChaseAnchor", s.chaseAnchor);

            // ---- Visuals ----
            WheelVisual frontVisual = null, rearVisual = null;
            if (withVisuals)
            {
                frontVisual = CreateWheelVisual(root, front, "FrontWheelVisual", r, s.frontTyreWidthM, s, true);
                rearVisual = CreateWheelVisual(root, rear, "RearWheelVisual", r, s.rearTyreWidthM, s, false);
                CreateBodyVisuals(root, spec, s, wb, r);
            }

            controller.BindHierarchy(rb, front, rear, riderAnchor, headAnchor, chaseAnchor, frontVisual, rearVisual);

            if (s.addRumbleDriver)
            {
                if (go.GetComponent<RumbleDriver>() == null) go.AddComponent<RumbleDriver>();
                if (go.GetComponent<PadVibration>() == null) go.AddComponent<PadVibration>();
            }
        }

        const int CombineMinimum = 2;

        static T CombineMode<T>(T current, int value) where T : struct => (T)Enum.ToObject(typeof(T), value);

        /// <summary>Height (m) of the frame box's bottom for a spec: BuildSettings.frameBottomM, raised as far as needed for the
        /// box's lower edge to clear the road at spec.maxLeanDeg + frameLeanClearanceDeg (ChassisGeometry).</summary>
        public static float FrameBottomM(BikeSpec spec, BuildSettings s)
        {
            if (s == null) s = new BuildSettings();
            if (spec == null || s.frameLeanClearanceDeg < 0f) return s.frameBottomM;
            return Mathf.Max(s.frameBottomM, ChassisGeometry.MinFrameBottomM(spec, s.frameWidthM, spec.maxLeanDeg + s.frameLeanClearanceDeg));
        }

        /// <summary>Sets the rigidbody's mass and the explicit inertia tensor scaled to it (the settings describe a 275 kg
        /// bike+rider). Unity keeps a manually assigned tensor, so every mass change goes through here: build, re-spec,
        /// the crash system dropping the rider's mass and restoring it.</summary>
        public static void ApplyInertia(Rigidbody rb, BuildSettings s, float massKg)
        {
            if (rb == null) return;
            if (s == null) s = new BuildSettings();
            float mass = Mathf.Max(1f, massKg);
            rb.mass = mass;
            float scale = mass / 275f;
            rb.inertiaTensorRotation = Quaternion.identity;
            rb.inertiaTensor = new Vector3(Mathf.Max(0.1f, s.pitchInertia), Mathf.Max(0.1f, s.yawInertia), Mathf.Max(0.1f, s.rollInertia)) * scale;
        }

        /// <summary>Sub-stepping of the whole vehicle (one call on any wheel); needed again after the wheels were switched off and on.</summary>
        internal static void ConfigureSubsteps(WheelCollider wheel, BuildSettings s)
        {
            if (s == null) s = new BuildSettings();
            wheel.ConfigureVehicleSubsteps(s.substepSpeedThreshold, s.substepsBelowThreshold, s.substepsAboveThreshold);
        }

        static WheelCollider CreateWheel(Transform root, string name, Vector3 axlePosOnGround, BikeSpec spec, BuildSettings s, float radius,
            float travel, float spring, float damper, float wheelMass, float staticLoad, float tireStiffness)
        {
            travel = Mathf.Max(0.02f, travel);
            spring = Mathf.Max(1000f, spring);
            float sag = ChassisGeometry.StaticSagM(staticLoad, spring, travel);
            var go = new GameObject(name);
            go.layer = Layers.Bike;
            go.transform.SetParent(root, false);
            // The collider centre sits at the fully-compressed wheel centre; the wheel hangs below it by (travel - sag) at rest,
            // i.e. the suspension rests 'sag' into its travel. targetPosition tells PhysX that rest point explicitly: without
            // it the wheel would park at one end of the travel whatever the spring rate (PhysX carries the sprung mass at
            // the target), leaving no droop or no compression travel.
            go.transform.localPosition = axlePosOnGround + new Vector3(0f, radius + (travel - sag), 0f);
            float restFromExtended = Mathf.Clamp01(sag / travel);
            var w = go.AddComponent<WheelCollider>();
            w.radius = radius;
            w.mass = Mathf.Max(1f, wheelMass);
            w.center = Vector3.zero;
            w.suspensionDistance = travel;
            w.forceAppPointDistance = s.forceAppPointFraction * radius;
            w.wheelDampingRate = s.wheelDampingRate;
            var js = w.suspensionSpring;
            js.spring = spring;
            js.damper = Mathf.Max(0f, damper);
            js.targetPosition = s.targetPositionZeroIsExtended ? restFromExtended : 1f - restFromExtended;
            w.suspensionSpring = js;
            // The tyre model's own curve for a tyre at rest under its static load; the controller replaces it every step.
            MotorcycleController.ApplyFriction(w, new TireModel(spec).Evaluate(staticLoad, staticLoad, 0f, 0f, 1f, tireStiffness, 0f, 0f));
            w.motorTorque = 0f;
            w.brakeTorque = 0f;
            return w;
        }

        static Transform Anchor(Transform root, string name, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = localPos;
            return go.transform;
        }

        static WheelVisual CreateWheelVisual(Transform root, WheelCollider wheel, string name, float radius, float width, BuildSettings s, bool brakeDisc)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var vis = go.AddComponent<WheelVisual>();
            vis.wheel = wheel;
            var axle = Quaternion.Euler(0f, 0f, 90f);           // cylinder Y axis -> bike X (axle)
            PrimitiveFactory.Cylinder("Tyre", go.transform, Vector3.zero, axle, radius, width, PrimitiveFactory.Lit(s.tyreColor, 0.2f));
            PrimitiveFactory.Cylinder("Rim", go.transform, Vector3.zero, axle, radius * 0.62f, width * 1.05f, PrimitiveFactory.Lit(s.rimColor, 0.7f, 0.8f));
            if (brakeDisc)
                PrimitiveFactory.Cylinder("BrakeDisc", go.transform, new Vector3(width * 0.55f, 0f, 0f), axle, radius * 0.48f, 0.01f, PrimitiveFactory.Lit(new Color(0.7f, 0.7f, 0.72f), 0.8f, 1f));
            return vis;
        }

        static void CreateBodyVisuals(Transform root, BikeSpec spec, BuildSettings s, float wb, float r)
        {
            var body = PrimitiveFactory.Lit(s.bodyColor, 0.75f, 0.1f);
            var frame = PrimitiveFactory.Lit(s.frameColor, 0.5f, 0.6f);
            var black = PrimitiveFactory.Lit(new Color(0.05f, 0.05f, 0.05f), 0.3f);
            var chrome = PrimitiveFactory.Lit(new Color(0.75f, 0.75f, 0.78f), 0.9f, 1f);
            float seat = spec.seatHeightM;
            var visuals = new GameObject("BodyVisuals");
            visuals.transform.SetParent(root, false);
            var v = visuals.transform;

            PrimitiveFactory.Box("Engine", v, new Vector3(0f, 0.5f, 0.05f), new Vector3(0.36f, 0.32f, 0.5f), frame);
            PrimitiveFactory.Box("Frame", v, new Vector3(0f, 0.66f, -0.1f), new Vector3(0.22f, 0.12f, wb * 0.6f), frame);
            PrimitiveFactory.Box("Tank", v, new Vector3(0f, seat + 0.03f, 0.16f), new Vector3(0.4f, 0.26f, 0.5f), body);
            PrimitiveFactory.Box("Seat", v, new Vector3(0f, seat - 0.01f, -0.28f), new Vector3(0.3f, 0.07f, 0.5f), black);
            PrimitiveFactory.Box("Tail", v, new Vector3(0f, seat + 0.06f, -0.62f), new Vector3(0.28f, 0.12f, 0.3f), body);
            PrimitiveFactory.Box("Fairing", v, new Vector3(0f, 0.64f, wb * 0.36f), new Vector3(0.5f, 0.46f, 0.4f), body);
            PrimitiveFactory.Box("Screen", v, new Vector3(0f, 0.95f, wb * 0.3f), new Vector3(0.36f, 0.14f, 0.12f), PrimitiveFactory.Lit(new Color(0.2f, 0.25f, 0.3f), 0.95f, 0.2f));
            PrimitiveFactory.Sphere("Headlight", v, new Vector3(0f, 0.8f, wb * 0.5f + 0.1f), 0.07f, PrimitiveFactory.Emissive(new Color(1f, 0.95f, 0.8f), 3f));
            PrimitiveFactory.Box("Taillight", v, new Vector3(0f, seat + 0.06f, -0.78f), new Vector3(0.18f, 0.05f, 0.02f), PrimitiveFactory.Emissive(Color.red, 2f));
            PrimitiveFactory.Cylinder("Bars", v, new Vector3(0f, seat + 0.17f, wb * 0.33f), Quaternion.Euler(0f, 0f, 90f), 0.016f, 0.64f, chrome);
            // Fork tubes from the bars to the front axle, tilted by the rake.
            Vector3 axle = new Vector3(0f, r, wb * 0.5f);
            Vector3 top = new Vector3(0f, seat + 0.12f, wb * 0.36f);
            Vector3 dir = top - axle;
            Quaternion forkRot = Quaternion.FromToRotation(Vector3.up, dir.normalized);
            PrimitiveFactory.Cylinder("ForkL", v, (top + axle) * 0.5f + new Vector3(-0.1f, 0f, 0f), forkRot, 0.022f, dir.magnitude, chrome);
            PrimitiveFactory.Cylinder("ForkR", v, (top + axle) * 0.5f + new Vector3(0.1f, 0f, 0f), forkRot, 0.022f, dir.magnitude, chrome);
            PrimitiveFactory.Box("Swingarm", v, new Vector3(0.0f, r + 0.02f, -wb * 0.25f), new Vector3(0.24f, 0.06f, wb * 0.5f), frame);
            PrimitiveFactory.Cylinder("Exhaust", v, new Vector3(0.2f, 0.42f, -0.25f), Quaternion.Euler(90f, 0f, 0f), 0.045f, 0.7f, chrome);
            PrimitiveFactory.Box("Pegs", v, new Vector3(0f, 0.38f, -0.2f), new Vector3(0.62f, 0.03f, 0.06f), frame);
        }

        static void SetTagSafe(GameObject go, string tag)
        {
            try { go.tag = tag; }
            catch (UnityException) { /* tag not defined in this project's TagManager; layer still identifies the bike */ }
        }
    }
}
