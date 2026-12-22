using System;

namespace NoHesi.Core.Audio
{
    /// <summary>
    /// Traffic audio decisions: the hum bed level from how many vehicles are near and how fast they move,
    /// per-vehicle drone pitch/gain from speed and class, and a pass-by detector that fires a whoosh when a
    /// tracked vehicle crosses the player's position within a lateral window at a high relative speed.
    /// Allocation-free: tracking slots are pre-sized by <c>maxTracked</c>.
    /// </summary>
    public sealed class TrafficAudioModel
    {
        [Serializable]
        public struct Settings
        {
            /// <summary>Radius (m) within which vehicles count towards the hum.</summary>
            public float HumRadiusM;
            /// <summary>Vehicles inside the radius that give full hum gain.</summary>
            public int HumFullCount;
            /// <summary>Hum gain cap and the mean vehicle speed (m/s) at which hum pitch reaches its maximum.</summary>
            public float HumMaxGain, HumFullSpeedMs;
            public float HumPitchMin, HumPitchMax;
            /// <summary>Drone pitch at rest and at <see cref="DroneFullSpeedMs"/>, before the class multiplier.</summary>
            public float DronePitchMin, DronePitchMax, DroneFullSpeedMs;
            /// <summary>Pitch multipliers per vehicle class (bike, car, truck).</summary>
            public float BikePitch, CarPitch, TruckPitch;
            /// <summary>Drone gain per class.</summary>
            public float BikeGain, CarGain, TruckGain;
            /// <summary>Pass-by: lateral window (m), minimum relative speed (m/s) and cooldown per vehicle (s).</summary>
            public float PassLateralM, PassMinRelativeMs, PassCooldownS;
            /// <summary>Relative speed (m/s) at which the whoosh gain reaches 1.</summary>
            public float PassFullRelativeMs;
            /// <summary>Lateral distance (m) at and below which a pass is at full gain, and the gain left at the edge of the window.</summary>
            public float PassNearLateralM, PassEdgeGain;
            /// <summary>Smoothing for the hum (1/s).</summary>
            public float Smoothing;

            public static Settings Default => new Settings
            {
                HumRadiusM = 120f,
                HumFullCount = 12,
                HumMaxGain = 0.5f, HumFullSpeedMs = 35f,
                HumPitchMin = 0.8f, HumPitchMax = 1.2f,
                DronePitchMin = 0.7f, DronePitchMax = 1.6f, DroneFullSpeedMs = 45f,
                BikePitch = 2.2f, CarPitch = 1f, TruckPitch = 0.55f,
                BikeGain = 0.5f, CarGain = 0.7f, TruckGain = 1f,
                PassLateralM = 3f, PassMinRelativeMs = 8f, PassCooldownS = 1.5f,
                PassFullRelativeMs = 30f,
                PassNearLateralM = 1.4f, PassEdgeGain = 0.55f,
                Smoothing = 3f,
            };
        }

        public enum VehicleKind { Bike, Car, Truck }

        /// <summary>One tracked vehicle, in the player's frame: longitudinal offset (+ ahead), lateral offset (+ right), relative speed along the road (+ = vehicle moving away).</summary>
        public struct Tracked
        {
            public int Id;
            public float Longitudinal;
            public float Lateral;
            public float RelativeSpeedMs;
        }

        public struct PassBy
        {
            public bool Fired;
            public int VehicleId;
            public float Gain;       // 0..1
            public float Pan;        // -1 left .. +1 right (side the vehicle is on)
            public float Pitch;      // faster = higher
        }

        readonly Settings cfg;
        readonly int[] slotId;
        readonly float[] slotLongitudinal;
        readonly float[] slotCooldown;
        readonly bool[] slotSeen;
        float humGain, humPitch;

        public TrafficAudioModel(int maxTracked) : this(maxTracked, Settings.Default) { }

        public TrafficAudioModel(int maxTracked, Settings settings)
        {
            cfg = settings;
            maxTracked = Math.Max(1, maxTracked);
            slotId = new int[maxTracked];
            slotLongitudinal = new float[maxTracked];
            slotCooldown = new float[maxTracked];
            slotSeen = new bool[maxTracked];
            Reset();
        }

        public Settings Config => cfg;
        public float HumGain => humGain;
        public float HumPitch => humPitch;
        public int Capacity => slotId.Length;

        public void Reset()
        {
            for (int i = 0; i < slotId.Length; i++) { slotId[i] = -1; slotLongitudinal[i] = 0f; slotCooldown[i] = 0f; slotSeen[i] = false; }
            humGain = 0f; humPitch = cfg.HumPitchMin;
        }

        /// <summary>Unsmoothed hum gain for a count of nearby vehicles.</summary>
        public float TargetHumGain(int nearbyCount) => cfg.HumMaxGain * MathUtil.Clamp01(nearbyCount / (float)Math.Max(1, cfg.HumFullCount));

        public float TargetHumPitch(float meanSpeedMs) => MathUtil.Lerp(cfg.HumPitchMin, cfg.HumPitchMax, MathUtil.Clamp01(meanSpeedMs / MathUtil.Max(1f, cfg.HumFullSpeedMs)));

        /// <summary>Drone pitch for a vehicle moving at 'speedMs' of the given kind.</summary>
        public float DronePitch(float speedMs, VehicleKind kind)
        {
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.DroneFullSpeedMs));
            float p = MathUtil.Lerp(cfg.DronePitchMin, cfg.DronePitchMax, x);
            return p * KindPitch(kind);
        }

        public float DroneGain(VehicleKind kind, float speedMs)
        {
            float g = kind == VehicleKind.Bike ? cfg.BikeGain : (kind == VehicleKind.Truck ? cfg.TruckGain : cfg.CarGain);
            float x = MathUtil.Clamp01(MathUtil.Abs(speedMs) / MathUtil.Max(1f, cfg.DroneFullSpeedMs));
            return MathUtil.Clamp01(g * (0.6f + 0.4f * x));
        }

        float KindPitch(VehicleKind kind) => kind == VehicleKind.Bike ? cfg.BikePitch : (kind == VehicleKind.Truck ? cfg.TruckPitch : cfg.CarPitch);

        /// <summary>Begins a tracking frame: slots are marked unseen so stale vehicles can be released.</summary>
        public void BeginFrame(float dt)
        {
            for (int i = 0; i < slotId.Length; i++)
            {
                slotSeen[i] = false;
                if (slotCooldown[i] > 0f) slotCooldown[i] -= dt;
            }
        }

        /// <summary>
        /// Updates a tracked vehicle; returns a pass-by event if the vehicle crossed the player this frame
        /// within the lateral window at a sufficient relative speed. Unknown ids take a free slot (or the
        /// slot of a vehicle not seen this frame).
        /// </summary>
        public PassBy Track(in Tracked v)
        {
            var result = default(PassBy);
            int slot = FindSlot(v.Id);
            if (slot < 0) return result;
            bool known = slotId[slot] == v.Id;
            float prev = slotLongitudinal[slot];
            slotId[slot] = v.Id;
            slotLongitudinal[slot] = v.Longitudinal;
            slotSeen[slot] = true;
            if (!known) return result;

            bool crossed = (prev > 0f && v.Longitudinal <= 0f) || (prev < 0f && v.Longitudinal >= 0f);
            if (!crossed || slotCooldown[slot] > 0f) return result;
            if (MathUtil.Abs(v.Lateral) > cfg.PassLateralM) return result;
            float rel = MathUtil.Abs(v.RelativeSpeedMs);
            if (rel < cfg.PassMinRelativeMs) return result;

            slotCooldown[slot] = cfg.PassCooldownS;
            result.Fired = true;
            result.VehicleId = v.Id;
            // Centre-to-centre distance: skimming a mirror is louder than passing in the next lane.
            float near = MathUtil.Lerp(1f, cfg.PassEdgeGain, MathUtil.InverseLerp(cfg.PassNearLateralM, cfg.PassLateralM, MathUtil.Abs(v.Lateral)));
            result.Gain = MathUtil.Clamp01((MathUtil.InverseLerp(cfg.PassMinRelativeMs, cfg.PassFullRelativeMs, rel) * 0.7f + 0.3f) * near);
            result.Pan = MathUtil.Clamp(v.Lateral / cfg.PassLateralM, -1f, 1f);
            result.Pitch = MathUtil.Lerp(0.8f, 1.3f, MathUtil.InverseLerp(cfg.PassMinRelativeMs, cfg.PassFullRelativeMs, rel));
            return result;
        }

        /// <summary>True while this vehicle's last pass-by is within its cooldown: its whoosh has been played.</summary>
        public bool PassedRecently(int vehicleId)
        {
            for (int i = 0; i < slotId.Length; i++) if (slotId[i] == vehicleId) return slotCooldown[i] > 0f;
            return false;
        }

        /// <summary>Notes that this vehicle's pass was sounded by something else (the near-miss event), so its crossing does not sound again.</summary>
        public void MarkPassed(int vehicleId)
        {
            for (int i = 0; i < slotId.Length; i++) if (slotId[i] == vehicleId) { slotCooldown[i] = cfg.PassCooldownS; return; }
        }

        /// <summary>Ends the frame: smooths the hum from the aggregate counts; releases slots not seen.</summary>
        public void EndFrame(int nearbyCount, float meanSpeedMs, float dt)
        {
            dt = MathUtil.Max(0f, dt);
            for (int i = 0; i < slotId.Length; i++) if (!slotSeen[i]) slotId[i] = -1;
            humGain = MathUtil.Damp(humGain, TargetHumGain(nearbyCount), cfg.Smoothing, dt);
            humPitch = MathUtil.Damp(humPitch, TargetHumPitch(meanSpeedMs), cfg.Smoothing, dt);
        }

        int FindSlot(int id)
        {
            int free = -1;
            for (int i = 0; i < slotId.Length; i++)
            {
                if (slotId[i] == id) return i;
                if (free < 0 && slotId[i] < 0) free = i;
            }
            return free;
        }
    }
}
