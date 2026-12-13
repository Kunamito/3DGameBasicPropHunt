using PropHunt.Hunt;
using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Rigidbody object that can be picked up, carried, dropped and thrown.
    /// Online: the host simulates the body (clients see a kinematic replica through NetworkTransform/NetworkRigidbody)
    /// and owns "who is holding it". Players only send requests (pick up, drop, throw, push).
    /// Offline (no network session): works exactly as before.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class PhysicsPickup : Interactable
    {
        public float followStrength = 15f;
        public float maxCarryDistance = 3f;
        public float maxThrowSpeed = 20f;
        public float maxPushSpeed = 6f;

        const ulong NoHolder = ulong.MaxValue;

        readonly NetworkVariable<ulong> _holderId = new NetworkVariable<ulong>(NoHolder); // written by the host
        Rigidbody _rb;
        PlayerInteractor _offlineHolder;
        float _nextPushTime;

        public bool IsHeld => IsSpawned ? _holderId.Value != NoHolder : _offlineHolder != null;
        public override string Prompt => "Pick up " + name;
        public override bool CanInteract(PlayerInteractor interactor) => !IsHeld;

        protected override void Awake()
        {
            base.Awake();
            _rb = GetComponent<Rigidbody>();
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        public override void OnNetworkSpawn()
        {
            _holderId.OnValueChanged += OnHolderChanged;
            // Only the simulating side interpolates the body; replicas are smoothed by NetworkTransform.
            _rb.interpolation = IsServer ? RigidbodyInterpolation.Interpolate : RigidbodyInterpolation.None;
        }

        public override void OnNetworkDespawn()
        {
            _holderId.OnValueChanged -= OnHolderChanged;
        }

        // ------------------------------------------------------------------ requests from a player

        public override void Interact(PlayerInteractor interactor)
        {
            if (IsSpawned) PickUpRpc();
            else
            {
                _offlineHolder = interactor;
                BeginHold();
                interactor.SetHeld(this);
            }
        }

        public void Drop()
        {
            if (IsSpawned) DropRpc();
            else Release();
        }

        public void Throw(Vector3 velocityChange)
        {
            if (IsSpawned) ThrowRpc(velocityChange);
            else
            {
                Release();
                _rb.AddForce(velocityChange, ForceMode.VelocityChange);
            }
        }

        /// <summary>A player walked into the body: online the host applies the push.</summary>
        public void Push(Vector3 velocity)
        {
            if (IsHeld) return;
            if (!IsSpawned || IsServer)
            {
                _rb.linearVelocity = velocity;
                return;
            }
            if (Time.time < _nextPushTime) return; // limit request rate (the controller reports contact every frame)
            _nextPushTime = Time.time + 0.1f;
            PushRpc(velocity);
        }

        // ------------------------------------------------------------------ host side

        [Rpc(SendTo.Server)]
        void PickUpRpc(RpcParams rpcParams = default)
        {
            ulong sender = rpcParams.Receive.SenderClientId;
            if (_holderId.Value != NoHolder) return;                       // somebody else was faster
            if (!NetworkPlayer.IsNear(sender, transform.position, 6f)) return;
            _holderId.Value = sender;
            BeginHold();
        }

        [Rpc(SendTo.Server)]
        void DropRpc(RpcParams rpcParams = default)
        {
            if (_holderId.Value != rpcParams.Receive.SenderClientId) return;
            Release();
        }

        [Rpc(SendTo.Server)]
        void ThrowRpc(Vector3 velocityChange, RpcParams rpcParams = default)
        {
            if (_holderId.Value != rpcParams.Receive.SenderClientId) return;
            Release();
            _rb.AddForce(Vector3.ClampMagnitude(velocityChange, maxThrowSpeed), ForceMode.VelocityChange);
        }

        [Rpc(SendTo.Server)]
        void PushRpc(Vector3 velocity, RpcParams rpcParams = default)
        {
            if (IsHeld || !SenderInRange(rpcParams, 4f)) return;
            _rb.linearVelocity = Vector3.ClampMagnitude(velocity, maxPushSpeed);
        }

        void OnCollisionEnter(Collision collision)
        {
            float impact = collision.relativeVelocity.magnitude;
            if (impact < 3f) return;
            NoiseSystem.Emit(transform.position, Mathf.Min(16f, impact * 2.5f), false, gameObject);
        }

        void FixedUpdate()
        {
            if (IsSpawned && !IsServer) return; // replicas are kinematic, the host simulates
            if (!IsHeld) return;

            PlayerInteractor holder = CurrentHolder();
            if (holder == null) { Release(); return; } // holder left the game

            Transform hold = holder.holdPoint != null ? holder.holdPoint : holder.transform;
            Vector3 toTarget = hold.position - _rb.position;
            if (toTarget.magnitude > maxCarryDistance)
            {
                if (!IsSpawned) holder.SetHeld(null);
                Release();
                return;
            }
            _rb.linearVelocity = toTarget * followStrength;
        }

        PlayerInteractor CurrentHolder()
        {
            if (!IsSpawned) return _offlineHolder;
            if (_holderId.Value == NoHolder) return null;
            var p = NetworkPlayer.Find(_holderId.Value);
            return p != null ? p.Interactor : null;
        }

        void BeginHold()
        {
            _rb.useGravity = false;
            _rb.angularDamping = 10f;
        }

        void Release()
        {
            if (IsSpawned) _holderId.Value = NoHolder;
            else _offlineHolder = null;
            _rb.useGravity = true;
            _rb.angularDamping = 0.05f;
        }

        // ------------------------------------------------------------------ holder's own client

        void OnHolderChanged(ulong previous, ulong current)
        {
            // Keep the holder's PlayerInteractor (Held, throw/drop input) in sync with the host's decision.
            ulong me = NetworkManager != null ? NetworkManager.LocalClientId : NoHolder;
            var local = NetworkPlayer.Local != null ? NetworkPlayer.Local.Interactor : null;
            if (local == null) return;

            if (current == me) local.SetHeld(this);
            else if (previous == me) local.SetHeld(null);
        }
    }
}
