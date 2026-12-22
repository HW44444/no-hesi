using System;
using NoHesi.Core;
using NoHesi.Police;
using UnityEngine;
using UnityEngine.UIElements;

namespace NoHesi.UI
{
    /// <summary>
    /// Pause menu (design §13.2): Resume / Restart / Settings / Quit to menu. Follows the RunDirector's
    /// pause state (<see cref="RunDirector.PauseChanged"/>), which the director toggles from
    /// <c>RiderInput.Pause</c>; without a director this component watches the input itself and drives
    /// <c>Time.timeScale</c>. Keyboard and gamepad navigable through <see cref="UiNavigation"/> (focus ring);
    /// destructive actions ask for a second press.
    /// </summary>
    [DefaultExecutionOrder(410)]
    public sealed class PauseMenuController : MonoBehaviour
    {
        [Header("Scenes")]
        [Tooltip("Scene loaded by 'Quit to menu'.")] public string mainMenuSceneName = UiScenes.MainMenu;

        [Header("Behaviour")]
        [Tooltip("Without a RunDirector, toggle Time.timeScale from RiderInput.Pause here.")] public bool handleInputWithoutDirector = true;
        [Tooltip("Restart and Quit need a second press to confirm.")] public bool confirmDestructive = true;
        [Tooltip("Seconds before a pending confirmation resets (unscaled).")] public float confirmTimeoutS = 3f;
        [Tooltip("Title font size.")] public float titleFontSize = 64f;
        [Tooltip("Button font size.")] public float buttonFontSize = 30f;

        RunDirector director;
        SettingsController settings;
        VisualElement overlay;
        Button restartButton, quitButton;
        UiNavigation.FocusGroup group;
        bool shown;
        bool selfPaused;
        bool prevPauseInput;
        float confirmTimer;
        Button pendingConfirm;
        string pendingOriginalText;
        bool directorHandledPause, tookOverPause;
        AxisButton pauseAxis;           // the Pause action when it is bound to a pad axis (d-pad, trigger)

        public bool IsShown => shown;
        public bool IsPaused => director != null ? director.IsPaused : selfPaused;

        void OnEnable()
        {
            Resolve();
            // Paused by this component (no director) and disabled meanwhile: the game is still frozen, so the menu comes back.
            if (director == null && selfPaused && !shown) ShowMenu();
        }

        void OnDestroy()
        {
            // Never leave the next scene frozen by a pause only this component could have ended.
            if (selfPaused) { selfPaused = false; Time.timeScale = 1f; AudioListener.pause = false; }
        }

        void OnDisable()
        {
            if (shown) HideMenu();      // hands the pause toggle back to the director
            // Forget the director so OnEnable / Update subscribe again: Resolve only subscribes when it finds one anew.
            if (director != null) director.PauseChanged -= OnPauseChanged;
            director = null;
        }

        void Resolve()
        {
            if (director == null)
            {
                director = GameServices.Get<RunDirector>();
                if (director != null)
                {
                    director.PauseChanged += OnPauseChanged;
                    if (director.IsPaused && !shown) ShowMenu();
                }
            }
            if (settings == null)
            {
                settings = GetComponent<SettingsController>();
                if (settings == null) settings = gameObject.AddComponent<SettingsController>();
            }
        }

        void Update()
        {
            if (director == null) Resolve();
            if (director == null && handleInputWithoutDirector)
            {
                var input = GameServices.Input;
                if (input != null)
                {
                    bool p = (selfPaused ? input.Read() : input.Current).Pause;
                    if (p && !prevPauseInput) SetPaused(!selfPaused);
                    prevPauseInput = p;
                }
            }
            if (shown && PauseBindingPressed()) { Resume(); return; }
            if (pendingConfirm != null)
            {
                confirmTimer -= Time.unscaledDeltaTime;
                if (confirmTimer <= 0f) ClearConfirm();
            }
        }

        /// <summary>
        /// The key, button or pad axis bound to Pause closes the menu it opened. UiNavigation's fixed cancel keys (Escape, B,
        /// Start) cover the defaults only; after a rebind the player expects the new key to work both ways. Ignored
        /// while a dialog (Settings) is on top or the menu is still in its input lock-out.
        /// </summary>
        bool PauseBindingPressed()
        {
            if (!(GameServices.Input is LegacyInputSource source) || source.bindings == null) return false;
            var b = source.bindings;
            // Stepped on every frame the menu is up, before any early return, so that its held state stays current.
            bool axisPressed = pauseAxis.Step(b.joyPauseAxis, LegacyInputSource.SafeAxis(b.joyPauseAxis), b.axisButtonThreshold, b.axisButtonHysteresis);
            var ui = UiRoot.Current;
            var nav = ui != null ? ui.Navigation : null;
            if (nav == null || group == null || nav.Active != group || nav.Suspended || !nav.IsArmed(group)) return false;
            return axisPressed || (b.pause != KeyCode.None && Input.GetKeyDown(b.pause)) || (b.joyPause != KeyCode.None && Input.GetKeyDown(b.joyPause));
        }

        // ------------------------------------------------------------------ pause state

        /// <summary>Pauses or resumes through the director when present, else directly.</summary>
        public void SetPaused(bool paused)
        {
            if (director != null) { director.SetPaused(paused); return; }
            if (selfPaused == paused) return;
            selfPaused = paused;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
            OnPauseChanged(paused);
        }

        void OnPauseChanged(bool paused)
        {
            if (paused) ShowMenu(); else HideMenu();
        }

        // ------------------------------------------------------------------ menu

        void ShowMenu()
        {
            var ui = UiRoot.EnsureExists();
            if (ui == null || !ui.IsReady || shown) return;
            overlay = UiStyle.MakeOverlay(UiStyle.Overlay);
            var panel = UiStyle.MakePanel(32f, UiStyle.PanelBgSolid, 12f);
            panel.style.alignItems = Align.Center;
            panel.style.minWidth = 460;
            panel.Add(UiStyle.MakeLabel("PAUSED", titleFontSize, UiStyle.Cyan, FontStyle.Bold, TextAnchor.MiddleCenter));
            var resume = UiStyle.MakeButton("Resume", Resume, buttonFontSize, 340f);
            restartButton = UiStyle.MakeButton("Restart run", () => Confirm(restartButton, Restart), buttonFontSize, 340f);
            var settingsButton = UiStyle.MakeButton("Settings", OpenSettings, buttonFontSize, 340f);
            quitButton = UiStyle.MakeButton("Quit to menu", () => Confirm(quitButton, QuitToMenu), buttonFontSize, 340f);
            panel.Add(resume); panel.Add(restartButton); panel.Add(settingsButton); panel.Add(quitButton);
            overlay.Add(panel);
            ui.MenuLayer.Add(overlay);
            if (ui.Navigation != null)
            {
                group = ui.Navigation.Push("pause", Resume);
                ui.Navigation.Add(group, resume); ui.Navigation.Add(group, restartButton); ui.Navigation.Add(group, settingsButton); ui.Navigation.Add(group, quitButton);
            }
            shown = true;
            pauseAxis.Reset();          // the deflection that opened the menu is not a press in it
            // While the menu is up, UiNavigation owns the pause/cancel keys (so Escape inside Settings closes the
            // dialog instead of resuming the run); the director's own pause toggle is handed back on hide.
            if (director != null && !tookOverPause)
            {
                directorHandledPause = director.handlePause;
                director.handlePause = false;
                tookOverPause = true;
            }
        }

        void HideMenu()
        {
            if (!shown) return;
            shown = false;
            ClearConfirm();
            var ui = UiRoot.Current;
            if (ui != null && ui.Navigation != null && group != null) ui.Navigation.Pop(group);
            group = null;
            if (settings != null && settings.IsVisible) settings.Hide();
            if (overlay != null) overlay.RemoveFromHierarchy();
            overlay = null;
            if (director != null && tookOverPause) { director.handlePause = directorHandledPause; tookOverPause = false; }
        }

        void Confirm(Button b, Action action)
        {
            if (!confirmDestructive) { action(); return; }
            if (pendingConfirm == b) { ClearConfirm(); action(); return; }
            ClearConfirm();
            pendingConfirm = b;
            pendingOriginalText = b.text;
            b.text = "Confirm?";
            b.style.color = UiStyle.Danger;
            confirmTimer = confirmTimeoutS;
        }

        void ClearConfirm()
        {
            if (pendingConfirm == null) return;
            pendingConfirm.text = pendingOriginalText;
            pendingConfirm.style.color = UiStyle.Text;
            pendingConfirm = null;
        }

        public void Resume()
        {
            // Consume the latched one-shot buttons so the director does not see this frame's Pause press as a new toggle.
            var input = GameServices.Input;
            if (input != null) input.Read();
            SetPaused(false);
        }

        public void Restart()
        {
            HideMenu();
            if (director != null) { director.Restart(); return; }
            SetPaused(false);
            UiScenes.TryLoad("");
        }

        public void OpenSettings()
        {
            if (settings == null) Resolve();
            if (settings == null) return;
            settings.Show();
        }

        /// <summary>
        /// Ends the run through the director first (<see cref="RunDirector.EndRunEarly"/>: a run already crashed or caught
        /// keeps that outcome), so RunEvents.RunEnded is raised and the SaveSystem credits the abandoned run (money,
        /// distance, bests) before the scene changes.
        /// </summary>
        public void QuitToMenu()
        {
            HideMenu();
            if (director != null && director.IsRunning) director.EndRunEarly();
            if (director != null) director.SetPaused(false); else SetPaused(false);
            if (!UiScenes.SaveAndLoad(mainMenuSceneName)) SetPaused(false);
        }
    }
}
