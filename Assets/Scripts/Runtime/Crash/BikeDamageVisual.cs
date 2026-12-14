using NoHesi.Core;
using UnityEngine;

namespace NoHesi
{
    /// <summary>
    /// Purely cosmetic crash feedback on the bike: a spark ParticleSystem (built in code) emitted where the frame
    /// collider scrapes the ground above a minimum speed, and a slight deformation (scale/tilt tweak) of the fairing
    /// primitives proportional to the crash severity. No physics is changed by anything here.
    /// Sits on the bike root (or beside the controller) and uses the BikeCollisionRelay for contact information.
    /// </summary>
    [DefaultExecutionOrder(70)]
    [DisallowMultipleComponent]
    public sealed class BikeDamageVisual : MonoBehaviour
    {
        const int MaxParts = 6;

        [Header("Scrape sparks")]
        [Tooltip("Emit sparks while the frame collider is in contact with the ground above this speed (m/s).")] public float sparkMinSpeedMs = 3f;
        [Tooltip("Speed (m/s) at which the spark rate reaches its maximum.")] public float sparkFullSpeedMs = 25f;
        [Tooltip("Sparks per second at the maximum speed.")] public float sparksPerSecond = 350f;
        [Tooltip("Spark speed range (m/s).")] public float sparkSpeedMin = 2f, sparkSpeedMax = 7f;
        [Tooltip("Upward component of the spark velocity (m/s).")] public float sparkUpMin = 0.5f, sparkUpMax = 2.5f;
        [Tooltip("Spark lifetime range (s).")] public float sparkLifeMin = 0.15f, sparkLifeMax = 0.45f;
        [Tooltip("Spark size range (m).")] public float sparkSizeMin = 0.015f, sparkSizeMax = 0.04f;
        [Tooltip("Spark colour at birth.")] public Color sparkColorA = new Color(1f, 0.85f, 0.4f);
        [Tooltip("Spark colour variation.")] public Color sparkColorB = new Color(1f, 0.45f, 0.1f);
        [Tooltip("Maximum live particles.")] public int maxSparks = 600;

        [Header("Deformation")]
        [Tooltip("Fraction of scale removed from the fairing parts at severity 1.")] [Range(0f, 0.5f)] public float maxDeformation = 0.18f;
        [Tooltip("Tilt (deg) applied to the fairing parts at severity 1.")] public float maxTiltDeg = 10f;
        [Tooltip("Inward position shift (m) of the fairing parts at severity 1.")] public float maxShiftM = 0.04f;

        MotorcycleController controller;
        BikeCollisionRelay relay;
        ParticleSystem sparks;
        ParticleSystem.EmitParams emit;
        bool contactThisStep;
        Vector3 contactPoint;
        Vector3 contactNormal;
        float emitAccumulator;
        bool deformed;
        bool wasCrashed;

        readonly Transform[] parts = new Transform[MaxParts];
        readonly Vector3[] partScale = new Vector3[MaxParts];
        readonly Quaternion[] partRot = new Quaternion[MaxParts];
        readonly Vector3[] partPos = new Vector3[MaxParts];
        int partCount;
        bool partsFound;

        public ParticleSystem Sparks => sparks;
        public bool IsDeformed => deformed;
        public float AppliedSeverity { get; private set; }

        // ------------------------------------------------------------------ lifecycle

        void Awake()
        {
            controller = GetComponent<MotorcycleController>();
            if (controller == null) controller = GetComponentInParent<MotorcycleController>();
        }

        void Start()
        {
            Resolve();
            BuildSparks();
        }

        void OnEnable()
        {
            RunEvents.Crashed += OnCrashed;
            RunEvents.RunStarted += OnRunStarted;
        }

        void OnDisable()
        {
            RunEvents.Crashed -= OnCrashed;
            RunEvents.RunStarted -= OnRunStarted;
        }

        void OnDestroy()
        {
            if (relay != null) relay.Stayed -= OnStay;
        }

        bool Resolve()
        {
            if (controller == null)
            {
                controller = GameServices.Player as MotorcycleController;
                if (controller == null) return false;
            }
            if (relay == null)
            {
                relay = controller.GetComponent<BikeCollisionRelay>();
                if (relay == null) relay = controller.gameObject.AddComponent<BikeCollisionRelay>();
                relay.Stayed += OnStay;
            }
            if (!partsFound) FindParts();
            return true;
        }

        void FindParts()
        {
            partsFound = true;
            partCount = 0;
            var visuals = controller.transform.Find("BodyVisuals");
            if (visuals == null) return;
            AddPart(visuals.Find("Fairing"));
            AddPart(visuals.Find("Screen"));
            AddPart(visuals.Find("Tank"));
            AddPart(visuals.Find("Tail"));
            AddPart(visuals.Find("Headlight"));
            AddPart(visuals.Find("Bars"));
        }

        void AddPart(Transform t)
        {
            if (t == null || partCount >= MaxParts) return;
            parts[partCount] = t;
            partScale[partCount] = t.localScale;
            partRot[partCount] = t.localRotation;
            partPos[partCount] = t.localPosition;
            partCount++;
        }

        void BuildSparks()
        {
            if (sparks != null) return;
            var go = new GameObject("ScrapeSparks");
            go.transform.SetParent(transform, false);
            sparks = go.AddComponent<ParticleSystem>();
            var main = sparks.main;
            main.loop = true;
            main.playOnAwake = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = new ParticleSystem.MinMaxCurve(sparkLifeMin, sparkLifeMax);
            main.startSpeed = new ParticleSystem.MinMaxCurve(sparkSpeedMin, sparkSpeedMax);
            main.startSize = new ParticleSystem.MinMaxCurve(sparkSizeMin, sparkSizeMax);
            main.startColor = new ParticleSystem.MinMaxGradient(sparkColorA, sparkColorB);
            main.gravityModifier = 1f;
            main.maxParticles = Mathf.Max(16, maxSparks);
            var emission = sparks.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            var shape = sparks.shape;
            shape.enabled = false;
            var col = sparks.colorOverLifetime;
            col.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(new Color(1f, 0.6f, 0.2f), 0.6f), new GradientColorKey(new Color(0.6f, 0.1f, 0f), 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = new ParticleSystem.MinMaxGradient(gradient);
            var renderer = sparks.GetComponent<ParticleSystemRenderer>();
            if (renderer != null)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.04f;
                renderer.lengthScale = 2f;
                renderer.sharedMaterial = SparkMaterial();
            }
            sparks.Play();
        }

        static Material SparkMaterial()
        {
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) shader = Shader.Find("Particles/Standard Unlit");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Additive");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = PrimitiveFactory.LitShader;
            var m = new Material(shader) { name = "ScrapeSparks" };
            var c = new Color(1f, 0.75f, 0.3f);
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
            if (m.HasProperty("_Color")) m.SetColor("_Color", c);
            if (m.HasProperty("_TintColor")) m.SetColor("_TintColor", c);
            if (m.HasProperty("_EmissionColor")) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", c * 3f); }
            return m;
        }

        // ------------------------------------------------------------------ events

        void OnStay(Collision c)
        {
            if (controller == null || c.contactCount == 0) return;
            int layer = c.collider.gameObject.layer;
            if (layer != Layers.Road && layer != Layers.Default && layer != Layers.Environment) return;
            var contact = c.GetContact(0);
            contactThisStep = true;
            contactPoint = contact.point;
            contactNormal = contact.normal;
        }

        void OnCrashed(CrashInfo info) => ApplyDeformation(info.Severity);

        void OnRunStarted() => RestoreShape();

        // ------------------------------------------------------------------ per step

        void FixedUpdate()
        {
            if (!Resolve()) return;
            bool crashed = controller.IsCrashed;
            if (wasCrashed && !crashed) RestoreShape();     // respawn
            wasCrashed = crashed;

            if (sparks != null && contactThisStep)
            {
                Vector3 v = controller.Velocity;
                float speed = v.magnitude;
                if (speed > sparkMinSpeedMs)
                {
                    float rate01 = Mathf.Clamp01((speed - sparkMinSpeedMs) / Mathf.Max(0.1f, sparkFullSpeedMs - sparkMinSpeedMs));
                    emitAccumulator += sparksPerSecond * rate01 * Time.fixedDeltaTime;
                    int count = Mathf.FloorToInt(emitAccumulator);
                    if (count > 0)
                    {
                        emitAccumulator -= count;
                        Vector3 back = -v / speed;
                        Vector3 side = Vector3.Cross(contactNormal, back);
                        for (int i = 0; i < count; i++)
                        {
                            float spread = Random.Range(-0.6f, 0.6f);
                            Vector3 dir = (back + side * spread + contactNormal * Random.Range(0.1f, 0.4f)).normalized;
                            emit.position = contactPoint;
                            emit.velocity = dir * Random.Range(sparkSpeedMin, sparkSpeedMax) + contactNormal * Random.Range(sparkUpMin, sparkUpMax);
                            emit.startLifetime = Random.Range(sparkLifeMin, sparkLifeMax);
                            emit.startSize = Random.Range(sparkSizeMin, sparkSizeMax);
                            sparks.Emit(emit, 1);
                        }
                    }
                }
            }
            else emitAccumulator = 0f;
            contactThisStep = false;
        }

        // ------------------------------------------------------------------ deformation

        /// <summary>Squashes and tilts the fairing parts by the severity (0..1). Idempotent: always relative to the pristine shape.</summary>
        public void ApplyDeformation(float severity)
        {
            if (!Resolve()) return;
            float sev = Mathf.Clamp01(severity);
            AppliedSeverity = sev;
            deformed = sev > 0f;
            for (int i = 0; i < partCount; i++)
            {
                var t = parts[i];
                if (t == null) continue;
                float weight = 1f - 0.12f * i;                      // the fairing takes the most, the bars the least
                float sx = i % 2 == 0 ? 1f : -1f;                   // alternate the tilt direction per part
                float k = sev * weight;
                var s = partScale[i];
                t.localScale = new Vector3(s.x * (1f - maxDeformation * 0.5f * k), s.y * (1f - maxDeformation * k), s.z * (1f - maxDeformation * 0.7f * k));
                t.localRotation = partRot[i] * Quaternion.Euler(maxTiltDeg * k * 0.6f, 0f, maxTiltDeg * k * sx);
                t.localPosition = partPos[i] + new Vector3(0f, -maxShiftM * k, -maxShiftM * 0.5f * k);
            }
        }

        public void RestoreShape()
        {
            deformed = false;
            AppliedSeverity = 0f;
            for (int i = 0; i < partCount; i++)
            {
                var t = parts[i];
                if (t == null) continue;
                t.localScale = partScale[i];
                t.localRotation = partRot[i];
                t.localPosition = partPos[i];
            }
        }
    }
}
