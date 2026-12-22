using System;
using System.Collections.Generic;
using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>Fills 'buffer' (mono, 'sampleRate' Hz) with a sound. Core recipes in SynthClips match this signature.</summary>
    public delegate void ClipGenerator(float[] buffer, int sampleRate);

    /// <summary>Names of the standard clips; use these with <see cref="ProceduralAudio.Override"/> to swap in authored audio.</summary>
    public static class AudioClipNames
    {
        public const string EngineLow = "engine_low";
        public const string EngineMid = "engine_mid";
        public const string ExhaustRumble = "engine_rumble";
        public const string Intake = "engine_intake";
        public const string Wind = "wind";
        public const string TyreRoll = "tyre_roll";
        public const string Squeal = "tyre_squeal";
        public const string Hiss = "tyre_hiss";
        public const string Rain = "rain";
        public const string TrafficHum = "traffic_hum";
        public const string VehicleDrone = "vehicle_drone";
        public const string SirenWail = "siren_wail";
        public const string SirenYelp = "siren_yelp";
        public const string Scrape = "scrape";
        public const string Whoosh = "whoosh";
        public const string Impact = "impact";
        public const string GearClack = "gear_clack";
        public const string ExhaustPop = "exhaust_pop";
        public const string SuspensionBump = "suspension_bump";
        public const string BodyThud = "body_thud";
        public const string Horn = "horn";
        public const string UiBlip = "ui_blip";
        public const string UiClick = "ui_click";
        public const string HelmetBoom = "helmet_boom";
        public const string WheelWhirr = "wheel_whirr";
        public const string TyreChirp = "tyre_chirp";
        public const string Thunder = "thunder";
        public const string DropletTick = "droplet_tick";
        /// <summary>Silent loop that keeps the real-time engine generator's AudioSource running (never audible).</summary>
        public const string EngineSynthCarrier = "engine_synth_carrier";
    }

    /// <summary>
    /// Static cache of procedurally generated AudioClips. Every clip is generated once (first request or
    /// <see cref="WarmAll"/>) and reused; nothing is generated per frame. No audio assets exist in the
    /// project, so this is the asset swap point: call <see cref="Override"/> with an authored clip before the
    /// audio components start (or at any time; they re-fetch on enable) to replace a synthesised sound.
    /// Unity restarts its audio system when the output device changes (headphones plugged in, HDMI): every source stops
    /// and script-generated clips may lose their samples. This class then fills the clips again and raises
    /// <see cref="ClipsRestored"/>, on which the audio components fetch their clips and start their loops.
    /// </summary>
    public static class ProceduralAudio
    {
        static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>(32);
        static readonly Dictionary<string, Recipe> recipes = new Dictionary<string, Recipe>(32);
        static readonly Dictionary<string, AudioClip> overrides = new Dictionary<string, AudioClip>(8);
        static int defaultSampleRate = SynthClips.DefaultSampleRate;

        /// <summary>Sample rate used by the standard clips (set before <see cref="WarmAll"/>; 44100 by default).</summary>
        public static int DefaultSampleRate { get => defaultSampleRate; set => defaultSampleRate = Mathf.Clamp(value, 8000, 96000); }

        public static int CachedCount => cache.Count;

        struct Recipe { public ClipGenerator Generator; public int Samples, SampleRate; }

        /// <summary>
        /// Raised on the main thread after the audio device was reset and the generated clips are valid again. All sources
        /// have been stopped by then: fetch the clips and play the loops again.
        /// </summary>
        public static event Action ClipsRestored;

        static bool deviceHooked;

        static void HookDevice()
        {
            if (deviceHooked) return;
            deviceHooked = true;
            AudioSettings.OnAudioConfigurationChanged += _ => RestoreAfterDeviceChange();
        }

        /// <summary>Fills every generated clip again (Unity's audio reset can drop their samples) and tells the components to restart.</summary>
        public static void RestoreAfterDeviceChange()
        {
            var names = new List<string>(cache.Keys);
            foreach (string name in names)
            {
                if (!recipes.TryGetValue(name, out var recipe)) continue;
                var data = Render(recipe);
                var clip = cache[name];
                // Refill in place so that whoever holds the clip keeps a valid one; a clip the reset destroyed is replaced.
                if (clip == null || !clip.SetData(data, 0)) cache[name] = NewClip(name, recipe, data);
            }
            ClipsRestored?.Invoke();
        }

        static float[] Render(in Recipe recipe)
        {
            var data = new float[recipe.Samples];
            recipe.Generator(data, recipe.SampleRate);
            Synth.Clamp(data);
            return data;
        }

        static AudioClip NewClip(string name, in Recipe recipe, float[] data)
        {
            var clip = AudioClip.Create(name, recipe.Samples, 1, recipe.SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }

        /// <summary>Returns the cached clip for 'name', generating a looping mono clip of 'seconds' when missing.</summary>
        public static AudioClip CreateLoop(string name, ClipGenerator generator, float seconds, int sampleRate) => Create(name, generator, seconds, sampleRate);

        /// <summary>Returns the cached clip for 'name', generating a one-shot mono clip of 'seconds' when missing.</summary>
        public static AudioClip CreateOneShot(string name, ClipGenerator generator, float seconds, int sampleRate) => Create(name, generator, seconds, sampleRate);

        static AudioClip Create(string name, ClipGenerator generator, float seconds, int sampleRate)
        {
            if (string.IsNullOrEmpty(name)) throw new ArgumentException("clip name required", nameof(name));
            if (overrides.TryGetValue(name, out var authored) && authored != null) return authored;
            if (cache.TryGetValue(name, out var clip) && clip != null) return clip;
            if (generator == null) throw new ArgumentNullException(nameof(generator));
            sampleRate = Mathf.Clamp(sampleRate, 8000, 96000);
            int samples = Mathf.Max(64, Mathf.RoundToInt(Mathf.Max(0.002f, seconds) * sampleRate));
            HookDevice();
            var recipe = new Recipe { Generator = generator, Samples = samples, SampleRate = sampleRate };
            clip = NewClip(name, recipe, Render(recipe));
            recipes[name] = recipe;
            cache[name] = clip;
            return clip;
        }

        /// <summary>Cached clip by name, or null.</summary>
        public static AudioClip Get(string name)
        {
            if (overrides.TryGetValue(name, out var authored) && authored != null) return authored;
            return cache.TryGetValue(name, out var clip) ? clip : null;
        }

        public static bool TryGet(string name, out AudioClip clip) { clip = Get(name); return clip != null; }

        /// <summary>Asset swap point: 'clip' is returned for 'name' instead of the synthesised one (null removes the override).</summary>
        public static void Override(string name, AudioClip clip)
        {
            if (clip == null) overrides.Remove(name); else overrides[name] = clip;
        }

        /// <summary>Destroys every generated clip (scene teardown / tests). Overrides are kept.</summary>
        public static void Clear()
        {
            foreach (var kv in cache) if (kv.Value != null) UnityEngine.Object.Destroy(kv.Value);
            cache.Clear();
            recipes.Clear();
        }

        // ------------------------------------------------------------------ standard set

        public static AudioClip EngineLow() => CreateLoop(AudioClipNames.EngineLow, SynthClips.EngineLow, 1f, defaultSampleRate);
        public static AudioClip EngineMid() => CreateLoop(AudioClipNames.EngineMid, SynthClips.EngineMid, 1f, defaultSampleRate);
        public static AudioClip ExhaustRumble() => CreateLoop(AudioClipNames.ExhaustRumble, SynthClips.ExhaustRumble, 1f, defaultSampleRate);

        /// <summary>Engine layers rendered at a specific reference fundamental (twins/triples use a lower one). Named "engine_low@120" etc.</summary>
        public static AudioClip EngineLow(float refHz) => IsDefaultRef(refHz) ? EngineLow() : CreateLoop(RefName(AudioClipNames.EngineLow, refHz), (b, sr) => SynthClips.EngineLow(b, sr, refHz), 1f, defaultSampleRate);
        public static AudioClip EngineMid(float refHz) => IsDefaultRef(refHz) ? EngineMid() : CreateLoop(RefName(AudioClipNames.EngineMid, refHz), (b, sr) => SynthClips.EngineMid(b, sr, refHz), 1f, defaultSampleRate);
        public static AudioClip ExhaustRumble(float refHz) => IsDefaultRef(refHz) ? ExhaustRumble() : CreateLoop(RefName(AudioClipNames.ExhaustRumble, refHz), (b, sr) => SynthClips.ExhaustRumble(b, sr, refHz), 1f, defaultSampleRate);

        static bool IsDefaultRef(float refHz) => refHz <= 0f || Mathf.Abs(refHz - SynthClips.EngineRefHz) < 0.5f;
        static string RefName(string baseName, float refHz) => baseName + "@" + Mathf.RoundToInt(refHz).ToString();
        public static AudioClip Intake() => CreateLoop(AudioClipNames.Intake, (b, sr) => SynthClips.IntakeNoise(b, sr), 1.5f, defaultSampleRate);
        public static AudioClip Wind() => CreateLoop(AudioClipNames.Wind, (b, sr) => SynthClips.WindLoop(b, sr), 2f, defaultSampleRate);
        public static AudioClip TyreRoll() => CreateLoop(AudioClipNames.TyreRoll, (b, sr) => SynthClips.TyreRollLoop(b, sr), 2f, defaultSampleRate);
        public static AudioClip Squeal() => CreateLoop(AudioClipNames.Squeal, (b, sr) => SynthClips.SquealLoop(b, sr), 1f, defaultSampleRate);
        public static AudioClip Hiss() => CreateLoop(AudioClipNames.Hiss, (b, sr) => SynthClips.HissLoop(b, sr), 1.5f, defaultSampleRate);
        public static AudioClip Rain() => CreateLoop(AudioClipNames.Rain, (b, sr) => SynthClips.RainLoop(b, sr), 2f, defaultSampleRate);
        public static AudioClip TrafficHum() => CreateLoop(AudioClipNames.TrafficHum, (b, sr) => SynthClips.TrafficHumLoop(b, sr), 3f, defaultSampleRate);
        public static AudioClip VehicleDrone() => CreateLoop(AudioClipNames.VehicleDrone, SynthClips.VehicleDrone, 1f, defaultSampleRate);
        public static AudioClip SirenWail() => CreateLoop(AudioClipNames.SirenWail, SynthClips.SirenWail, 3f, defaultSampleRate);
        public static AudioClip SirenYelp() => CreateLoop(AudioClipNames.SirenYelp, SynthClips.SirenYelp, 0.35f, defaultSampleRate);
        public static AudioClip Scrape() => CreateLoop(AudioClipNames.Scrape, (b, sr) => SynthClips.ScrapeLoop(b, sr), 1.5f, defaultSampleRate);
        public static AudioClip Whoosh() => CreateOneShot(AudioClipNames.Whoosh, (b, sr) => SynthClips.Whoosh(b, sr), 0.5f, defaultSampleRate);
        public static AudioClip Impact() => CreateOneShot(AudioClipNames.Impact, (b, sr) => SynthClips.ImpactThud(b, sr), 0.6f, defaultSampleRate);
        public static AudioClip GearClack() => CreateOneShot(AudioClipNames.GearClack, (b, sr) => SynthClips.GearClack(b, sr), 0.12f, defaultSampleRate);
        public static AudioClip ExhaustPop() => CreateOneShot(AudioClipNames.ExhaustPop, (b, sr) => SynthClips.ExhaustPop(b, sr), 0.15f, defaultSampleRate);
        public static AudioClip SuspensionBump() => CreateOneShot(AudioClipNames.SuspensionBump, (b, sr) => SynthClips.SuspensionBump(b, sr), 0.25f, defaultSampleRate);
        public static AudioClip BodyThud() => CreateOneShot(AudioClipNames.BodyThud, (b, sr) => SynthClips.BodyThud(b, sr), 0.25f, defaultSampleRate);
        public static AudioClip Horn() => CreateOneShot(AudioClipNames.Horn, SynthClips.Horn, 0.4f, defaultSampleRate);
        public static AudioClip UiBlip() => CreateOneShot(AudioClipNames.UiBlip, SynthClips.UiBlip, 0.06f, defaultSampleRate);
        public static AudioClip UiClick() => CreateOneShot(AudioClipNames.UiClick, SynthClips.UiClick, 0.04f, defaultSampleRate);
        public static AudioClip HelmetBoom() => CreateLoop(AudioClipNames.HelmetBoom, (b, sr) => SynthClips.HelmetBoomLoop(b, sr), 2f, defaultSampleRate);
        public static AudioClip WheelWhirr() => CreateLoop(AudioClipNames.WheelWhirr, (b, sr) => SynthClips.WheelWhirrLoop(b, sr), 1.5f, defaultSampleRate);
        public static AudioClip TyreChirp() => CreateOneShot(AudioClipNames.TyreChirp, (b, sr) => SynthClips.TyreChirp(b, sr), 0.14f, defaultSampleRate);
        public static AudioClip Thunder() => CreateOneShot(AudioClipNames.Thunder, (b, sr) => SynthClips.Thunder(b, sr), 4.5f, defaultSampleRate);
        public static AudioClip DropletTick() => CreateOneShot(AudioClipNames.DropletTick, (b, sr) => SynthClips.DropletTick(b, sr), 0.03f, defaultSampleRate);
        public static AudioClip EngineSynthCarrier() => CreateLoop(AudioClipNames.EngineSynthCarrier, (b, sr) => Synth.Fill(b, 0f), 0.25f, defaultSampleRate);

        /// <summary>Generates every standard clip now (call from the bootstrap so gameplay never pays the synthesis cost).</summary>
        public static void WarmAll()
        {
            EngineLow(); EngineMid(); ExhaustRumble(); Intake();
            EngineLow(120f); EngineMid(120f); ExhaustRumble(120f);
            EngineLow(180f); EngineMid(180f); ExhaustRumble(180f);
            Wind(); TyreRoll(); Squeal(); Hiss(); Rain();
            TrafficHum(); VehicleDrone(); SirenWail(); SirenYelp(); Scrape();
            Whoosh(); Impact(); GearClack(); ExhaustPop(); SuspensionBump(); BodyThud(); Horn(); UiBlip(); UiClick();
            HelmetBoom(); WheelWhirr(); TyreChirp();
            Thunder(); DropletTick(); EngineSynthCarrier();
        }
    }

    /// <summary>Creates AudioSources with the project's conventions (no play-on-awake, explicit rolloff, no doppler unless asked).</summary>
    public static class AudioSourceFactory
    {
        // Unity mixes 32 real voices by default and silences the rest by priority (0 = keep, 256 = drop first). With eight
        // drones, the siren pairs and the one-shots the budget can run out; the rider's own bike must never be what is dropped.
        public const int PriorityBike = 0;
        public const int PrioritySiren = 40;
        public const int PriorityBed = 64;
        public const int PriorityEffect = 96;
        public const int PriorityTraffic = 160;

        public static AudioSource Create(Transform parent, string name, AudioClip clip, bool loop, float spatialBlend, float minDistance = 2f, float maxDistance = 80f, float doppler = 0f, int priority = PriorityEffect)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            return Add(go, clip, loop, spatialBlend, minDistance, maxDistance, doppler, priority);
        }

        /// <summary>Adds a source to an existing object (several sources on one object share that object's filters).</summary>
        public static AudioSource Add(GameObject go, AudioClip clip, bool loop, float spatialBlend, float minDistance = 2f, float maxDistance = 80f, float doppler = 0f, int priority = PriorityEffect)
        {
            var src = go.AddComponent<AudioSource>();
            src.priority = Mathf.Clamp(priority, 0, 256);
            src.clip = clip;
            src.loop = loop;
            src.playOnAwake = false;
            src.spatialBlend = Mathf.Clamp01(spatialBlend);
            src.dopplerLevel = Mathf.Max(0f, doppler);
            src.rolloffMode = AudioRolloffMode.Logarithmic;
            src.minDistance = Mathf.Max(0.1f, minDistance);
            src.maxDistance = Mathf.Max(src.minDistance + 0.1f, maxDistance);
            src.spread = 0f;
            // Loops start silent and are driven every frame; one-shot sources keep volume 1 because PlayOneShot scales by it.
            src.volume = loop ? 0f : 1f;
            src.pitch = 1f;
            return src;
        }

        /// <summary>Gives a looping source its clip (when it is not the one it has) and makes sure it plays.</summary>
        public static void PlayLoop(AudioSource src, AudioClip clip)
        {
            SetClip(src, clip);
            EnsurePlaying(src);
        }

        /// <summary>Changes a source's clip only when it differs (assigning stops the source).</summary>
        public static void SetClip(AudioSource src, AudioClip clip)
        {
            if (src != null && src.clip != clip) src.clip = clip;
        }

        /// <summary>
        /// Moves a 3D source to its emitter. Unity takes the doppler velocity from the distance a source moved between two
        /// updates, so a source that has just been handed to another emitter (<paramref name="settle"/> above 0, set by the
        /// caller) is moved with the doppler off for that many frames; otherwise the jump itself is heard as a pitch glitch.
        /// </summary>
        public static void Follow(AudioSource src, Vector3 position, float doppler, ref int settle)
        {
            src.transform.position = position;
            float level = settle > 0 ? 0f : Mathf.Max(0f, doppler);
            if (settle > 0) settle--;
            if (src.dopplerLevel != level) src.dopplerLevel = level;
        }

        /// <summary>Ensures a looping source is playing (idempotent; safe when the clip is null).</summary>
        public static void EnsurePlaying(AudioSource src)
        {
            if (src == null || src.clip == null) return;
            if (!src.isPlaying) src.Play();
        }

        public static void Stop(AudioSource src) { if (src != null && src.isPlaying) src.Stop(); }
    }
}
