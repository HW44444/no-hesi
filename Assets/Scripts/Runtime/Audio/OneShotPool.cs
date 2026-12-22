using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// A few AudioSources used in turn for one kind of one-shot. Pitch and pan belong to the AudioSource and act on
    /// everything still sounding on it, so a second PlayOneShot on the same source would bend the first one's tail to
    /// its own pitch and side. Allocation-free after construction.
    /// </summary>
    public sealed class OneShotPool
    {
        readonly AudioSource[] voices;
        int next;

        public OneShotPool(Transform parent, string name, int count, float spatialBlend = 0f, float minDistance = 2f, float maxDistance = 80f, int priority = AudioSourceFactory.PriorityEffect)
        {
            voices = new AudioSource[Mathf.Clamp(count, 1, 8)];
            for (int i = 0; i < voices.Length; i++)
                voices[i] = MuffledSource.Attach(AudioSourceFactory.Create(parent, name + i, null, false, spatialBlend, minDistance, maxDistance, 0f, priority));
        }

        public int Count => voices.Length;
        public AudioSource Voice(int index) => voices[index];
        /// <summary>Index of the voice the last <see cref="Play"/> used (-1 before the first).</summary>
        public int LastIndex { get; private set; } = -1;

        /// <summary>Plays a clip on the voice that has been idle longest. Returns it, or null without a clip.</summary>
        public AudioSource Play(AudioClip clip, float volume, float pitch = 1f, float pan = 0f)
        {
            if (clip == null) return null;
            LastIndex = next;
            var src = voices[next];
            next = (next + 1) % voices.Length;
            src.pitch = Mathf.Clamp(pitch, 0.05f, 3f);
            src.panStereo = Mathf.Clamp(pan, -1f, 1f);
            src.PlayOneShot(clip, Mathf.Clamp01(volume));
            return src;
        }
    }
}
