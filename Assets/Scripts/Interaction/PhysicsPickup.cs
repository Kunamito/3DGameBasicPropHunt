using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>Rigidbody object that can be picked up, carried, dropped and thrown.</summary>
    [RequireComponent(typeof(Rigidbody))]
    public class PhysicsPickup : Interactable
    {
        public float followStrength = 15f;
        public float maxCarryDistance = 3f;

        Rigidbody _rb;
        PlayerInteractor _holder;

        public bool IsHeld => _holder != null;
        public override string Prompt => "Pick up " + name;
        public override bool CanInteract(PlayerInteractor interactor) => !IsHeld;

        protected override void Awake()
        {
            base.Awake();
            _rb = GetComponent<Rigidbody>();
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        public override void Interact(PlayerInteractor interactor)
        {
            _holder = interactor;
            _rb.useGravity = false;
            _rb.angularDamping = 10f;
            interactor.SetHeld(this);
        }

        void FixedUpdate()
        {
            if (!IsHeld) return;
            Transform hold = _holder.holdPoint != null ? _holder.holdPoint : _holder.transform;
            Vector3 toTarget = hold.position - _rb.position;
            if (toTarget.magnitude > maxCarryDistance) { _holder.SetHeld(null); Drop(); return; }
            _rb.linearVelocity = toTarget * followStrength;
        }

        public void Drop()
        {
            _holder = null;
            _rb.useGravity = true;
            _rb.angularDamping = 0.05f;
        }

        public void Throw(Vector3 velocityChange)
        {
            Drop();
            _rb.AddForce(velocityChange, ForceMode.VelocityChange);
        }
    }
}
