using System.Collections.Generic;
using PropHunt.Core;
using PropHunt.Hunt;
using PropHunt.Input;
using PropHunt.Net;
using PropHunt.Ui;
using UnityEngine;

namespace PropHunt.Grenades
{
    /// <summary>
    /// Skills 17 + 43 - grenades of the local player and their inventory interface.
    ///  - Every player starts each round with 2 decoys, 2 flashbangs and 2 smoke grenades.
    ///  - [X] / D-pad right selects the next grenade, hold [G] / D-pad up to aim (the lob trajectory is
    ///    previewed), release to throw. [I] / D-pad left opens the detailed inventory.
    ///  - Online the host owns the counts (NetworkPlayer) and validates every throw.
    /// Added at runtime on the player by the game manager.
    /// </summary>
    [RequireComponent(typeof(PlayerInputReader))]
    public class GrenadeInventory : MonoBehaviour
    {
        public float aimUpBias = 0.12f;
        public float throwCooldown = 0.8f;

        public GrenadeType Selected { get; private set; } = GrenadeType.Decoy;
        public bool Aiming { get; private set; }
        public bool InventoryOpen { get; private set; }

        readonly int[] _offlineCounts = new int[3];
        PlayerInputReader _input;
        NetworkPlayer _net;
        LineRenderer _arc;
        readonly List<Vector3> _points = new();
        float _nextThrow;
        GUIStyle _label, _small, _title;

        bool Online => _net != null && _net.IsSpawned && PropHuntNetGame.Instance != null && PropHuntNetGame.Instance.Active;

        void Awake()
        {
            _input = GetComponent<PlayerInputReader>();
            _net = GetComponent<NetworkPlayer>();
            ResetCounts();
        }

        void OnEnable()
        {
            _input.NextGrenadePressed += SelectNext;
            _input.InventoryPressed += ToggleInventory;
        }

        void OnDisable()
        {
            _input.NextGrenadePressed -= SelectNext;
            _input.InventoryPressed -= ToggleInventory;
            Aiming = false;
            if (_arc != null) _arc.enabled = false;
        }

        void OnDestroy()
        {
            if (_arc != null) Destroy(_arc.gameObject);
        }

        /// <summary>Back to the starting stock (offline, at the start of each round).</summary>
        public void ResetCounts()
        {
            foreach (var t in GrenadeDefinition.AllTypes) _offlineCounts[(int)t] = GrenadeDefinition.Get(t).startCount;
        }

        public int Count(GrenadeType type) => Online ? _net.GrenadeCount(type) : _offlineCounts[(int)type];

        bool IsLocalPlayer => _input != null && _input.enabled && (_net == null || !_net.IsSpawned || _net.IsOwner);

        bool CanThrowNow
        {
            get
            {
                var game = PropHuntGameManager.Instance;
                if (game == null || UiBlock.Active || !IsLocalPlayer || PropMorph.ViewingOther) return false;
                if (game.IsSpectating) return false;
                if (game.Phase == RoundPhase.Hunting) return IsAlive(game);
                // The hunter is blindfolded and frozen while the props hide
                return game.Phase == RoundPhase.Hiding && !game.PlayerIsHunter && IsAlive(game);
            }
        }

        static bool IsAlive(PropHuntGameManager game)
        {
            if (game.PlayerIsHunter) return game.playerHunter == null || game.playerHunter.IsAlive;
            return game.playerHider == null || game.playerHider.IsAlive;
        }

        void SelectNext()
        {
            if (!IsLocalPlayer || UiBlock.Active) return;
            // Next type that still has grenades (or simply the next one when everything is empty)
            for (int i = 1; i <= 3; i++)
            {
                var t = (GrenadeType)(((int)Selected + i) % 3);
                if (Count(t) > 0 || i == 3) { Selected = t; break; }
            }
            PlayerDebugHUD.ShowMessage(GrenadeDefinition.Get(Selected).displayName + " selected", 0.8f);
        }

        void ToggleInventory()
        {
            if (!IsLocalPlayer || UiBlock.Active) return;
            InventoryOpen = !InventoryOpen;
        }

        // ------------------------------------------------------------------ aim + throw

        void Update()
        {
            if (!IsLocalPlayer) return;
            var action = _input.ThrowGrenadeAction;
            if (!CanThrowNow)
            {
                Aiming = false;
                if (_arc != null) _arc.enabled = false;
                return;
            }

            if (action.WasPressedThisFrame())
            {
                if (Count(Selected) <= 0) PlayerDebugHUD.ShowMessage("No " + GrenadeDefinition.Get(Selected).displayName + " left", 1f);
                else Aiming = true;
            }

            if (Aiming)
            {
                GetLaunch(out Vector3 origin, out Vector3 velocity);
                DrawArc(origin, velocity);
                if (action.WasReleasedThisFrame() || !action.IsPressed())
                {
                    Aiming = false;
                    _arc.enabled = false;
                    Throw(origin, velocity);
                }
            }
        }

        void GetLaunch(out Vector3 origin, out Vector3 velocity)
        {
            var cam = Camera.main != null ? Camera.main.transform : transform;
            Vector3 dir = (cam.forward + Vector3.up * aimUpBias).normalized;
            origin = transform.position + Vector3.up * 1.5f + Vector3.ProjectOnPlane(cam.forward, Vector3.up).normalized * 0.45f;
            velocity = dir * GrenadeDefinition.Get(Selected).throwSpeed;
        }

        void Throw(Vector3 origin, Vector3 velocity)
        {
            if (Time.time < _nextThrow || Count(Selected) <= 0) return;
            _nextThrow = Time.time + throwCooldown;

            if (Online)
            {
                _net.SendGrenade(Selected, origin, velocity);
                return;
            }
            _offlineCounts[(int)Selected]--;
            GrenadeProjectile.Launch(Selected, origin, velocity, gameObject, Random.Range(0, int.MaxValue));
            NoiseSystem.Emit(transform.position, 6f, false, gameObject);
        }

        void DrawArc(Vector3 origin, Vector3 velocity)
        {
            if (_arc == null)
            {
                // Not parented to the player: the first person view hides the player's renderers
                var go = new GameObject("GrenadeArc");
                _arc = go.AddComponent<LineRenderer>();
                _arc.material = FxLibrary.LineMaterial;
                _arc.widthMultiplier = 0.05f;
                _arc.useWorldSpace = true;
                _arc.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                _arc.receiveShadows = false;
                _arc.numCapVertices = 2;
            }
            var def = GrenadeDefinition.Get(Selected);
            GrenadeProjectile.Predict(origin, velocity, def.bounciness, gameObject, _points);
            _arc.positionCount = _points.Count;
            for (int i = 0; i < _points.Count; i++) _arc.SetPosition(i, _points[i]);
            Color c = def.color;
            _arc.startColor = new Color(c.r, c.g, c.b, 0.15f);
            _arc.endColor = new Color(c.r, c.g, c.b, 0.95f);
            _arc.enabled = true;
        }

        // ------------------------------------------------------------------ inventory UI (skill 43)

        void OnGUI()
        {
            if (!IsLocalPlayer) return;
            var game = PropHuntGameManager.Instance;
            if (game == null || game.IsSpectating) return;
            if (game.Phase != RoundPhase.Hiding && game.Phase != RoundPhase.Hunting) return;
            if (game.Phase == RoundPhase.Hiding && game.PlayerIsHunter) return; // blindfolded
            InitStyles();

            bool pad = _input.CurrentDevice == "Gamepad";
            DrawHotbar(pad);
            if (InventoryOpen) DrawInventoryPanel(pad);
        }

        void InitStyles()
        {
            if (_label != null) return;
            _label = new GUIStyle(GUI.skin.label) { fontSize = 15, alignment = TextAnchor.MiddleCenter, richText = true };
            _small = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleLeft, richText = true, wordWrap = true };
            _title = new GUIStyle(GUI.skin.label) { fontSize = 20, alignment = TextAnchor.MiddleLeft, richText = true, fontStyle = FontStyle.Bold };
        }

        void DrawHotbar(bool pad)
        {
            const float slot = 64f, gap = 8f;
            float w = 3 * slot + 2 * gap;
            float x0 = Screen.width - w - 20f, y = Screen.height - slot - 52f;

            for (int i = 0; i < 3; i++)
            {
                var type = (GrenadeType)i;
                var def = GrenadeDefinition.Get(type);
                int count = Count(type);
                Rect r = new Rect(x0 + i * (slot + gap), y, slot, slot);
                bool selected = type == Selected;
                Fill(r, selected ? new Color(1f, 1f, 1f, 0.85f) : new Color(0f, 0f, 0f, 0.55f));
                Rect inner = new Rect(r.x + 3, r.y + 3, r.width - 6, r.height - 6);
                Fill(inner, new Color(0.08f, 0.08f, 0.1f, 0.85f));

                Color c = def.color;
                if (count == 0) c = Color.Lerp(c, Color.gray, 0.75f);
                Fill(new Rect(inner.center.x - 11, inner.y + 8, 22, 22), c);
                GUI.Label(new Rect(inner.x, inner.y + 30, inner.width, 16), $"<size=11>{def.displayName}</size>", _label);
                GUI.Label(new Rect(inner.x, inner.yMax - 20, inner.width - 4, 18),
                    $"<b><color={(count > 0 ? "#FFFFFF" : "#FF7070")}>x{count}</color></b>",
                    new GUIStyle(_label) { alignment = TextAnchor.MiddleRight });
            }

            string throwKey = _input.GetBindingLabel(_input.ThrowGrenadeAction, pad);
            string nextKey = _input.GetBindingLabel(_input.NextGrenadeAction, pad);
            string invKey = _input.GetBindingLabel(_input.InventoryAction, pad);
            GUI.Label(new Rect(x0 - 60, y + slot + 4, w + 60, 20),
                $"<size=12>[{throwKey}] hold to aim   [{nextKey}] switch   [{invKey}] inventory</size>", _label);
            if (Aiming) GUI.Label(new Rect(0, Screen.height * 0.62f + 30, Screen.width, 24), "Release to throw", _label);
        }

        void DrawInventoryPanel(bool pad)
        {
            float w = 420f, h = 70f + 3 * 78f;
            Rect r = new Rect(Screen.width - w - 20f, Screen.height - h - 150f, w, h);
            Fill(r, new Color(0f, 0f, 0f, 0.75f));
            GUI.Label(new Rect(r.x + 14, r.y + 8, w - 28, 30), "INVENTORY", _title);
            string invKey = _input.GetBindingLabel(_input.InventoryAction, pad);
            GUI.Label(new Rect(r.x + 14, r.y + 8, w - 28, 30), $"<color=#999999>[{invKey}] close</color>",
                new GUIStyle(_small) { alignment = TextAnchor.MiddleRight });

            for (int i = 0; i < 3; i++)
            {
                var type = (GrenadeType)i;
                var def = GrenadeDefinition.Get(type);
                float y = r.y + 50 + i * 78;
                Rect row = new Rect(r.x + 10, y, w - 20, 70);
                Fill(row, type == Selected ? new Color(1f, 1f, 1f, 0.12f) : new Color(1f, 1f, 1f, 0.04f));
                Fill(new Rect(row.x + 10, row.y + 20, 30, 30), def.color);
                int count = Count(type);
                GUI.Label(new Rect(row.x + 52, row.y + 4, row.width - 60, 22),
                    $"<b>{def.displayName}</b>   x{count}" + (type == Selected ? "   <color=#7CFC7C>(selected)</color>" : ""), _small);
                GUI.Label(new Rect(row.x + 52, row.y + 26, row.width - 60, 42), $"<color=#cccccc>{def.description}</color>", _small);
            }
        }

        static void Fill(Rect r, Color c)
        {
            var old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = old;
        }
    }
}
