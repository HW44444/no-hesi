namespace NoHesi.Core
{
    /// <summary>Tunables of the crash impact shake. Mirrored by the Runtime inspector block (CrashCameraTuning).</summary>
    public struct ImpactShakeSettings
    {
        public float MaxOffsetM;   // camera offset at severity 1 (keep below the collision sphere radius)
        public float MaxRollDeg;   // roll at severity 1
        public float DurationS;    // the shake has died out completely after this long
        public float Hz;           // base frequency

        public static ImpactShakeSettings Default => new ImpactShakeSettings { MaxOffsetM = 0.15f, MaxRollDeg = 3.5f, DurationS = 0.6f, Hz = 9f };
    }

    /// <summary>
    /// Camera shake of a crash (design §8.3: severity drives it first of all). The amplitude is proportional to the
    /// severity and fades out quadratically over DurationS, so it ends at exactly zero. Deterministic, allocation-free.
    /// </summary>
    public sealed class ImpactShakeModel
    {
        ImpactShakeSettings s;
        float severity, time;

        public ImpactShakeModel() : this(ImpactShakeSettings.Default) { }
        public ImpactShakeModel(ImpactShakeSettings settings) { s = settings; }

        public ImpactShakeSettings Settings { get => s; set => s = value; }
        /// <summary>Offset in the camera's own frame (x right, y up; metres).</summary>
        public CamVec3 Offset { get; private set; }
        /// <summary>Extra roll about the view axis (deg).</summary>
        public float RollDeg { get; private set; }
        public float Severity01 => severity;

        /// <summary>Fraction 0..1 of the full amplitude right now.</summary>
        public float Envelope01
        {
            get
            {
                if (s.DurationS <= 0f) return 0f;
                float left = 1f - MathUtil.Clamp01(time / s.DurationS);
                return severity * left * left;
            }
        }

        public void Begin(float severity01) { severity = MathUtil.Clamp01(severity01); time = 0f; Evaluate(); }
        public void End() { severity = 0f; Evaluate(); }

        /// <summary>Advances the shake; dt 0 (paused) holds it.</summary>
        public void Step(float dt) { time += MathUtil.Max(0f, dt); Evaluate(); }

        void Evaluate()
        {
            float a = Envelope01;
            Offset = new CamVec3(a * s.MaxOffsetM * CameraRigMath.ShakeNoise(time, s.Hz, 0.7f), a * s.MaxOffsetM * CameraRigMath.ShakeNoise(time, s.Hz * 1.17f, 2.6f), 0f);
            RollDeg = a * s.MaxRollDeg * CameraRigMath.ShakeNoise(time, s.Hz * 0.83f, 4.1f);
        }
    }
}
