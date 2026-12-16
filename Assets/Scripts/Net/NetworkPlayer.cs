using System.Collections.Generic;
using PropHunt.Grenades;
using PropHunt.Hunt;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using PropHunt.Ui;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Components;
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

        public const byte RoleNone = 0;
        public const byte RoleHunter = 1;
        public const byte RoleHider = 2;
        public const byte RoleSpectator = 3;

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

        readonly NetworkVariable<byte> _role = new NetworkVariable<byte>(RoleNone);
        readonly NetworkVariable<bool> _alive = new NetworkVariable<bool>(true);
        readonly NetworkVariable<float> _hiderHealth = new NetworkVariable<float>(100f);
        readonly NetworkVariable<float> _hunterHealth = new NetworkVariable<float>(100f);
        readonly NetworkVariable<FixedString128Bytes> _morph = new NetworkVariable<FixedString128Bytes>(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        // Written by the owner: where its camera looks (yaw, pitch). Used by the TV to show this player's view.
        readonly NetworkVariable<Vector2> _aim = new NetworkVariable<Vector2>(
            Vector2.zero, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);
        // Written by the host only: grenades left (decoy, flash, smoke). The host validates every throw.
        readonly NetworkVariable<byte> _decoys = new NetworkVariable<byte>(2);
        readonly NetworkVariable<byte> _flashes = new NetworkVariable<byte>(2);
        readonly NetworkVariable<byte> _smokes = new NetworkVariable<byte>(2);
        float _nextAimSync;
        float _nextGrenade;

        PlayerController _controller;
        Hider _hider;
        HunterController _hunterCtl;
        PropDisguise _disguise;
        CharacterController _cc;
        NetworkTransform _netTransform;
        PlayerInputReader _input;
        PlayerInteractor _interactor;
        PlayerDebugHUD _hud;
        float _remoteHeight;

        public PlayerInteractor Interactor => _interactor;
        public byte Slot => _slot.Value;
        public byte Role => _role.Value;
        public bool IsAliveFlag => _alive.Value;
        public float HunterHealth => _hunterHealth.Value;
        public string DisplayName => "Player " + (_slot.Value + 1);
        /// <summary>Camera direction of this player (replicated), for the TV.</summary>
        public Quaternion AimRotation => Quaternion.Euler(_aim.Value.y, _aim.Value.x, 0f);

        void Awake()
        {
            _controller = GetComponent<PlayerController>();
            _input = GetComponent<PlayerInputReader>();
            _interactor = GetComponent<PlayerInteractor>();
            _hud = GetComponent<PlayerDebugHUD>();
            _hider = GetComponent<Hider>();
            _hunterCtl = GetComponent<HunterController>();
            _disguise = GetComponent<PropDisguise>();
            _cc = GetComponent<CharacterController>();
            _netTransform = GetComponent<NetworkTransform>();
            if (GetComponent<TauntAbility>() == null) gameObject.AddComponent<TauntAbility>();
            if (GetComponent<PropMorph>() == null) gameObject.AddComponent<PropMorph>();
            if (GetComponent<GrenadeInventory>() == null) gameObject.AddComponent<GrenadeInventory>();
            if (GetComponent<PropHunt.Ui.PauseMenu>() == null) gameObject.AddComponent<PropHunt.Ui.PauseMenu>();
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

            _alive.OnValueChanged += OnAliveChanged;
            _morph.OnValueChanged += OnPropChanged;
            _hiderHealth.OnValueChanged += OnHiderHealthChanged;
            _hunterHealth.OnValueChanged += OnHunterHealthChanged;
            if (_hider != null) _hider.ApplyNetworkHealth(_hiderHealth.Value);
            if (_hunterCtl != null) _hunterCtl.SetHealth(_hunterHealth.Value);

            if (IsOwner)
            {
                Local = this;
                BindLocalCamera();
                if (_disguise != null)
                {
                    _disguise.manualMode = true;
                    _disguise.Disguised += OnOwnerDisguised;
                    _disguise.Revealed += OnOwnerRevealed;
                }
                if (PropHuntGameManager.Instance != null) PropHuntGameManager.Instance.BindLocalPlayer(gameObject);
            }
            else
            {
                if (_hunterCtl != null) _hunterCtl.enabled = false;
                var morph = GetComponent<PropMorph>();
                if (morph != null) morph.enabled = false;
                var propHud = GetComponent<PropHunt.Ui.PropHuntHUD>();
                if (propHud != null) propHud.enabled = false;
                if (_disguise != null) _disguise.externallyDriven = true;
                // Remote avatar: nothing local may drive it.
                if (_controller != null) _controller.enabled = false;
                if (_interactor != null) _interactor.enabled = false;
                if (_hud != null) _hud.enabled = false;
                if (_input != null) _input.enabled = false;
                _remoteHeight = _controller != null ? _controller.standHeight : 1.8f;
            }

            ApplyAlive();
            // Joining a running game: show the current props without the transformation puff
            if (_disguise != null) _disguise.SuppressFx = true;
            ApplyProp();
            if (_disguise != null) _disguise.SuppressFx = false;
            if (IsServer && PropHuntNetGame.Instance != null) PropHuntNetGame.Instance.ServerPlayerJoined(this);
        }

        public override void OnNetworkDespawn()
        {
            _slot.OnValueChanged -= OnSlotChanged;
            _alive.OnValueChanged -= OnAliveChanged;
            _morph.OnValueChanged -= OnPropChanged;
            _hiderHealth.OnValueChanged -= OnHiderHealthChanged;
            _hunterHealth.OnValueChanged -= OnHunterHealthChanged;
            if (_disguise != null)
            {
                _disguise.Disguised -= OnOwnerDisguised;
                _disguise.Revealed -= OnOwnerRevealed;
            }
            All.Remove(this);
            if (Local == this) Local = null;
        }

        void OnSlotChanged(byte previous, byte current) => ApplyColor();

        public void RebindCamera() => BindLocalCamera();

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

        void OnAliveChanged(bool previous, bool current) => ApplyAlive();
        void OnPropChanged(FixedString128Bytes previous, FixedString128Bytes current) => ApplyProp();
        void OnHiderHealthChanged(float previous, float current) { if (_hider != null) _hider.ApplyNetworkHealth(current); }
        void OnHunterHealthChanged(float previous, float current) { if (_hunterCtl != null) _hunterCtl.SetHealth(current); }

        void OnOwnerDisguised(PropEntry entry)
        {
            if (!IsSpawned || !IsOwner || _disguise == null) return;
            if (!string.IsNullOrEmpty(_disguise.MorphPath))
            {
                _morph.Value = new FixedString128Bytes("s" + _disguise.MorphPath);
                return;
            }
            if (_disguise.catalog == null) return;
            int index = _disguise.catalog.props.IndexOf(entry);
            _morph.Value = index >= 0 ? new FixedString128Bytes("c" + index) : default;
        }

        void OnOwnerRevealed()
        {
            if (!IsSpawned || !IsOwner) return;
            _morph.Value = default;
        }

        void ApplyAlive()
        {
            bool alive = _alive.Value;
            if (_controller != null && _controller.visual != null) _controller.visual.gameObject.SetActive(alive);
            if (!alive && _disguise != null) _disguise.Reveal();
            if (_cc != null) _cc.enabled = alive;
            if (!alive && IsOwner && _controller != null) _controller.enabled = false;
        }

        void ApplyProp()
        {
            if (IsOwner || _disguise == null) return;
            string value = _morph.Value.ToString();
            if (!_alive.Value || string.IsNullOrEmpty(value))
            {
                _disguise.Reveal();
                return;
            }

            var catalog = _disguise.catalog;
            if (value[0] == 's')
            {
                string path = value.Substring(1);
                var source = MorphPaths.Resolve(path);
                if (source != null && _disguise.DisguiseAsScene(source, path)) return;
                if (catalog != null && catalog.props.Count > 0) _disguise.Disguise(catalog.props[0]);
                return;
            }

            if (value[0] == 'c' && int.TryParse(value.Substring(1), out int index) && catalog != null &&
                index >= 0 && index < catalog.props.Count)
                _disguise.Disguise(catalog.props[index]);
            else _disguise.Reveal();
        }

        public void ServerBeginRound(byte role)
        {
            _role.Value = role;
            _alive.Value = true;
            _hiderHealth.Value = _hider != null ? _hider.maxHealth : 100f;
            _hunterHealth.Value = _hunterCtl != null ? _hunterCtl.maxHealth : 100f;
        }

        // ------------------------------------------------------------------ grenades (skill 17, host authoritative)

        public int GrenadeCount(GrenadeType type) => GrenadeVar(type).Value;

        NetworkVariable<byte> GrenadeVar(GrenadeType type) =>
            type == GrenadeType.Decoy ? _decoys : type == GrenadeType.Flash ? _flashes : _smokes;

        public void ServerResetGrenades()
        {
            foreach (var t in GrenadeDefinition.AllTypes)
                GrenadeVar(t).Value = (byte)Mathf.Clamp(GrenadeDefinition.Get(t).startCount, 0, 255);
        }

        public void SendGrenade(GrenadeType type, Vector3 origin, Vector3 velocity) => ThrowGrenadeRpc((byte)type, origin, velocity);

        [Rpc(SendTo.Server)]
        void ThrowGrenadeRpc(byte type, Vector3 origin, Vector3 velocity, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId || type > 2) return;
            var net = PropHuntNetGame.Instance;
            if (net == null || !_alive.Value) return;
            bool hiding = net.Phase == RoundPhase.Hiding && _role.Value == RoleHider;
            if (net.Phase != RoundPhase.Hunting && !hiding) return;
            if (Time.time < _nextGrenade) return;

            var kind = (GrenadeType)type;
            var count = GrenadeVar(kind);
            if (count.Value == 0) return;
            // Sanity checks: thrown from the player, at a normal speed
            if (Vector3.Distance(origin, transform.position + Vector3.up * 1.5f) > 3f) return;
            float maxSpeed = GrenadeDefinition.Get(kind).throwSpeed * 1.2f;
            if (velocity.magnitude > maxSpeed) velocity = velocity.normalized * maxSpeed;

            _nextGrenade = Time.time + 0.5f;
            count.Value--;
            LaunchGrenadeRpc(type, origin, velocity, Random.Range(0, int.MaxValue));
        }

        /// <summary>Same launch values on every machine: the flight is deterministic (GrenadeProjectile).</summary>
        [Rpc(SendTo.Everyone)]
        void LaunchGrenadeRpc(byte type, Vector3 origin, Vector3 velocity, int seed)
        {
            GrenadeProjectile.Launch((GrenadeType)type, origin, velocity, gameObject, seed);
            if (IsServer) NoiseSystem.Emit(transform.position, 6f, false, gameObject);
        }

        public void ServerSetSpectator()
        {
            _role.Value = RoleSpectator;
            _alive.Value = false;
        }

        public void ServerSetAlive(bool alive) => _alive.Value = alive;

        public void ServerSetHiderHealth(float health) => _hiderHealth.Value = health;

        public void ServerAddHunterHealth(float delta)
        {
            float max = _hunterCtl != null ? _hunterCtl.maxHealth : 100f;
            _hunterHealth.Value = Mathf.Clamp(_hunterHealth.Value + delta, 0f, max);
        }

        [Rpc(SendTo.Owner)]
        public void TeleportRpc(Vector3 position, Quaternion rotation)
        {
            if (_cc != null) _cc.enabled = false;
            transform.SetPositionAndRotation(position, rotation);
            if (_netTransform != null) _netTransform.Teleport(position, rotation, transform.localScale);
            if (_cc != null) _cc.enabled = _alive.Value;
        }

        public void SendShot(Vector3 origin, Vector3 direction) => ShootRpc(origin, direction);

        [Rpc(SendTo.Server)]
        void ShootRpc(Vector3 origin, Vector3 direction, RpcParams rpcParams = default)
        {
            if (rpcParams.Receive.SenderClientId != OwnerClientId) return;
            if (PropHuntNetGame.Instance != null) PropHuntNetGame.Instance.ServerHandleShot(this, origin, direction);
        }

        [Rpc(SendTo.Everyone)]
        public void ShotFxRpc(Vector3 end, byte kind)
        {
            if (_hunterCtl == null) return;
            _hunterCtl.ShowShot(end);
            if (IsOwner) _hunterCtl.OnOnlineShotResult(kind);
        }

        public void SendTaunt(byte clip, float pitch) => TauntRpc(clip, pitch);

        [Rpc(SendTo.Everyone)]
        void TauntRpc(byte clip, float pitch)
        {
            var taunt = GetComponent<TauntAbility>();
            if (taunt != null) taunt.PlayLocal(clip, pitch);
        }

        void Update()
        {
            if (!IsSpawned || _controller == null) return;

            if (IsOwner)
            {
                // Camera direction for the TV, ~10 times per second when it changes
                var cam = Camera.main;
                if (cam != null && Time.unscaledTime >= _nextAimSync)
                {
                    Vector3 e = cam.transform.eulerAngles;
                    var aim = new Vector2(e.y, e.x > 180f ? e.x - 360f : e.x);
                    if ((aim - _aim.Value).sqrMagnitude > 1f)
                    {
                        _aim.Value = aim;
                        _nextAimSync = Time.unscaledTime + 0.1f;
                    }
                }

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
