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
    /// </summary>
    public static class ProceduralAudio
    {
        static readonly Dictionary<string, AudioClip> cache = new Dictionary<string, AudioClip>(32);
        static readonly Dictionary<string, AudioClip> overrides = new Dictionary<string, AudioClip>(8);
        static int defaultSampleRate = SynthClips.DefaultSampleRate;

        /// <summary>Sample rate used by the standard clips (set before <see cref="WarmAll"/>; 44100 by default).</summary>
        public static int DefaultSampleRate { get => defaultSampleRate; set => defaultSampleRate = Mathf.Clamp(value, 8000, 96000); }

        public static int CachedCount => cache.Count;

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
            var data = new float[samples];
            generator(data, sampleRate);
            Synth.Clamp(data);
            clip = AudioClip.Create(name, samples, 1, sampleRate, false);
            clip.SetData(data, 0);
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
            Whoosh(); Impact(); GearClack(); ExhaustPop(); SuspensionBump(); BodyThud(); Horn(); UiBlip();
            Thunder(); DropletTick(); EngineSynthCarrier();
        }
    }

    /// <summary>Creates AudioSources with the project's conventions (no play-on-awake, explicit rolloff, no doppler unless asked).</summary>
    public static class AudioSourceFactory
    {
        public static AudioSource Create(Transform parent, string name, AudioClip clip, bool loop, float spatialBlend, float minDistance = 2f, float maxDistance = 80f, float doppler = 0f)
        {
            var go = new GameObject(name);
            if (parent != null) go.transform.SetParent(parent, false);
            return Add(go, clip, loop, spatialBlend, minDistance, maxDistance, doppler);
        }

        /// <summary>Adds a source to an existing object (several sources on one object share that object's filters).</summary>
        public static AudioSource Add(GameObject go, AudioClip clip, bool loop, float spatialBlend, float minDistance = 2f, float maxDistance = 80f, float doppler = 0f)
        {
            var src = go.AddComponent<AudioSource>();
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

        /// <summary>Ensures a looping source is playing (idempotent; safe when the clip is null).</summary>
        public static void EnsurePlaying(AudioSource src)
        {
            if (src == null || src.clip == null) return;
            if (!src.isPlaying) src.Play();
        }

        public static void Stop(AudioSource src) { if (src != null && src.isPlaying) src.Stop(); }
    }
}
