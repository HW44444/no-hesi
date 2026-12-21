using NoHesi.Core.Audio;
using UnityEngine;

namespace NoHesi.Audio
{
    /// <summary>
    /// Streams the Core <see cref="EngineSynth"/> into the audio graph (design §14: the engine is a real-time
    /// OnAudioFilterRead generator). Sits beside an AudioSource that plays a silent carrier loop so Unity runs
    /// the filter; the buffer it hands over is replaced with the synthesised engine. <see cref="EngineAudio"/>
    /// sets the targets from the main thread every frame; the audio thread only reads them.
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public sealed class EngineSynthFilter : MonoBehaviour
    {
        readonly EngineSynth synth = new EngineSynth();
        volatile int sampleRate = 48000;
        volatile bool active;
        long renderedFrames;

        /// <summary>The generator; call SetTargets on it from the main thread.</summary>
        public EngineSynth Synth => synth;
        public EngineCharacter Character { get; private set; } = EngineCharacter.InlineFour;
        /// <summary>Output sample rate the generator renders at.</summary>
        public int SampleRate => sampleRate;
        /// <summary>Frames rendered so far (0 on a host without an audio device).</summary>
        public long RenderedFrames => System.Threading.Interlocked.Read(ref renderedFrames);

        void OnEnable()
        {
            sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
            AudioSettings.OnAudioConfigurationChanged += OnAudioConfigurationChanged;
            active = true;
        }

        void OnDisable()
        {
            active = false;
            AudioSettings.OnAudioConfigurationChanged -= OnAudioConfigurationChanged;
        }

        void OnAudioConfigurationChanged(bool deviceWasChanged)
        {
            sampleRate = Mathf.Max(8000, AudioSettings.outputSampleRate);
        }

        /// <summary>Selects the engine layout (cylinder count, firing order, airbox) for a character.</summary>
        public void SetCharacter(EngineCharacter character)
        {
            Character = character;
            synth.SetVoice(EngineSynth.Voice.For(character));
        }

        /// <summary>Fades the generator to silence (its gains glide to zero over a few milliseconds).</summary>
        public void Mute() => synth.SetTargets(0f, 0f, 0f, 0f, 0f, 9000f);

        // Audio thread. No allocation, no Unity API.
        void OnAudioFilterRead(float[] data, int channels)
        {
            if (!active) return;
            synth.Render(data, channels, sampleRate);
            System.Threading.Interlocked.Add(ref renderedFrames, data.Length / (channels < 1 ? 1 : channels));
        }
    }
}
