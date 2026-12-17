using PropHunt.Hunt;
using PropHunt.Input;
using PropHunt.Net;
using PropHunt.Player;
using PropHunt.Sound;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.Ui
{
    /// <summary>True while a menu takes the mouse: gameplay actions (shooting, grenades...) are ignored.</summary>
    public static class UiBlock
    {
        public static bool Active => PauseMenu.IsOpen || PlayerDebugHUD.MenuOpen;
    }

    /// <summary>
    /// Skill 42 - pause menu ([Esc] / Select): resume, controls (rebinding), graphics quality,
    /// camera options, leave the game, quit.
    /// Solo / offline the game is frozen (Time.timeScale = 0); online the world keeps running.
    /// Added at runtime on the local player by the game manager.
    /// </summary>
    [RequireComponent(typeof(PlayerInputReader))]
    public class PauseMenu : MonoBehaviour
    {
        static PauseMenu _open;
        public static bool IsOpen => _open != null && _open.isActiveAndEnabled;

        PlayerInputReader _input;
        GUIStyle _title, _button, _label, _small;
        bool _frozeTime;
        bool _confirmLeave;

        void Awake() => _input = GetComponent<PlayerInputReader>();

        void OnEnable() => _input.PausePressed += Toggle;

        void OnDisable()
        {
            _input.PausePressed -= Toggle;
            if (_open == this) Close();
        }

        void OnDestroy()
        {
            if (_frozeTime) Time.timeScale = 1f;
        }

        void Toggle()
        {
            if (_input.IsRebinding) return;
            if (PlayerDebugHUD.MenuOpen)
            {
                PlayerDebugHUD.CloseControls(); // Esc closes the controls menu first
                return;
            }
            if (IsOpen) Close();
            else Open();
        }

        void Open()
        {
            _open = this;
            _confirmLeave = false;
            var game = PropHuntGameManager.Instance;
            bool online = game != null && game.OnlineSession;
            if (!online)
            {
                Time.timeScale = 0f;
                _frozeTime = true;
            }
            SetCursor(false);
        }

        void Close()
        {
            if (_open == this) _open = null;
            if (_frozeTime)
            {
                Time.timeScale = 1f;
                _frozeTime = false;
            }
            // Lock the cursor again only while playing (the role menu / end screen need it)
            var game = PropHuntGameManager.Instance;
            bool playing = game == null || game.Phase == RoundPhase.Hiding || game.Phase == RoundPhase.Hunting;
            if (playing && !PlayerDebugHUD.MenuOpen) SetCursor(true);
        }

        static void SetCursor(bool locked)
        {
            var rig = FindAnyObjectByType<ThirdPersonCamera>();
            if (rig != null) rig.SetCursorLock(locked);
            else
            {
                Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
                Cursor.visible = !locked;
            }
        }

        void Update()
        {
            // Keep the cursor free while paused (other scripts may lock it)
            if (IsOpen && _open == this && Cursor.lockState != CursorLockMode.None) SetCursor(false);
        }

        void InitStyles()
        {
            if (_title != null) return;
            _title = new GUIStyle(GUI.skin.label) { fontSize = 44, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
            _button = new GUIStyle(GUI.skin.button) { fontSize = 20, richText = true };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, richText = true };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 14, alignment = TextAnchor.MiddleLeft };
        }

        void OnGUI()
        {
            if (_open != this) return;
            if (PlayerDebugHUD.MenuOpen) return; // the controls menu is drawn instead
            InitStyles();
            GUI.depth = -50;

            float w = Screen.width, h = Screen.height;
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(new Rect(0, 0, w, h), Texture2D.whiteTexture);
            GUI.color = old;

            // Shrink the whole menu on small windows so every button fits (Unity resets the matrix each OnGUI)
            float ui = Mathf.Min(1f, h / 820f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
            w /= ui;
            h /= ui;

            var game = PropHuntGameManager.Instance;
            bool online = game != null && game.OnlineSession;
            float bw = 320, bh = 48, gap = 12;
            float x = (w - bw) / 2f, y = h * 0.14f;

            GUI.Label(new Rect(0, y, w, 60), "PAUSED", _title);
            GUI.Label(new Rect(0, y + 58, w, 24),
                online ? "<color=#bbbbbb>Online game: the round keeps running</color>" : "<color=#bbbbbb>The game is frozen</color>", _label);
            y += 100;

            if (_confirmLeave)
            {
                GUI.Label(new Rect(0, y, w, 30), "Leave the game and go back to the main menu?", _label);
                y += 40;
                if (GUI.Button(new Rect(x, y, bw, bh), "Yes, leave", _button)) LeaveGame();
                y += bh + gap;
                if (GUI.Button(new Rect(x, y, bw, bh), "No", _button)) _confirmLeave = false;
                return;
            }

            if (GUI.Button(new Rect(x, y, bw, bh), "Resume", _button)) Close();
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, bw, bh), "Controls", _button)) PlayerDebugHUD.OpenControls();
            y += bh + gap;

            var rig = FindAnyObjectByType<ThirdPersonCamera>();
            if (rig != null)
            {
                string view = rig.FirstPerson ? "First person" : "Third person";
                if (GUI.Button(new Rect(x, y, bw, bh), $"Camera: <b>{view}</b>", _button)) rig.ToggleView();
                y += bh + gap;
            }

            if (GraphicsQuality.Instance != null)
            {
                string q = GraphicsQuality.IsHigh ? "High" : "Low";
                if (GUI.Button(new Rect(x, y, bw, bh), $"Graphics: <b>{q}</b>", _button)) GraphicsQuality.Toggle();
                y += bh + gap;
            }

            // Volumes (AudioMixer groups, see GameAudio)
            GameAudio.Master = VolumeSlider(x, ref y, bw, "Master", GameAudio.Master);
            GameAudio.Music = VolumeSlider(x, ref y, bw, "Music", GameAudio.Music);
            GameAudio.Effects = VolumeSlider(x, ref y, bw, "Effects", GameAudio.Effects);
            y += 8;

            if (GUI.Button(new Rect(x, y, bw, bh), "Leave game", _button)) _confirmLeave = true;
            y += bh + gap;
            if (GUI.Button(new Rect(x, y, bw, bh), "Quit to desktop", _button)) Quit();

            string key = _input.GetBindingLabel(_input.PauseAction, _input.CurrentDevice == "Gamepad");
            GUI.Label(new Rect(0, h - 40, w, 24), $"<color=#bbbbbb>[{key}] resume</color>", _label);
        }

        float VolumeSlider(float x, ref float y, float bw, string label, float value)
        {
            GUI.Label(new Rect(x, y, 110, 22), $"{label}  {Mathf.RoundToInt(value * 100)}%", _small);
            float result = GUI.HorizontalSlider(new Rect(x + 120, y + 6, bw - 120, 20), value, 0f, 1f);
            y += 28;
            return Mathf.Approximately(result, value) ? value : result;
        }

        void LeaveGame()
        {
            Close();
            if (MultiplayerManager.Instance != null) MultiplayerManager.Instance.RequestLeave();
            else if (SceneManager.sceneCountInBuildSettings > 0) SceneManager.LoadScene(0);
        }

        static void Quit()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
