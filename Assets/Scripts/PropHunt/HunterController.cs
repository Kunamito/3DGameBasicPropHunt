using System;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Net;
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
    public enum ShotKind { Miss, Hider, Penalty }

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

        public void SetHealth(float value)
        {
            float previous = Health;
            Health = Mathf.Clamp(value, 0f, maxHealth);
            if (Health <= 0f && previous > 0f) Died?.Invoke();
        }

        public void ShowShot(Vector3 end)
        {
            if (_tracer != null) _tracer.Show(transform.position + Vector3.up * 1.4f, end);
        }

        public void OnOnlineShotResult(byte kind)
        {
            if (kind == 1) PlayerDebugHUD.ShowMessage("Hit!", 1.2f);
            else if (kind == 2) PlayerDebugHUD.ShowMessage("Prop eliminated!", 1.2f);
            else if (kind == 3) PlayerDebugHUD.ShowMessage($"It was just an object... -{wrongPropPenalty:0} HP", 1.2f);
        }

        public ShotKind CastShot(Vector3 origin, Vector3 dir, out Hider hider, out Vector3 end)
        {
            hider = null;
            end = origin + dir * range;
            var hits = Physics.RaycastAll(origin, dir, range, mask, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;

                var target = h.collider.GetComponentInParent<Hider>();
                if (target != null)
                {
                    if (!target.IsAlive) continue;
                    end = h.point;
                    hider = target;
                    return ShotKind.Hider;
                }

                if (h.collider.isTrigger) continue;
                end = h.point;
                if (h.collider.GetComponentInParent<PropDecoy>() != null || h.collider.GetComponentInParent<PhysicsPickup>() != null)
                    return ShotKind.Penalty;
                return ShotKind.Miss;
            }
            return ShotKind.Miss;
        }

        void Fire()
        {
            if (!CanShoot || !IsAlive || _wasHolding || Time.time < _nextFire) return;
            if (UiBlock.Active) return; // clicking in a menu must not shoot
            if (interactor != null && interactor.Held != null) return;
            if (cameraTransform == null) return;
            _nextFire = Time.time + fireCooldown;
            NoiseSystem.Emit(transform.position, 28f, true, gameObject, false, NoiseKind.Shot);

            Vector3 origin = cameraTransform.position;
            Vector3 dir = cameraTransform.forward;

            var net = PropHuntNetGame.Instance;
            if (net != null && net.Active && NetworkPlayer.Local != null)
            {
                NetworkPlayer.Local.SendShot(origin, dir);
                return;
            }

            var kind = CastShot(origin, dir, out Hider hider, out Vector3 end);
            if (kind == ShotKind.Hider)
            {
                hider.TakeDamage(damage, "You");
                HitHider?.Invoke(hider);
                PlayerDebugHUD.ShowMessage(hider.IsAlive ? "Hit!" : "Prop eliminated!", 1.2f);
            }
            else if (kind == ShotKind.Penalty) ApplyPenalty();

            if (_tracer != null) _tracer.Show(transform.position + Vector3.up * 1.4f, end);
        }

        void ApplyPenalty()
        {
            Health = Mathf.Max(0f, Health - wrongPropPenalty);
            PlayerDebugHUD.ShowMessage($"It was just an object... -{wrongPropPenalty:0} HP", 1.2f);
            if (!IsAlive) Died?.Invoke();
        }
    }
}
