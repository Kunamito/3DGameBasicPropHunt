using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>Door rotating around this object's pivot. Interact or call Toggle() from an event.</summary>
    public class Door : Interactable
    {
        public float openAngle = 100f;
        public float speed = 4f;
        public bool locked = false;

        bool _open;
        Quaternion _closedRot;

        public override string Prompt => locked ? "Locked (use the button)" : (_open ? "Close door" : "Open door");
        public override bool CanInteract(PlayerInteractor interactor) => true;

        protected override void Awake()
        {
            base.Awake();
            _closedRot = transform.localRotation;
        }

        public override void Interact(PlayerInteractor interactor)
        {
            if (!locked) Toggle();
        }

        public void Toggle() => _open = !_open;

        void Update()
        {
            Quaternion target = _open ? _closedRot * Quaternion.Euler(0f, openAngle, 0f) : _closedRot;
            transform.localRotation = Quaternion.Slerp(transform.localRotation, target, 1f - Mathf.Exp(-speed * Time.deltaTime));
        }
    }
}
