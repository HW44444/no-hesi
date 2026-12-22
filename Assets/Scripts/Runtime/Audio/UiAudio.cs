using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.Audio
{
    /// <summary>
    /// Menu sounds (design §14: short sine blips and clicks): a click when a control is activated and a softer blip when
    /// the keyboard / gamepad highlight moves, on the UI channel. One object for the whole game: it survives scene loads,
    /// so the click on RIDE is not cut off by the load it starts, and it ignores the listener pause, because the pause
    /// menu is where most of these sounds play. UiRoot hooks the pointer through <see cref="Attach"/>; UiNavigation calls
    /// <see cref="Click"/> and <see cref="Focus"/> for keys and pads.
    /// </summary>
    public sealed class UiAudio : MonoBehaviour
    {
        [Tooltip("Level of the click on activating a control, before the UI channel.")] [Range(0f, 1f)] public float clickGain = 0.5f;
        [Tooltip("Level of the blip when the highlight moves, before the UI channel.")] [Range(0f, 1f)] public float focusGain = 0.22f;
        [Tooltip("Pitch of the highlight blip.")] [Range(0.5f, 2f)] public float focusPitch = 1f;
        [Tooltip("Shortest time between two UI sounds (s, unscaled): one press never sounds twice.")] public float minIntervalS = 0.03f;

        static UiAudio instance;

        AudioSource source;
        AudioClip clickClip, focusClip;
        float lastPlayed = -1f;

        /// <summary>The live instance (null until the first UI sound or <see cref="Attach"/>).</summary>
        public static UiAudio Instance => instance;
        public AudioSource Source => source;
        public int ClicksPlayed { get; private set; }
        public int FocusPlayed { get; private set; }

        /// <summary>Returns the instance, creating it when needed (null outside play mode).</summary>
        public static UiAudio EnsureExists()
        {
            if (instance != null) return instance;
            if (!Application.isPlaying) return null;
            var go = new GameObject("UiAudio");
            DontDestroyOnLoad(go);
            return go.AddComponent<UiAudio>();
        }

        /// <summary>Clicks for every button and toggle under a UI root that is activated with the pointer.</summary>
        public static void Attach(VisualElement root)
        {
            if (root == null || EnsureExists() == null) return;
            root.UnregisterCallback<ClickEvent>(OnPointerClick, TrickleDown.TrickleDown);
            root.RegisterCallback<ClickEvent>(OnPointerClick, TrickleDown.TrickleDown);
        }

        /// <summary>A control was activated.</summary>
        public static void Click()
        {
            var ui = EnsureExists();
            if (ui != null && ui.Play(ui.clickClip, ui.clickGain, 1f)) ui.ClicksPlayed++;
        }

        /// <summary>The highlight moved (or a slider was nudged).</summary>
        public static void Focus()
        {
            var ui = EnsureExists();
            if (ui != null && ui.Play(ui.focusClip, ui.focusGain, ui.focusPitch)) ui.FocusPlayed++;
        }

        static void OnPointerClick(ClickEvent evt)
        {
            if (!(evt.target is VisualElement e)) return;
            VisualElement control = e as Button ?? e.GetFirstAncestorOfType<Button>();
            if (control == null) control = e as Toggle ?? e.GetFirstAncestorOfType<Toggle>();
            if (control != null && control.enabledInHierarchy) Click();
        }

        void Awake()
        {
            if (instance != null && instance != this) { Destroy(gameObject); return; }
            instance = this;
            source = AudioSourceFactory.Create(transform, "Ui", null, false, 0f, priority: AudioSourceFactory.PriorityBike);
            source.ignoreListenerPause = true;
            source.bypassListenerEffects = true;     // no tunnel reverb on the menu
            FetchClips();
        }

        void OnEnable() { ProceduralAudio.ClipsRestored += FetchClips; }
        void OnDisable() { ProceduralAudio.ClipsRestored -= FetchClips; }
        void OnDestroy() { if (instance == this) instance = null; }

        void FetchClips() { clickClip = ProceduralAudio.UiClick(); focusClip = ProceduralAudio.UiBlip(); }

        bool Play(AudioClip clip, float gain, float pitch)
        {
            float now = Time.unscaledTime;
            if (source == null || clip == null || (lastPlayed >= 0f && now - lastPlayed < minIntervalS)) return false;
            lastPlayed = now;
            source.pitch = pitch;
            source.PlayOneShot(clip, Mathf.Clamp01(gain * AudioMix.Level(AudioChannel.Ui)));
            return true;
        }
    }
}
