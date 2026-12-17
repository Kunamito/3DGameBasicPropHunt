using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using UnityEngine;

namespace PropHunt.Ui
{
    /// <summary>
    /// Very simple IMGUI HUD: player state, interaction prompt, messages and
    /// a controls menu (Tab / Start) to rebind keys and gamepad buttons (feature 15).
    /// </summary>
    public class PlayerDebugHUD : MonoBehaviour
    {
        public PlayerController controller;
        public PlayerInteractor interactor;
        public PlayerInputReader input;
        public ThirdPersonCamera cameraRig;

        static string _message;
        static float _messageUntil;
        static PlayerDebugHUD _active;
        bool _menuOpen;

        /// <summary>True while the controls / rebinding menu of the local player is open.</summary>
        public static bool MenuOpen => _active != null && _active._menuOpen && _active.isActiveAndEnabled;
        GUIStyle _box, _label, _center;

        public static void ShowMessage(string msg, float duration = 2f)
        {
            _message = msg;
            _messageUntil = Time.time + duration;
        }

        void Awake()
        {
            if (controller == null) controller = GetComponent<PlayerController>();
            if (interactor == null) interactor = GetComponent<PlayerInteractor>();
            if (input == null) input = GetComponent<PlayerInputReader>();
            if (cameraRig == null && Camera.main != null) cameraRig = Camera.main.GetComponent<ThirdPersonCamera>();
        }

        void OnEnable()
        {
            _active = this;
            input.MenuPressed += ToggleMenu;
        }

        void OnDisable()
        {
            input.MenuPressed -= ToggleMenu;
            if (_active == this) _active = null;
        }

        void ToggleMenu() => SetMenuOpen(!_menuOpen);

        /// <summary>Opens the controls menu (also used by the pause menu).</summary>
        public static void OpenControls()
        {
            if (_active != null) _active.SetMenuOpen(true);
        }

        public static void CloseControls()
        {
            if (_active != null) _active.SetMenuOpen(false);
        }

        void SetMenuOpen(bool open)
        {
            if (input.IsRebinding || open == _menuOpen) return;
            _menuOpen = open;
            // Back to the game: lock the cursor again unless the pause menu is still shown
            if (cameraRig != null && !PauseMenu.IsOpen) cameraRig.SetCursorLock(!_menuOpen);
        }

        void InitStyles()
        {
            if (_box != null) return;
            _box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, padding = new RectOffset(10, 10, 8, 8) };
            _label = new GUIStyle(GUI.skin.label) { fontSize = 14 };
            _center = new GUIStyle(GUI.skin.label) { fontSize = 18, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
        }

        void OnGUI()
        {
            InitStyles();

            // --- Status panel
            string status =
                $"State : {controller.State}\n" +
                $"Mode  : {controller.Mode}\n" +
                $"Speed : {controller.HorizontalSpeed:0.0} m/s\n" +
                $"Grounded : {controller.IsGrounded}\n" +
                $"Last action : {controller.LastAction}\n" +
                $"Device : {input.CurrentDevice}\n" +
                $"Detection : {interactor.DetectionMode}";
            GUI.Box(new Rect(10, 10, 260, 150), status, _box);

            // --- Crosshair + prompt
            if (Time.frameCount - PropHunt.Ui.PropHuntHUD.CrosshairFrame > 2)
                GUI.Label(new Rect(Screen.width / 2f - 10, Screen.height / 2f - 12, 20, 24), "+", _center);
            bool pad = input.CurrentDevice == "Gamepad";
            if (interactor.Held != null)
            {
                string txt = $"[{input.GetBindingLabel(input.InteractAction, pad)}] Drop   [{input.GetBindingLabel(input.ThrowAction, pad)}] Throw";
                GUI.Label(new Rect(0, Screen.height * 0.62f, Screen.width, 30), txt, _center);
            }
            else if (interactor.Focused != null)
            {
                string txt = $"[{input.GetBindingLabel(input.InteractAction, pad)}] {interactor.Focused.Prompt}";
                GUI.Label(new Rect(0, Screen.height * 0.62f, Screen.width, 30), txt, _center);
            }

            // --- Messages
            if (Time.time < _messageUntil)
                GUI.Label(new Rect(0, 60, Screen.width, 30), _message, _center);

            if (!_menuOpen)
            {
                GUI.Label(new Rect(10, Screen.height - 30, 900, 24),
                    $"[{input.GetBindingLabel(input.MenuAction, pad)}] Controls   [{input.GetBindingLabel(input.PauseAction, pad)}] Pause   " +
                    $"[{input.GetBindingLabel(input.ZoomAction, pad)}] Zoom   [{input.GetBindingLabel(input.CameraViewAction, pad)}] 1st / 3rd person", _label);
                return;
            }

            DrawMenu();
        }

        void DrawMenu()
        {
            // Two columns of bindings: every action of the PlayerInputReader can be rebound
            var rows = new (string label, UnityEngine.InputSystem.InputAction action)[]
            {
                ("Jump", input.JumpAction), ("Sprint", input.SprintAction), ("Crouch / Slide", input.CrouchAction),
                ("Dash", input.DashAction), ("Interact", input.InteractAction), ("Shoot / Throw", input.ThrowAction),
                ("Walk toggle", input.WalkToggleAction), ("Morph", input.ChangePropAction), ("Taunt", input.TauntAction),
                ("Zoom (hold)", input.ZoomAction), ("1st / 3rd person", input.CameraViewAction),
                ("Grenade (hold)", input.ThrowGrenadeAction), ("Next grenade", input.NextGrenadeAction),
                ("Inventory", input.InventoryAction), ("Lock position (prop)", input.LockPropAction),
                ("Watch previous hider", input.ViewPrevHiderAction), ("Watch next hider", input.ViewNextHiderAction),
                ("Back to my player", input.ViewSelfAction), ("Pause", input.PauseAction), ("Controls menu", input.MenuAction),
            };
            int perColumn = (rows.Length + 1) / 2;
            float colW = 560, w = colW * 2 + 20, h = 50 + perColumn * 34 + 90;
            // Shrink on small windows so the whole list fits
            float ui = Mathf.Min(1f, Mathf.Min(Screen.width / (w + 40f), Screen.height / (h + 40f)));
            var oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(ui, ui, 1f));
            Rect r = new Rect((Screen.width / ui - w) / 2f, (Screen.height / ui - h) / 2f, w, h);
            GUI.Box(r, "CONTROLS  (click a binding, then press the new key / button - Esc cancels)", _box);

            for (int i = 0; i < rows.Length; i++)
            {
                Rect col = new Rect(r.x + (i < perColumn ? 0 : colW + 20), r.y, colW, r.height);
                InputAction_Row(col, i % perColumn, rows[i].label, rows[i].action);
            }

            float y = r.y + 50 + perColumn * 34 + 10;
            GUI.Label(new Rect(r.x + 15, y, 200, 24), $"Mouse sensitivity {input.mouseSensitivity:0.00}", _label);
            input.mouseSensitivity = GUI.HorizontalSlider(new Rect(r.x + 230, y + 8, 200, 20), input.mouseSensitivity, 0.02f, 0.5f);
            y += 30;
            input.invertY = GUI.Toggle(new Rect(r.x + 15, y, 200, 24), input.invertY, " Invert Y");
            if (GUI.Button(new Rect(r.x + w - 175, y, 160, 28), "Reset to defaults")) input.ResetBindings();
            if (GUI.Button(new Rect(r.x + w - 345, y, 160, 28), "Close")) SetMenuOpen(false);
            GUI.matrix = oldMatrix;
        }

        void InputAction_Row(Rect r, int i, string label, UnityEngine.InputSystem.InputAction action)
        {
            float y = r.y + 50 + i * 34;
            GUI.Label(new Rect(r.x + 15, y + 4, 150, 24), label, _label);
            string kb = input.IsRebinding ? "..." : input.GetBindingLabel(action, false);
            string gp = input.IsRebinding ? "..." : input.GetBindingLabel(action, true);
            GUI.enabled = !input.IsRebinding;
            if (GUI.Button(new Rect(r.x + 170, y, 175, 28), "Keyboard: " + kb)) input.StartRebind(action, false);
            if (GUI.Button(new Rect(r.x + 355, y, 190, 28), "Gamepad: " + gp)) input.StartRebind(action, true);
            GUI.enabled = true;
        }
    }
}
