using PropHunt.Input;
using UnityEngine;

namespace PropHunt.Player
{
    /// <summary>
    /// Feature 13 - simple orbit camera used as reference for camera-relative movement.
    /// Mouse / right stick orbit, collision avoidance with a sphere cast.
    /// </summary>
    public class ThirdPersonCamera : MonoBehaviour
    {
        public Transform target;
        public PlayerInputReader input;

        [Header("Orbit")]
        public float distance = 4.5f;
        public float heightOffset = 1.5f;
        public float minPitch = -35f;
        public float maxPitch = 70f;
        public float followSmoothing = 15f;

        [Header("Collision")]
        public float collisionRadius = 0.25f;
        public LayerMask collisionMask = ~0;

        float _yaw;
        float _pitch = 15f;
        bool _cursorLocked = true;
        Vector3 _pivot;
        bool _hasPivot;

        public float Yaw => _yaw;

        void Start()
        {
            if (target != null) _yaw = target.eulerAngles.y;
            SetCursorLock(true);
        }

        /// <summary>Called when the local player spawns (the player no longer exists in the scene at edit time).</summary>
        public void SetTarget(Transform newTarget, PlayerInputReader reader)
        {
            target = newTarget;
            input = reader;
            _hasPivot = false;
            if (newTarget != null) _yaw = newTarget.eulerAngles.y;
            SetCursorLock(true);
        }

        public void SetCursorLock(bool locked)
        {
            _cursorLocked = locked;
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }

        void LateUpdate()
        {
            if (target == null || input == null) return;

            if (_cursorLocked)
            {
                Vector2 look = input.GetLookDelta();
                _yaw += look.x;
                _pitch = Mathf.Clamp(_pitch - look.y, minPitch, maxPitch);
            }

            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);
            Vector3 targetPivot = target.position + Vector3.up * heightOffset;
            _pivot = _hasPivot
                ? Vector3.Lerp(_pivot, targetPivot, 1f - Mathf.Exp(-followSmoothing * Time.deltaTime))
                : targetPivot;
            _hasPivot = true;

            // Pull the camera in front of walls (ignores the player's own colliders)
            Vector3 back = -(rot * Vector3.forward);
            float dist = distance;
            var hits = Physics.SphereCastAll(_pivot, collisionRadius, back, distance, collisionMask, QueryTriggerInteraction.Ignore);
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(target) || h.collider.GetComponentInParent<PlayerController>() != null ||
                    h.rigidbody != null && !h.rigidbody.isKinematic) continue;
                if (h.distance > 0f && h.distance < dist) dist = Mathf.Max(h.distance, 0.3f);
            }

            transform.position = _pivot + back * dist;
            transform.rotation = rot;
        }
    }
}
