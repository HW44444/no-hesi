using System.Collections.Generic;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Puts the global threat low-pass (design §14: everything but the siren is dulled at threat > 0.7) on a source
    /// that has no filter of its own. PoliceAudio publishes the cutoff through <see cref="ApplyAll"/>; the filter is
    /// switched off while the mix is open, so it costs nothing in normal riding. It sits on the sources, not on the
    /// listener, because the sirens must stay bright and still go through the listener's limiter and tunnel reverb.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    [DisallowMultipleComponent]
    public sealed class MuffledSource : MonoBehaviour
    {
        /// <summary>Cutoffs at and above this (Hz) are inaudible: the filter is off.</summary>
        const float OpenHz = 20000f;
        static readonly List<MuffledSource> live = new List<MuffledSource>(48);

        AudioLowPassFilter filter;

        public AudioLowPassFilter Filter => filter;

        /// <summary>Adds the muffle to a source's object (once; several sources on one object share it).</summary>
        public static AudioSource Attach(AudioSource source)
        {
            if (source != null && source.GetComponent<MuffledSource>() == null) source.gameObject.AddComponent<MuffledSource>();
            return source;
        }

        /// <summary>Sets the cutoff on every muffled source.</summary>
        public static void ApplyAll(float cutoffHz)
        {
            for (int i = 0; i < live.Count; i++) live[i].Apply(cutoffHz);
        }

        void Awake()
        {
            filter = GetComponent<AudioLowPassFilter>();
            if (filter == null) filter = gameObject.AddComponent<AudioLowPassFilter>();
            filter.lowpassResonanceQ = 1f;
        }

        void OnEnable() { live.Add(this); Apply(AudioMix.GlobalLowpassHz); }
        void OnDisable() { live.Remove(this); }

        void Apply(float cutoffHz)
        {
            bool on = cutoffHz < OpenHz;
            if (filter.enabled != on) filter.enabled = on;
            if (on) filter.cutoffFrequency = cutoffHz;
        }
    }
}
