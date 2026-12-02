using PropHunt.Input;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Feature 14 - finds interactables with a camera raycast first, then falls back to a
    /// proximity check (OverlapSphere) in front of the player. Also holds / throws pickups.
    /// </summary>
    public class PlayerInteractor : MonoBehaviour
    {
        public PlayerInputReader input;
        public Transform cameraTransform;
        public Transform holdPoint;

        [Header("Detection")]
        public float rayRange = 3.5f;          // measured from the player
        public float proximityRadius = 1.6f;
        public LayerMask mask = ~0;

        [Header("Throw")]
        public float throwForce = 12f;

        public Interactable Focused { get; private set; }
        public PhysicsPickup Held { get; private set; }
        public string DetectionMode { get; private set; } = "-";

        void Awake()
        {
            if (input == null) input = GetComponent<PlayerInputReader>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        }

        void OnEnable() { input.InteractPressed += OnInteract; input.ThrowPressed += OnThrow; }
        void OnDisable() { input.InteractPressed -= OnInteract; input.ThrowPressed -= OnThrow; }

        void Update()
        {
            Interactable found = Held == null ? FindTarget() : null;
            if (found != Focused)
            {
                if (Focused != null) Focused.SetHighlighted(false);
                Focused = found;
                if (Focused != null) Focused.SetHighlighted(true);
            }
        }

        Interactable FindTarget()
        {
            // 1) Raycast from the camera (what the player is aiming at)
            if (cameraTransform != null)
            {
                float camToPlayer = Vector3.Distance(cameraTransform.position, transform.position);
                var hits = Physics.RaycastAll(cameraTransform.position, cameraTransform.forward,
                    camToPlayer + rayRange, mask, QueryTriggerInteraction.Ignore);
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (var h in hits)
                {
                    if (h.transform.IsChildOf(transform)) continue;
                    var it = h.collider.GetComponentInParent<Interactable>();
                    if (it != null && it.CanInteract(this) &&
                        Vector3.Distance(h.point, transform.position + Vector3.up) <= rayRange)
                    {
                        DetectionMode = "Raycast";
                        return it;
                    }
                    break; // something else blocks the view
                }
            }

            // 2) Proximity: closest interactable in front of the player
            Interactable best = null;
            float bestScore = float.MaxValue;
            Vector3 center = transform.position + Vector3.up;
            foreach (var c in Physics.OverlapSphere(center, proximityRadius, mask, QueryTriggerInteraction.Ignore))
            {
                var it = c.GetComponentInParent<Interactable>();
                if (it == null || !it.CanInteract(this)) continue;
                Vector3 to = c.ClosestPoint(center) - center;
                if (to.sqrMagnitude > 0.0001f && Vector3.Dot(transform.forward, to.normalized) < 0.2f) continue;
                float score = to.sqrMagnitude;
                if (score < bestScore) { bestScore = score; best = it; }
            }
            DetectionMode = best != null ? "Proximity" : "-";
            return best;
        }

        void OnInteract()
        {
            if (Held != null) { Held.Drop(); Held = null; return; }
            if (Focused != null) Focused.Interact(this);
        }

        void OnThrow()
        {
            if (Held == null) return;
            Vector3 dir = cameraTransform != null ? cameraTransform.forward : transform.forward;
            Held.Throw(dir * throwForce);
            Held = null;
        }

        /// <summary>Called by PhysicsPickup when it is grabbed.</summary>
        public void SetHeld(PhysicsPickup pickup)
        {
            Held = pickup;
            if (Focused != null) { Focused.SetHighlighted(false); Focused = null; }
        }
    }
}
