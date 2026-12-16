using System.Collections.Generic;
using PropHunt.Core;
using PropHunt.Input;
using PropHunt.Net;
using PropHunt.Player;
using PropHunt.Ui;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Local hider controls: F turns into the aimed object, Ctrl locks the object in place (the camera
    /// still orbits), U / O look at the hiding spot of the other hiders and I comes back to the player.
    /// </summary>
    [DisallowMultipleComponent]
    public class PropMorph : MonoBehaviour
    {
        public float range = 12f;
        public float maxSize = 2.5f;
        public float minSize = 0.08f;
        public float cooldown = 0.4f;
        public PlayerInputReader input;
        public Transform cameraTransform;

        public Transform Target { get; private set; }
        public string TargetName => Target != null ? CleanName(Target.name) : null;
        public bool Allowed => _hider != null && _hider.IsAlive && _disguise != null && _disguise.isActiveAndEnabled &&
                               _disguise.allowDisguise && !_disguise.externallyDriven;

        static readonly List<MeshRenderer> RendererBuffer = new List<MeshRenderer>();

        /// <summary>True while the local hider watches another hider (blocks aiming actions).</summary>
        public static bool ViewingOther { get; private set; }
        public bool Locked { get; private set; }
        public Hider Viewing { get; private set; }

        PropDisguise _disguise;
        Hider _hider;
        PlayerController _pc;
        ThirdPersonCamera _rig;
        GUIStyle _hintStyle;
        OutlineHighlighter _outline;
        float _next;
        float _scanAt;

        void Awake()
        {
            if (input == null) input = GetComponent<PlayerInputReader>();
            _disguise = GetComponent<PropDisguise>();
            _hider = GetComponent<Hider>();
            _pc = GetComponent<PlayerController>();
            _outline = new OutlineHighlighter();
            if (_disguise != null) _disguise.manualMode = true;
        }

        void OnEnable()
        {
            if (input == null) return;
            input.ChangePropPressed += Morph;
            input.LockPropPressed += ToggleLock;
            input.ViewPrevHiderPressed += ViewPrevious;
            input.ViewNextHiderPressed += ViewNext;
            input.ViewSelfPressed += ViewSelf;
        }

        void OnDisable()
        {
            if (input != null)
            {
                input.ChangePropPressed -= Morph;
                input.LockPropPressed -= ToggleLock;
                input.ViewPrevHiderPressed -= ViewPrevious;
                input.ViewNextHiderPressed -= ViewNext;
                input.ViewSelfPressed -= ViewSelf;
            }
            Target = null;
            _outline?.Clear();
            SetLocked(false, false);
            ViewSelf();
        }

        void Update()
        {
            // The lock ends as soon as the hider is no longer an object (revealed, eliminated, new round...)
            if (Locked && !(Allowed && _disguise.IsDisguised)) SetLocked(false, false);
            if (Viewing != null) KeepViewingValid();

            if (!Allowed || Viewing != null)
            {
                Target = null;
                return;
            }
            if (Time.time < _scanAt) return;
            _scanAt = Time.time + 0.08f;
            Target = FindTarget();
        }

        void Morph()
        {
            if (!Allowed || Time.time < _next || Viewing != null) return;
            if (Target == null)
            {
                PlayerDebugHUD.ShowMessage("Aim at an object to transform", 1.5f);
                return;
            }

            string path = MorphPaths.GetPath(Target);
            if (path == null) return;
            _outline.Clear(); // the outline meshes must not be copied into the disguise
            if (!_disguise.DisguiseAsScene(Target, path)) return;
            _next = Time.time + cooldown;
            PlayerDebugHUD.ShowMessage("You are now: " + CleanName(Target.name), 1.5f);
        }

        // Outline (Shader Graph) on the object the local hider can turn into
        void LateUpdate() => _outline?.Update(IsLocalControl && Allowed && Viewing == null ? Target : null);

        // ------------------------------------------------------------------ position lock (Ctrl)

        void ToggleLock()
        {
            if (!IsLocalControl) return;
            if (Locked) { SetLocked(false, true); return; }
            // Human form: the key keeps its crouch meaning, no lock
            if (!Allowed || !_disguise.IsDisguised) return;
            if (_pc != null && !_pc.IsGrounded) return;
            SetLocked(true, true);
        }

        void SetLocked(bool locked, bool notify)
        {
            if (Locked == locked) return;
            Locked = locked;
            ApplyHold();
            if (notify)
                PlayerDebugHUD.ShowMessage(locked ? "Position locked: the camera can still turn" : "Position unlocked", 1.5f);
        }

        void ApplyHold()
        {
            if (_pc != null) _pc.HoldPosition = Locked || Viewing != null;
        }

        // ------------------------------------------------------------------ watching the other hiders (U / O / I)

        bool IsLocalControl => input != null && input.isActiveAndEnabled;

        static bool CanWatch
        {
            get
            {
                var game = PropHuntGameManager.Instance;
                return game != null && !game.PlayerIsHunter && !game.IsSpectating &&
                       (game.Phase == RoundPhase.Hiding || game.Phase == RoundPhase.Hunting);
            }
        }

        void ViewPrevious() => Cycle(-1);
        void ViewNext() => Cycle(1);

        void Cycle(int direction)
        {
            if (!IsLocalControl) return;
            if (!CanWatch)
            {
                PlayerDebugHUD.ShowMessage("Only hiders can watch the other hiders", 1.5f);
                return;
            }
            var list = OtherHiders();
            if (list.Count == 0)
            {
                PlayerDebugHUD.ShowMessage("No other hider alive", 1.5f);
                return;
            }
            int index = Viewing != null ? list.IndexOf(Viewing) : -1;
            index = index < 0 ? (direction > 0 ? 0 : list.Count - 1) : (index + direction + list.Count) % list.Count;
            Watch(list[index]);
        }

        void Watch(Hider other)
        {
            if (_rig == null) _rig = FindAnyObjectByType<ThirdPersonCamera>();
            if (_rig == null) return;
            if (_rig.FirstPerson) _rig.ToggleView(); // a third person view shows the hiding spot
            Viewing = other;
            ViewingOther = true;
            _rig.SetTarget(other.transform, input);
            ApplyHold();
            PlayerDebugHUD.ShowMessage("Watching " + NameOf(other), 1.5f);
        }

        void ViewSelf()
        {
            if (Viewing == null) return;
            Viewing = null;
            ViewingOther = false;
            ApplyHold();
            if (_rig == null) _rig = FindAnyObjectByType<ThirdPersonCamera>();
            if (_rig != null && IsLocalControl) _rig.SetTarget(transform, input);
        }

        void KeepViewingValid()
        {
            // Something else moved the camera (round change, respawn...): just forget the watched hider
            if (_rig != null && _rig.target != Viewing.transform)
            {
                Viewing = null;
                ViewingOther = false;
                ApplyHold();
                return;
            }
            if (!CanWatch || !IsValidOther(Viewing)) ViewSelf();
        }

        List<Hider> OtherHiders()
        {
            var list = new List<Hider>();
            foreach (var h in FindObjectsByType<Hider>())
                if (IsValidOther(h)) list.Add(h);
            list.Sort((a, b) => string.CompareOrdinal(NameOf(a), NameOf(b)));
            return list;
        }

        bool IsValidOther(Hider h)
        {
            if (h == null || h == _hider || !h.isActiveAndEnabled) return false;
            var net = h.GetComponent<NetworkPlayer>();
            if (net != null) return net.Role == NetworkPlayer.RoleHider && net.IsAliveFlag;
            return h.IsAlive;
        }

        static string NameOf(Hider h)
        {
            var net = h.GetComponent<NetworkPlayer>();
            return net != null ? net.DisplayName : h.name;
        }

        void OnGUI()
        {
            if (!IsLocalControl || (!Locked && Viewing == null)) return;
            _hintStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 16, alignment = TextAnchor.MiddleCenter, richText = true };
            bool pad = input.CurrentDevice == "Gamepad";
            string text = Viewing != null
                ? $"Watching <b>{NameOf(Viewing)}</b>   [{input.GetBindingLabel(input.ViewPrevHiderAction, pad)}] / [{input.GetBindingLabel(input.ViewNextHiderAction, pad)}] other hiders   [{input.GetBindingLabel(input.ViewSelfAction, pad)}] back to you"
                : $"<b>Position locked</b>   [{input.GetBindingLabel(input.LockPropAction, pad)}] unlock";
            var rect = new Rect(0, Screen.height * 0.26f, Screen.width, 26);
            var old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.45f);
            GUI.DrawTexture(new Rect(Screen.width / 2f - 300, rect.y - 2, 600, 30), Texture2D.whiteTexture);
            GUI.color = old;
            GUI.Label(rect, text, _hintStyle);
        }

        Transform FindTarget()
        {
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            if (cameraTransform == null) return null;

            var hits = Physics.RaycastAll(cameraTransform.position, cameraTransform.forward, range, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;
                return Resolve(h.collider);
            }
            return null;
        }

        Transform Resolve(Collider collider)
        {
            Transform current = collider.attachedRigidbody != null ? collider.attachedRigidbody.transform : collider.transform;
            while (current.parent != null && Fits(current.parent) && !Forbidden(current.parent)) current = current.parent;
            return Fits(current) && !Forbidden(current) ? current : null;
        }

        bool Fits(Transform t)
        {
            if (!TryGetBounds(t, out Bounds b)) return false;
            float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            return size <= maxSize && size >= minSize;
        }

        static bool Forbidden(Transform t) =>
            t.GetComponentInChildren<Hider>(true) != null ||
            t.GetComponentInChildren<HunterBot>(true) != null ||
            t.GetComponentInChildren<UnityEngine.CharacterController>(true) != null;

        public static bool TryGetBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool has = false;
            root.GetComponentsInChildren(false, RendererBuffer);
            foreach (var r in RendererBuffer)
            {
                if (!r.enabled || r.name == "Outline") continue;
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }
            RendererBuffer.Clear();
            return has;
        }

        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "object";
            int paren = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (paren > 0) name = name.Substring(0, paren);
            return name.Replace("_", " ").Trim();
        }
    }
}
