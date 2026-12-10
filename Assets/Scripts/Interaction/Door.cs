using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Door rotating around this object's pivot. Interact or call Toggle() from an event.
    /// Online: the host owns the open/closed state (replicated, late joiners get it), the motion is local.
    /// Offline (no network session): works exactly as before.
    /// </summary>
    public class Door : Interactable
    {
        public float openAngle = 100f;
        public float speed = 4f;
        public bool locked = false;

        readonly NetworkVariable<bool> _netOpen = new NetworkVariable<bool>(false); // written by the host
        bool _localOpen;                                                             // used when not networked
        Quaternion _closedRot;

        bool IsOpen => IsSpawned ? _netOpen.Value : _localOpen;

        public override string Prompt => locked ? "Locked (use the button)" : (IsOpen ? "Close door" : "Open door");
        public override bool CanInteract(PlayerInteractor interactor) => true;

        protected override void Awake()
        {
            base.Awake();
            _closedRot = transform.localRotation;
        }

        public override void Interact(PlayerInteractor interactor)
        {
            if (locked) return;
            if (IsSpawned) ToggleRpc();   // request: the host decides
            else _localOpen = !_localOpen;
        }

        /// <summary>Opens / closes the door regardless of the lock. Online only the host can change the state.</summary>
        public void Toggle()
        {
            if (IsSpawned)
            {
                if (IsServer) _netOpen.Value = !_netOpen.Value;
            }
            else _localOpen = !_localOpen;
        }

        [Rpc(SendTo.Server)]
        void ToggleRpc(RpcParams rpcParams = default)
        {
            if (locked || !SenderInRange(rpcParams)) return;
            _netOpen.Value = !_netOpen.Value;
        }

        void Update()
        {
            Quaternion target = IsOpen ? _closedRot * Quaternion.Euler(0f, openAngle, 0f) : _closedRot;
            transform.localRotation = Quaternion.Slerp(transform.localRotation, target, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }
    }
}
