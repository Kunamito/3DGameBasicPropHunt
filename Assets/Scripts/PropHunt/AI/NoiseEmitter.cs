using PropHunt.Player;
using UnityEngine;

namespace PropHunt.Hunt
{
    [DisallowMultipleComponent]
    public class NoiseEmitter : MonoBehaviour
    {
        public float interval = 0.45f;
        public float crouchRadius = 1.5f;
        public float walkRadius = 4f;
        public float jogRadius = 9f;
        public float sprintRadius = 15f;
        public float landRadius = 11f;

        PlayerController _player;
        Vector3 _last;
        float _next;
        float _airTime;

        bool FromHunter
        {
            get
            {
                if (GetComponent<HunterBot>() != null) return true;
                var controller = GetComponent<HunterController>();
                return controller != null && controller.enabled;
            }
        }

        void Awake() => _player = GetComponent<PlayerController>();

        void OnEnable()
        {
            _last = transform.position;
            _airTime = 0f;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 p = transform.position;
            Vector3 d = p - _last;
            _last = p;
            d.y = 0f;
            float speed = d.magnitude / dt;
            if (speed > 40f) return;

            bool grounded = _player == null || _player.IsGrounded;
            if (!grounded)
            {
                _airTime += dt;
                return;
            }
            if (_airTime > 0.3f) NoiseSystem.Emit(p, landRadius, FromHunter, gameObject);
            _airTime = 0f;

            if (speed < 0.6f || Time.time < _next) return;
            _next = Time.time + interval;
            NoiseSystem.Emit(p, RadiusFor(speed), FromHunter, gameObject);
        }

        float RadiusFor(float speed)
        {
            if (_player != null)
            {
                switch (_player.Mode)
                {
                    case MovementMode.Crouch: return crouchRadius;
                    case MovementMode.Walk: return walkRadius;
                    case MovementMode.Sprint: return sprintRadius;
                    default: return jogRadius;
                }
            }
            if (speed > 5f) return sprintRadius;
            if (speed > 3f) return jogRadius;
            return walkRadius;
        }
    }
}
