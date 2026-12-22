using NoHesi.Core;
using NoHesi.Core.Audio;
using NoHesi.Core.Traffic;
using NoHesi.Traffic;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Traffic soundscape: a 2D hum bed from how many vehicles are near and how fast they go, a pool of
    /// 3D engine drones (doppler on) assigned to the nearest vehicles, pass-by whooshes when a vehicle crosses
    /// the bike within a lateral window at high relative speed, and an occasional horn from the driver on
    /// RunEvents.NearMiss (which names the vehicle, and whooshes itself only if its crossing did not already).
    /// Works without a TrafficManager (silent bed). Model: <see cref="TrafficAudioModel"/>.
    /// </summary>
    public sealed class WorldAudio : MonoBehaviour
    {
        [Header("Levels")]
        [Tooltip("Traffic hum bed level before the Environment channel.")] public float humGain = 0.6f;
        [Tooltip("Per-vehicle drone level before 3D attenuation.")] public float droneGain = 0.45f;
        [Tooltip("Pass-by whoosh level.")] public float whooshGain = 0.8f;
        [Tooltip("Horn level (3D, at the vehicle).")] public float hornGain = 0.7f;
        [Tooltip("Chance (0..1) a near miss makes the other driver honk.")] [Range(0f, 1f)] public float hornChance = 0.35f;
        [Tooltip("Minimum seconds between horns.")] public float hornCooldownS = 2.5f;
        [Tooltip("Doppler level on the horn, which stays with the vehicle that honks.")] public float hornDoppler = 1f;
        [Tooltip("Minimum seconds between whooshes of different vehicles (one vehicle has its own passCooldownS). Short: splitting lanes passes one on each side almost at once.")] public float whooshCooldownS = 0.05f;
        [Tooltip("Whooshes that can overlap, each with its own side and pitch.")] [Range(1, 8)] public int whooshVoices = 4;
        [Tooltip("Seconds a whoosh takes to sweep from near the centre out to the side of the passed vehicle (design §14: stereo sweep).")] public float whooshSweepS = 0.2f;

        [Header("Drones")]
        [Tooltip("Number of pooled 3D drone sources (design: the 8 nearest vehicles).")] public int dronePoolSize = 8;
        [Tooltip("Drone source minimum distance (m): full level inside it.")] public float droneMinDistanceM = 4f;
        [Tooltip("Drone source maximum distance (m).")] public float droneMaxDistanceM = 90f;
        [Tooltip("Doppler level on the drones (design: on).")] public float droneDoppler = 1f;
        [Tooltip("Drone gain smoothing when a slot is (re)assigned (1/s).")] public float droneFade = 8f;
        [Tooltip("Vehicles further than this from the bike are not tracked for pass-bys (m).")] public float trackRadiusM = 60f;

        [Header("Model")]
        public TrafficAudioTuning tuning = new TrafficAudioTuning();

        const int MaxTracked = 64;

        TrafficManager traffic;
        IPlayerMotorcycle player;
        TrafficAudioModel model;
        AudioSource humSrc, hornSrc;
        OneShotPool whooshes;
        float[] whooshPan, whooshAge;
        TrafficVehicle hornVehicle;
        int hornSettle;
        float hornLeft;
        AudioClip whooshClip, hornClip;
        AudioSource[] drones;
        int[] droneVehicleId, droneSettle;
        float[] droneTargetGain;
        int[] nearestIndex;
        float[] nearestDist;
        float whooshCooldown, hornCooldown;
        NoiseRng rng = new NoiseRng(99);
        bool built;

        public TrafficAudioModel Model => model;
        public AudioSource HumSource => humSrc;
        public float LastWhooshGain { get; private set; }
        public int WhooshesPlayed { get; private set; }
        public int HornsPlayed { get; private set; }
        public AudioSource HornSource => hornSrc;
        public OneShotPool Whooshes => whooshes;
        public int ActiveDrones { get; private set; }

        void Awake() { Build(); }

        void OnEnable()
        {
            RunEvents.NearMiss += OnNearMiss;
            ProceduralAudio.ClipsRestored += FetchAndPlay;
            Resolve();
            FetchAndPlay();
        }

        void FetchAndPlay()
        {
            whooshClip = ProceduralAudio.Whoosh();
            hornClip = ProceduralAudio.Horn();
            AudioSourceFactory.PlayLoop(humSrc, ProceduralAudio.TrafficHum());
            var drone = ProceduralAudio.VehicleDrone();
            for (int i = 0; i < drones.Length; i++) AudioSourceFactory.PlayLoop(drones[i], drone);
        }

        void OnDisable()
        {
            RunEvents.NearMiss -= OnNearMiss;
            ProceduralAudio.ClipsRestored -= FetchAndPlay;
            hornVehicle = null;
            AudioSourceFactory.Stop(humSrc);
            if (drones != null) for (int i = 0; i < drones.Length; i++) AudioSourceFactory.Stop(drones[i]);
        }

        void Build()
        {
            if (built) return;
            built = true;
            model = new TrafficAudioModel(MaxTracked, tuning.ToSettings());
            humSrc = MuffledSource.Attach(AudioSourceFactory.Create(transform, "TrafficHum", null, true, 0f, priority: AudioSourceFactory.PriorityBed));
            whooshes = new OneShotPool(transform, "PassBy", whooshVoices);
            whooshPan = new float[whooshes.Count];
            whooshAge = new float[whooshes.Count];
            hornSrc = MuffledSource.Attach(AudioSourceFactory.Create(transform, "Horn", null, false, 1f, 3f, 80f, 0f));
            int n = Mathf.Clamp(dronePoolSize, 1, 32);
            drones = new AudioSource[n];
            droneVehicleId = new int[n];
            droneSettle = new int[n];
            droneTargetGain = new float[n];
            nearestIndex = new int[n];
            nearestDist = new float[n];
            for (int i = 0; i < n; i++)
            {
                drones[i] = MuffledSource.Attach(AudioSourceFactory.Create(transform, "Drone" + i, null, true, 1f, droneMinDistanceM, droneMaxDistanceM, droneDoppler, AudioSourceFactory.PriorityTraffic));
                droneVehicleId[i] = -1;
            }
        }

        void Resolve()
        {
            if (traffic == null) traffic = GameServices.Get<TrafficManager>();
            if (player == null) player = GameServices.Player;
        }

        void OnNearMiss(NearMissInfo info)
        {
            // The event comes when the bike has cleared the vehicle, a third of a second after it drew level with a car at
            // 10 m/s: by then another one may be nearer, so the vehicle is taken from the event and not looked for.
            TrafficVehicle v = info.SideSign != 0f ? FindVehicle(info.VehicleId) : null;
            if (v == null || !model.PassedRecently(v.Id))
            {
                float rel = Mathf.InverseLerp(5f, 40f, Mathf.Abs(info.ClosingSpeedMs));
                PlayWhoosh(0.4f + 0.6f * rel, info.SideSign * 0.7f, Mathf.Lerp(0.9f, 1.25f, rel));
                if (v != null) model.MarkPassed(v.Id);
            }
            if (v != null && hornCooldown <= 0f && hornClip != null && rng.Next01() < hornChance) Honk(v);
        }

        void Honk(TrafficVehicle v)
        {
            hornCooldown = hornCooldownS;
            hornVehicle = v;
            hornSettle = 2;
            AudioSourceFactory.Follow(hornSrc, v.transform.position, hornDoppler, ref hornSettle);
            hornSrc.pitch = rng.Range(0.9f, 1.1f);
            hornLeft = hornClip.length / hornSrc.pitch;
            hornSrc.PlayOneShot(hornClip, hornGain * AudioMix.Level(AudioChannel.Effects));
            HornsPlayed++;
        }

        TrafficVehicle FindVehicle(int id)
        {
            if (traffic == null) return null;
            var active = traffic.Active;
            for (int i = 0; i < active.Count; i++) if (active[i] != null && active[i].Id == id && active[i].IsActive) return active[i];
            return null;
        }

        void PlayWhoosh(float gain, float pan, float pitch)
        {
            if (whooshCooldown > 0f || whooshClip == null) return;
            whooshCooldown = whooshCooldownS;
            LastWhooshGain = Mathf.Clamp01(gain) * whooshGain;
            whooshes.Play(whooshClip, LastWhooshGain * AudioMix.Level(AudioChannel.Effects), pitch, pan * SweepFrom);
            whooshPan[whooshes.LastIndex] = pan;
            whooshAge[whooshes.LastIndex] = 0f;
            WhooshesPlayed++;
        }

        /// <summary>Fraction of its final pan a whoosh starts at.</summary>
        const float SweepFrom = 0.25f;

        /// <summary>One-shots that move: whooshes sweep out to their side, the horn rides on with the vehicle that sounds it.</summary>
        void StepOneShots(float dt)
        {
            for (int i = 0; i < whooshAge.Length; i++)
            {
                if (whooshAge[i] >= whooshSweepS) continue;
                whooshAge[i] += dt;
                whooshes.Voice(i).panStereo = whooshPan[i] * Mathf.Lerp(SweepFrom, 1f, whooshAge[i] / Mathf.Max(0.01f, whooshSweepS));
            }
            if (hornVehicle == null) return;
            hornLeft -= dt;
            if (hornLeft <= 0f || !hornVehicle.IsActive) { hornVehicle = null; return; }
            AudioSourceFactory.Follow(hornSrc, hornVehicle.transform.position, hornDoppler, ref hornSettle);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (whooshCooldown > 0f) whooshCooldown -= dt;
            if (hornCooldown > 0f) hornCooldown -= dt;
            StepOneShots(dt);
            Resolve();
            float env = AudioMix.EnvironmentLevel;

            if (traffic == null || player == null || player.Transform == null)
            {
                model.BeginFrame(dt);
                model.EndFrame(0, 0f, dt);
                humSrc.volume = Mathf.Clamp01(model.HumGain * humGain * env);
                for (int i = 0; i < drones.Length; i++) { droneVehicleId[i] = -1; drones[i].volume = 0f; }
                ActiveDrones = 0;
                return;
            }

            var active = traffic.Active;
            Vector3 bikePos = player.Transform.position;
            // Level axes: the bike's own lean and pitch would shorten the lateral distance and mix height into it.
            Vector3 fwd = Vector3.ProjectOnPlane(player.Transform.forward, Vector3.up);
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 bikeVel = player.Velocity;
            float humRadius = model.Config.HumRadiusM;
            int nearby = 0; float speedSum = 0f;
            int poolN = drones.Length;
            for (int i = 0; i < poolN; i++) { nearestIndex[i] = -1; nearestDist[i] = float.MaxValue; }

            model.BeginFrame(dt);
            int count = active.Count;
            for (int i = 0; i < count; i++)
            {
                var v = active[i];
                if (v == null || !v.IsActive) continue;
                Vector3 d = v.transform.position - bikePos;
                float dist = d.magnitude;
                if (dist < humRadius) { nearby++; speedSum += Mathf.Abs(v.SpeedMs); }
                InsertNearest(i, dist);
                if (dist < trackRadiusM)
                {
                    var tracked = new TrafficAudioModel.Tracked
                    {
                        Id = v.Id,
                        Longitudinal = Vector3.Dot(d, fwd),
                        Lateral = Vector3.Dot(d, right),
                        RelativeSpeedMs = Vector3.Dot(v.Velocity - bikeVel, fwd),
                    };
                    var pass = model.Track(tracked);
                    if (pass.Fired) PlayWhoosh(pass.Gain, pass.Pan, pass.Pitch);
                }
            }
            model.EndFrame(nearby, nearby > 0 ? speedSum / nearby : 0f, dt);
            humSrc.volume = Mathf.Clamp01(model.HumGain * humGain * env);
            humSrc.pitch = model.HumPitch;

            AssignDrones(active, env, dt);
        }

        void InsertNearest(int vehicleIndex, float dist)
        {
            int n = nearestIndex.Length;
            if (dist >= nearestDist[n - 1]) return;
            int pos = n - 1;
            while (pos > 0 && nearestDist[pos - 1] > dist) { nearestDist[pos] = nearestDist[pos - 1]; nearestIndex[pos] = nearestIndex[pos - 1]; pos--; }
            nearestDist[pos] = dist; nearestIndex[pos] = vehicleIndex;
        }

        void AssignDrones(System.Collections.Generic.IReadOnlyList<TrafficVehicle> active, float env, float dt)
        {
            int poolN = drones.Length;
            // 1. Keep slots whose vehicle is still among the nearest; free the others (fade out).
            for (int s = 0; s < poolN; s++)
            {
                int id = droneVehicleId[s];
                if (id < 0) continue;
                bool still = false;
                for (int k = 0; k < poolN; k++) if (nearestIndex[k] >= 0 && active[nearestIndex[k]].Id == id) { still = true; break; }
                if (!still) { droneVehicleId[s] = -1; droneTargetGain[s] = 0f; }
            }
            // 2. Give each nearest vehicle without a slot a free one.
            for (int k = 0; k < poolN; k++)
            {
                int vi = nearestIndex[k];
                if (vi < 0) continue;
                int id = active[vi].Id;
                bool has = false;
                for (int s = 0; s < poolN; s++) if (droneVehicleId[s] == id) { has = true; break; }
                if (has) continue;
                for (int s = 0; s < poolN; s++)
                {
                    if (droneVehicleId[s] >= 0 || drones[s].volume > 0.01f) continue;
                    droneVehicleId[s] = id;
                    droneSettle[s] = 2;
                    break;
                }
            }
            // 3. Drive every slot from its vehicle.
            int activeDrones = 0;
            for (int s = 0; s < poolN; s++)
            {
                var src = drones[s];
                int id = droneVehicleId[s];
                TrafficVehicle v = null;
                if (id >= 0)
                {
                    for (int k = 0; k < poolN; k++) { int vi = nearestIndex[k]; if (vi >= 0 && active[vi].Id == id) { v = active[vi]; break; } }
                }
                if (v != null)
                {
                    activeDrones++;
                    var kind = v.Archetype.Class == VehicleClass.Bike ? TrafficAudioModel.VehicleKind.Bike : (v.Archetype.Class == VehicleClass.Truck ? TrafficAudioModel.VehicleKind.Truck : TrafficAudioModel.VehicleKind.Car);
                    AudioSourceFactory.Follow(src, v.transform.position, droneDoppler, ref droneSettle[s]);
                    src.pitch = Mathf.Clamp(model.DronePitch(v.SpeedMs, kind), 0.1f, 3f);
                    droneTargetGain[s] = model.DroneGain(kind, v.SpeedMs) * droneGain;
                }
                else droneTargetGain[s] = 0f;
                float target = Mathf.Clamp01(droneTargetGain[s] * env);
                src.volume = Mathf.Lerp(src.volume, target, 1f - Mathf.Exp(-droneFade * dt));
            }
            ActiveDrones = activeDrones;
        }
    }
}
