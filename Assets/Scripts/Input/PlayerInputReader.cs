using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PropHunt.Input
{
    /// <summary>
    /// Feature 15 - Input System integration.
    /// Builds the action map in code (Keyboard/Mouse + Gamepad), exposes clean values
    /// to the other scripts, tracks the active device and supports runtime rebinding
    /// saved in PlayerPrefs.
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class PlayerInputReader : MonoBehaviour
    {
        const string SaveKey = "PropHunt.InputBindings";

        public InputActionMap Map { get; private set; }

        public InputAction MoveAction { get; private set; }
        public InputAction LookAction { get; private set; }
        public InputAction JumpAction { get; private set; }
        public InputAction SprintAction { get; private set; }
        public InputAction CrouchAction { get; private set; }
        public InputAction DashAction { get; private set; }
        public InputAction InteractAction { get; private set; }
        public InputAction ThrowAction { get; private set; }
        public InputAction WalkToggleAction { get; private set; }
        public InputAction MenuAction { get; private set; }
        public InputAction ChangePropAction { get; private set; }
        public InputAction TauntAction { get; private set; }
        public InputAction ZoomAction { get; private set; }
        public InputAction CameraViewAction { get; private set; }
        public InputAction ThrowGrenadeAction { get; private set; }
        public InputAction NextGrenadeAction { get; private set; }
        public InputAction InventoryAction { get; private set; }
        public InputAction PauseAction { get; private set; }
        public InputAction LockPropAction { get; private set; }
        public InputAction ViewPrevHiderAction { get; private set; }
        public InputAction ViewNextHiderAction { get; private set; }
        public InputAction ViewSelfAction { get; private set; }

        [Header("Look sensitivity")]
        public float mouseSensitivity = 0.12f;
        public float gamepadSensitivity = 180f; // degrees / second
        public bool invertY = false;

        // ---- Values read by the gameplay scripts ----
        public Vector2 Move => MoveAction.ReadValue<Vector2>();
        public bool JumpHeld => JumpAction.IsPressed();
        public bool SprintHeld => SprintAction.IsPressed();
        public bool CrouchHeld => CrouchAction.IsPressed();
        public bool ZoomHeld => ZoomAction.IsPressed();

        public event Action JumpPressed;
        public event Action JumpReleased;
        public event Action DashPressed;
        public event Action InteractPressed;
        public event Action ThrowPressed;
        public event Action WalkTogglePressed;
        public event Action MenuPressed;
        public event Action ChangePropPressed;
        public event Action TauntPressed;
        public event Action CameraViewPressed;
        public event Action NextGrenadePressed;
        public event Action InventoryPressed;
        public event Action PausePressed;
        public event Action LockPropPressed;
        public event Action ViewPrevHiderPressed;
        public event Action ViewNextHiderPressed;
        public event Action ViewSelfPressed;

        public string CurrentDevice { get; private set; } = "Keyboard&Mouse";

        void Awake()
        {
            Map = new InputActionMap("Player");

            MoveAction = Map.AddAction("Move", InputActionType.Value, expectedControlLayout: "Vector2");
            MoveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");
            MoveAction.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/upArrow").With("Down", "<Keyboard>/downArrow")
                .With("Left", "<Keyboard>/leftArrow").With("Right", "<Keyboard>/rightArrow");
            MoveAction.AddBinding("<Gamepad>/leftStick");

            LookAction = Map.AddAction("Look", InputActionType.Value, expectedControlLayout: "Vector2");
            LookAction.AddBinding("<Mouse>/delta");
            LookAction.AddBinding("<Gamepad>/rightStick");

            JumpAction = AddButton("Jump", "<Keyboard>/space", "<Gamepad>/buttonSouth");
            SprintAction = AddButton("Sprint", "<Keyboard>/leftShift", "<Gamepad>/leftStickPress");
            CrouchAction = AddButton("Crouch", "<Keyboard>/leftCtrl", "<Gamepad>/buttonEast");
            DashAction = AddButton("Dash", "<Keyboard>/q", "<Gamepad>/rightShoulder");
            InteractAction = AddButton("Interact", "<Keyboard>/e", "<Gamepad>/buttonWest");
            ThrowAction = AddButton("Throw", "<Mouse>/leftButton", "<Gamepad>/rightTrigger");
            WalkToggleAction = AddButton("WalkToggle", "<Keyboard>/capsLock", "<Gamepad>/leftShoulder");
            MenuAction = AddButton("Menu", "<Keyboard>/tab", "<Gamepad>/start");
            ChangePropAction = AddButton("ChangeProp", "<Keyboard>/f", "<Gamepad>/buttonNorth");
            TauntAction = AddButton("Taunt", "<Keyboard>/t", "<Gamepad>/dpad/down");
            ZoomAction = AddButton("Zoom", "<Mouse>/rightButton", "<Gamepad>/leftTrigger");
            CameraViewAction = AddButton("CameraView", "<Keyboard>/v", "<Gamepad>/rightStickPress");
            ThrowGrenadeAction = AddButton("ThrowGrenade", "<Keyboard>/g", "<Gamepad>/dpad/up");
            NextGrenadeAction = AddButton("NextGrenade", "<Keyboard>/x", "<Gamepad>/dpad/right");
            InventoryAction = AddButton("Inventory", "<Keyboard>/b", "<Gamepad>/dpad/left");
            PauseAction = AddButton("Pause", "<Keyboard>/escape", "<Gamepad>/select");
            // Same key as crouch: it only locks while disguised as an object (crouching is useless then)
            LockPropAction = AddButton("LockProp", "<Keyboard>/leftCtrl", "<Gamepad>/buttonEast");
            // No free gamepad button left: assignable from the controls menu
            ViewPrevHiderAction = AddButton("ViewPrevHider", "<Keyboard>/u", null);
            ViewNextHiderAction = AddButton("ViewNextHider", "<Keyboard>/o", null);
            ViewSelfAction = AddButton("ViewSelf", "<Keyboard>/i", null);

            JumpAction.performed += _ => JumpPressed?.Invoke();
            JumpAction.canceled += _ => JumpReleased?.Invoke();
            DashAction.performed += _ => DashPressed?.Invoke();
            InteractAction.performed += _ => InteractPressed?.Invoke();
            ThrowAction.performed += _ => ThrowPressed?.Invoke();
            WalkToggleAction.performed += _ => WalkTogglePressed?.Invoke();
            MenuAction.performed += _ => MenuPressed?.Invoke();
            ChangePropAction.performed += _ => ChangePropPressed?.Invoke();
            TauntAction.performed += _ => TauntPressed?.Invoke();
            CameraViewAction.performed += _ => CameraViewPressed?.Invoke();
            NextGrenadeAction.performed += _ => NextGrenadePressed?.Invoke();
            InventoryAction.performed += _ => InventoryPressed?.Invoke();
            PauseAction.performed += _ => PausePressed?.Invoke();
            LockPropAction.performed += _ => LockPropPressed?.Invoke();
            ViewPrevHiderAction.performed += _ => ViewPrevHiderPressed?.Invoke();
            ViewNextHiderAction.performed += _ => ViewNextHiderPressed?.Invoke();
            ViewSelfAction.performed += _ => ViewSelfPressed?.Invoke();

            Map.actionTriggered += ctx => TrackDevice(ctx.control);

            LoadBindings();
        }

        InputAction AddButton(string name, string keyboardPath, string gamepadPath)
        {
            var action = Map.AddAction(name, InputActionType.Button);
            action.AddBinding(keyboardPath, groups: "Keyboard&Mouse");
            action.AddBinding(gamepadPath ?? string.Empty, groups: "Gamepad"); // empty = not assigned yet
            return action;
        }

        void OnEnable() => Map?.Enable();
        void OnDisable() => Map?.Disable();
        void OnDestroy() => Map?.Dispose();

        void TrackDevice(InputControl control)
        {
            if (control == null) return;
            CurrentDevice = control.device is Gamepad ? "Gamepad" : "Keyboard&Mouse";
        }

        /// <summary>Look delta in degrees for this frame, unified across devices.</summary>
        public Vector2 GetLookDelta()
        {
            Vector2 raw = LookAction.ReadValue<Vector2>();
            Vector2 delta = LookAction.activeControl?.device is Gamepad
                ? raw * gamepadSensitivity * Time.deltaTime
                : raw * mouseSensitivity;
            if (invertY) delta.y = -delta.y;
            return delta;
        }

        // ---------------- Rebinding (configurable controls) ----------------

        InputActionRebindingExtensions.RebindingOperation _rebindOp;
        public bool IsRebinding => _rebindOp != null;

        /// <summary>Rebinds the first binding of the given action that matches the device group.</summary>
        public void StartRebind(InputAction action, bool gamepad, Action onDone = null)
        {
            if (IsRebinding) return;
            int index = FindBindingIndex(action, gamepad);
            if (index < 0) return;

            Map.Disable();
            var op = action.PerformInteractiveRebinding(index);
            if (gamepad) op.WithControlsHavingToMatchPath("<Gamepad>");
            else op.WithControlsExcluding("<Gamepad>").WithControlsExcluding("<Mouse>/position").WithControlsExcluding("<Mouse>/delta");

            _rebindOp = op
                .WithCancelingThrough("<Keyboard>/escape")
                .OnMatchWaitForAnother(0.1f)
                .OnComplete(_ => FinishRebind(onDone))
                .OnCancel(_ => FinishRebind(onDone))
                .Start();
        }

        void FinishRebind(Action onDone)
        {
            _rebindOp.Dispose();
            _rebindOp = null;
            Map.Enable();
            SaveBindings();
            onDone?.Invoke();
        }

        public int FindBindingIndex(InputAction action, bool gamepad)
        {
            for (int i = 0; i < action.bindings.Count; i++)
            {
                var b = action.bindings[i];
                if (b.isComposite || b.isPartOfComposite) continue;
                bool isPad = string.IsNullOrEmpty(b.groups) ? b.effectivePath.StartsWith("<Gamepad>") : b.groups.Contains("Gamepad");
                if (isPad == gamepad) return i;
            }
            return -1;
        }

        public string GetBindingLabel(InputAction action, bool gamepad)
        {
            int i = FindBindingIndex(action, gamepad);
            if (i < 0) return "-";
            string label = action.GetBindingDisplayString(i);
            return string.IsNullOrEmpty(label) ? "-" : label;
        }

        public void ResetBindings()
        {
            Map.RemoveAllBindingOverrides();
            PlayerPrefs.DeleteKey(SaveKey);
        }

        void SaveBindings()
        {
            PlayerPrefs.SetString(SaveKey, Map.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }

        void LoadBindings()
        {
            string json = PlayerPrefs.GetString(SaveKey, string.Empty);
            if (!string.IsNullOrEmpty(json)) Map.LoadBindingOverridesFromJson(json);
        }
    }
}
