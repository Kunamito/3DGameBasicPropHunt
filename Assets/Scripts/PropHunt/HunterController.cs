using System;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Ui;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>
    /// The player as the seeker. Shoots where the camera aims (crosshair) with the Throw action
    /// (left mouse / right trigger) when not holding an object.
    /// Hitting a hider damages it; hitting a real prop costs the hunter some health.
    /// Disabled by the game manager when the player plays as a hider.
    /// </summary>
    public class HunterController : MonoBehaviour, IHunter
    {
        public PlayerInputReader input;
        public PlayerInteractor interactor;
        public Transform cameraTransform;

        [Header("Weapon")]
        public float range = 40f;
        public float damage = 50f;
        public float fireCooldown = 0.35f;
        public LayerMask mask = ~0;

        [Header("Health")]
        public float maxHealth = 100f;
        [Tooltip("Health lost when shooting a real prop instead of a hider")]
        public float wrongPropPenalty = 10f;

        public float Health { get; private set; }
        public float MaxHealth => maxHealth;
        public bool IsAlive => Health > 0f;
        /// <summary>Set by the game manager (no shooting while the hiders hide).</summary>
        public bool CanShoot { get; set; } = true;

        public event Action<Hider> HitHider;
        public event Action Died;

        bool _wasHolding;
        float _nextFire;
        ShotTracer _tracer;

        void Awake()
        {
            if (input == null) input = GetComponent<PlayerInputReader>();
            if (interactor == null) interactor = GetComponent<PlayerInteractor>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            Health = maxHealth;
            _tracer = ShotTracer.Create(transform, new Color(1f, 0.9f, 0.3f, 1f), new Color(1f, 0.5f, 0.1f, 0.4f));
        }

        void OnEnable()
        {
            input.ThrowPressed += Fire;
            HuntRegistry.Register(this);
        }

        void OnDisable()
        {
            input.ThrowPressed -= Fire;
            HuntRegistry.Unregister(this);
        }

        // Remembered so that throwing a held object does not also fire a shot
        void LateUpdate() => _wasHolding = interactor != null && interactor.Held != null;

        public void ResetHunter() => Health = maxHealth;

        void Fire()
        {
            if (!CanShoot || !IsAlive || _wasHolding || Time.time < _nextFire) return;
            if (interactor != null && interactor.Held != null) return;
            if (cameraTransform == null) return;
            _nextFire = Time.time + fireCooldown;
            NoiseSystem.Emit(transform.position, 28f, true, gameObject);

            Vector3 origin = cameraTransform.position;
            Vector3 dir = cameraTransform.forward;
            Vector3 end = origin + dir * range;

            var hits = Physics.RaycastAll(origin, dir, range, mask, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;

                var hider = h.collider.GetComponentInParent<Hider>();
                if (hider != null)
                {
                    if (!hider.IsAlive) continue;
                    end = h.point;
                    hider.TakeDamage(damage);
                    HitHider?.Invoke(hider);
                    PlayerDebugHUD.ShowMessage(hider.IsAlive ? "Touché !" : "Prop éliminé !", 1.2f);
                    break;
                }

                if (h.collider.isTrigger) continue; // water, trigger zones...
                end = h.point;
                if (h.collider.GetComponentInParent<PropDecoy>() != null || h.collider.GetComponentInParent<PhysicsPickup>() != null)
                    ApplyPenalty();
                break;
            }

            if (_tracer != null) _tracer.Show(transform.position + Vector3.up * 1.4f, end);
        }

        void ApplyPenalty()
        {
            Health = Mathf.Max(0f, Health - wrongPropPenalty);
            PlayerDebugHUD.ShowMessage($"Ce n'était qu'un objet... -{wrongPropPenalty:0} PV", 1.2f);
            if (!IsAlive) Died?.Invoke();
        }
    }
}
