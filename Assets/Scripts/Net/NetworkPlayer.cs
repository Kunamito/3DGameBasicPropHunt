using System.Collections.Generic;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using PropHunt.Ui;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Net
{
    /// <summary>
    /// Network side of the player prefab.
    ///  - The owner drives the character (PlayerController + NetworkTransform with owner authority).
    ///  - Everyone else gets a "puppet": local input/controller/HUD are disabled, the transform comes from the network.
    ///  - The host assigns a slot (colour + spawn point); the crouch pose is replicated as a compact bool.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    public class NetworkPlayer : NetworkBehaviour
    {
        public static readonly List<NetworkPlayer> All = new List<NetworkPlayer>();
        public static NetworkPlayer Local { get; private set; }

        static readonly Color[] Palette =
        {
            new Color(0.20f, 0.75f, 0.40f), new Color(0.90f, 0.30f, 0.30f),
            new Color(0.30f, 0.50f, 0.95f), new Color(0.95f, 0.80f, 0.20f),
            new Color(0.70f, 0.40f, 0.90f), new Color(0.95f, 0.55f, 0.20f),
            new Color(0.30f, 0.85f, 0.85f), new Color(0.90f, 0.50f, 0.75f),
        };
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        // Written by the host only: the slot decides colour and spawn point.
        readonly NetworkVariable<byte> _slot = new NetworkVariable<byte>(0);
        // Written by the owner only: crouch / slide pose, the rest of the animation is derived locally.
        readonly NetworkVariable<bool> _crouched = new NetworkVariable<bool>(
            false, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        PlayerController _controller;
        PlayerInputReader _input;
        PlayerInteractor _interactor;
        PlayerDebugHUD _hud;
        float _remoteHeight;

        public PlayerInteractor Interactor => _interactor;
        public byte Slot => _slot.Value;

        void Awake()
        {
            _controller = GetComponent<PlayerController>();
            _input = GetComponent<PlayerInputReader>();
            _interactor = GetComponent<PlayerInteractor>();
            _hud = GetComponent<PlayerDebugHUD>();
        }

        // ------------------------------------------------------------------ lookup helpers

        public static NetworkPlayer Find(ulong clientId)
        {
            foreach (var p in All)
                if (p != null && p.OwnerClientId == clientId) return p;
            return null;
        }

        /// <summary>Server-side sanity check: is the requesting player close enough to the object?</summary>
        public static bool IsNear(ulong clientId, Vector3 point, float range)
        {
            var p = Find(clientId);
            if (p == null) return false;
            return Vector3.Distance(p.transform.position + Vector3.up, point) <= range;
        }

        /// <summary>Lowest slot not used by a spawned player (decided by the host).</summary>
        public static byte FreeSlot()
        {
            for (int s = 0; s < 255; s++)
            {
                bool used = false;
                foreach (var p in All)
                    if (p != null && p._slot.Value == s) { used = true; break; }
                if (!used) return (byte)s;
            }
            return 0;
        }

        // ------------------------------------------------------------------ lifecycle

        public override void OnNetworkSpawn()
        {
            if (IsServer) _slot.Value = FreeSlot();
            All.Add(this);
            _slot.OnValueChanged += OnSlotChanged;
            ApplyColor();

            if (IsOwner)
            {
                Local = this;
                BindLocalCamera();
            }
            else
            {
                // Remote avatar: nothing local may drive it.
                if (_controller != null) _controller.enabled = false;
                if (_interactor != null) _interactor.enabled = false;
                if (_hud != null) _hud.enabled = false;
                if (_input != null) _input.enabled = false;
                _remoteHeight = _controller != null ? _controller.standHeight : 1.8f;
            }
        }

        public override void OnNetworkDespawn()
        {
            _slot.OnValueChanged -= OnSlotChanged;
            All.Remove(this);
            if (Local == this) Local = null;
        }

        void OnSlotChanged(byte previous, byte current) => ApplyColor();

        void BindLocalCamera()
        {
            var rig = FindAnyObjectByType<ThirdPersonCamera>();
            if (rig == null) return;
            rig.SetTarget(transform, _input);
            if (_controller != null) _controller.cameraTransform = rig.transform;
            if (_interactor != null) _interactor.cameraTransform = rig.transform;
            if (_hud != null) _hud.cameraRig = rig;
        }

        void ApplyColor()
        {
            if (_controller == null || _controller.visual == null) return;
            var body = _controller.visual.Find("Body");
            if (body == null) return;
            var r = body.GetComponent<Renderer>();
            if (r == null) return;
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor(BaseColorId, Palette[_slot.Value % Palette.Length]);
            r.SetPropertyBlock(block);
        }

        void Update()
        {
            if (!IsSpawned || _controller == null) return;

            if (IsOwner)
            {
                bool crouched = _controller.State == MovementState.Sliding ||
                                (_controller.Mode == MovementMode.Crouch && _controller.State != MovementState.Swimming);
                if (_crouched.Value != crouched) _crouched.Value = crouched;
            }
            else if (_controller.visual != null)
            {
                // Same squash the owner's PlayerController applies, driven by the replicated pose.
                float target = _crouched.Value ? _controller.crouchHeight : _controller.standHeight;
                _remoteHeight = Mathf.MoveTowards(_remoteHeight, target, 8f * Time.deltaTime);
                _controller.visual.localScale = new Vector3(1f, _remoteHeight / _controller.standHeight, 1f);
                _controller.visual.localPosition = Vector3.up * _remoteHeight * 0.5f;
            }
        }
    }
}
