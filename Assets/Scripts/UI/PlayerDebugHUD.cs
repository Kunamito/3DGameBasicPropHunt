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
        bool _menuOpen;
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

        void OnEnable() => input.MenuPressed += ToggleMenu;
        void OnDisable() => input.MenuPressed -= ToggleMenu;

        void ToggleMenu()
        {
            if (input.IsRebinding) return;
            _menuOpen = !_menuOpen;
            if (cameraRig != null) cameraRig.SetCursorLock(!_menuOpen);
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
                GUI.Label(new Rect(10, Screen.height - 30, 600, 24),
                    $"[{input.GetBindingLabel(input.MenuAction, pad)}] Controls / rebinding", _label);
                return;
            }

            DrawMenu();
        }

        void DrawMenu()
        {
            float w = 560, h = 430;
            Rect r = new Rect((Screen.width - w) / 2f, (Screen.height - h) / 2f, w, h);
            GUI.Box(r, "CONTROLS  (click a binding, then press the new key / button - Esc cancels)", _box);

            InputAction_Row(r, 0, "Jump", input.JumpAction);
            InputAction_Row(r, 1, "Sprint", input.SprintAction);
            InputAction_Row(r, 2, "Crouch / Slide", input.CrouchAction);
            InputAction_Row(r, 3, "Dash", input.DashAction);
            InputAction_Row(r, 4, "Interact", input.InteractAction);
            InputAction_Row(r, 5, "Throw", input.ThrowAction);
            InputAction_Row(r, 6, "Walk toggle", input.WalkToggleAction);
            InputAction_Row(r, 7, "Morph", input.ChangePropAction);

            float y = r.y + 50 + 8 * 34 + 10;
            GUI.Label(new Rect(r.x + 15, y, 200, 24), $"Mouse sensitivity {input.mouseSensitivity:0.00}", _label);
            input.mouseSensitivity = GUI.HorizontalSlider(new Rect(r.x + 230, y + 8, 200, 20), input.mouseSensitivity, 0.02f, 0.5f);
            y += 30;
            input.invertY = GUI.Toggle(new Rect(r.x + 15, y, 200, 24), input.invertY, " Invert Y");
            if (GUI.Button(new Rect(r.x + w - 175, y, 160, 28), "Reset to defaults")) input.ResetBindings();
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
