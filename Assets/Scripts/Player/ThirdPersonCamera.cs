using System.Collections.Generic;
using PropHunt.Input;
using UnityEngine;
using UnityEngine.Rendering;

namespace PropHunt.Player
{
    /// <summary>
    /// Feature 13 - orbit camera used as reference for camera-relative movement.
    /// Mouse / right stick orbit, collision avoidance with a sphere cast.
    /// Skill 23 - camera mechanics:
    ///  - Zoom (hold right click / LT): narrower field of view, closer over-the-shoulder view, slower look.
    ///  - First / third person toggle ([V] / R3): in first person the own body only casts shadows.
    ///  - Camera shake (flashbang).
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

        [Header("Zoom (skill 23)")]
        [Tooltip("Field of view divided by this while zooming")]
        public float zoomFactor = 2.2f;
        public float zoomDistance = 1.8f;
        public float shoulderOffset = 0.55f;
        public float zoomSpeed = 10f;

        [Header("First person")]
        public bool startInFirstPerson;
        [Tooltip("Eye height as a fraction of the character controller height")]
        public float eyeRatio = 0.92f;
        public float viewSwitchSpeed = 8f;

        static float _shake;

        float _yaw;
        float _pitch = 15f;
        bool _cursorLocked = true;
        Vector3 _pivot;
        bool _hasPivot;
        Camera _cam;
        float _baseFov = 60f;
        float _zoom;       // 0 = normal, 1 = zoomed
        float _fpBlend;    // 0 = third person, 1 = first person
        PlayerInputReader _boundInput;
        readonly Dictionary<Renderer, ShadowCastingMode> _hidden = new();

        public float Yaw => _yaw;
        public bool FirstPerson { get; private set; }
        public bool Zooming => _zoom > 0.5f;

        /// <summary>Adds some camera shake (decays quickly).</summary>
        public static void AddShake(float amount) => _shake = Mathf.Clamp(_shake + amount, 0f, 1.5f);

        void Awake()
        {
            _cam = GetComponent<Camera>();
            if (_cam != null) _baseFov = _cam.fieldOfView;
            FirstPerson = startInFirstPerson;
            _fpBlend = FirstPerson ? 1f : 0f;
        }

        void Start()
        {
            if (target != null) _yaw = target.eulerAngles.y;
            SetCursorLock(true);
            BindInput(input);
        }

        void OnDestroy()
        {
            BindInput(null);
            RestoreHidden();
        }

        /// <summary>Called when the local player spawns (the player no longer exists in the scene at edit time).</summary>
        public void SetTarget(Transform newTarget, PlayerInputReader reader)
        {
            if (newTarget != target) RestoreHidden();
            target = newTarget;
            BindInput(reader);
            _hasPivot = false;
            if (newTarget != null) _yaw = newTarget.eulerAngles.y;
            SetCursorLock(true);
        }

        void BindInput(PlayerInputReader reader)
        {
            if (_boundInput != null) _boundInput.CameraViewPressed -= ToggleView;
            input = reader;
            _boundInput = reader;
            if (_boundInput != null) _boundInput.CameraViewPressed += ToggleView;
        }

        public void ToggleView()
        {
            FirstPerson = !FirstPerson;
            if (!FirstPerson) RestoreHidden();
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
            float dt = Time.unscaledDeltaTime;

            // --- Zoom + view blend
            bool wantZoom = _cursorLocked && input.enabled && input.ZoomHeld;
            _zoom = Mathf.MoveTowards(_zoom, wantZoom ? 1f : 0f, zoomSpeed * dt);
            _fpBlend = Mathf.MoveTowards(_fpBlend, FirstPerson ? 1f : 0f, viewSwitchSpeed * dt);
            float zoomEase = _zoom * _zoom * (3f - 2f * _zoom);
            if (_cam != null) _cam.fieldOfView = Mathf.Lerp(_baseFov, _baseFov / zoomFactor, zoomEase);

            if (_cursorLocked && Time.timeScale > 0f)
            {
                // Slower look while zoomed in, for precise aiming
                Vector2 look = input.GetLookDelta() * Mathf.Lerp(1f, 1f / zoomFactor, zoomEase);
                _yaw += look.x;
                _pitch = Mathf.Clamp(_pitch - look.y, FirstPerson ? -80f : minPitch, FirstPerson ? 85f : maxPitch);
            }

            // The character faces the aim direction in first person and while aiming
            var controller = target.GetComponent<PlayerController>();
            if (controller != null) controller.alignToCamera = FirstPerson || Zooming;

            Quaternion rot = Quaternion.Euler(_pitch, _yaw, 0f);

            // --- Pivot: shoulder (third person) or eyes (first person)
            Vector3 thirdPivot = target.position + Vector3.up * heightOffset;
            Vector3 eye = target.position + Vector3.up * EyeHeight();
            Vector3 targetPivot = Vector3.Lerp(thirdPivot, eye, _fpBlend);
            float smoothing = Mathf.Lerp(followSmoothing, 60f, _fpBlend);
            _pivot = _hasPivot
                ? Vector3.Lerp(_pivot, targetPivot, 1f - Mathf.Exp(-smoothing * dt))
                : targetPivot;
            _hasPivot = true;

            // Over-the-shoulder offset while zooming in third person
            Vector3 right = rot * Vector3.right;
            Vector3 pivot = _pivot + right * (shoulderOffset * zoomEase * (1f - _fpBlend));

            float wanted = Mathf.Lerp(distance, zoomDistance, zoomEase) * (1f - _fpBlend);
            Vector3 back = -(rot * Vector3.forward);
            float dist = wanted;
            if (wanted > 0.05f)
            {
                // Pull the camera in front of walls (ignores the player's own colliders)
                var hits = Physics.SphereCastAll(pivot, collisionRadius, back, wanted, collisionMask, QueryTriggerInteraction.Ignore);
                foreach (var h in hits)
                {
                    if (h.transform.IsChildOf(target) || h.collider.GetComponentInParent<PlayerController>() != null ||
                        h.rigidbody != null && !h.rigidbody.isKinematic) continue;
                    if (h.distance > 0f && h.distance < dist) dist = Mathf.Max(h.distance, 0.3f * (1f - _fpBlend));
                }
            }

            // --- Shake
            Vector3 shakeOffset = Vector3.zero;
            Quaternion shakeRot = Quaternion.identity;
            if (_shake > 0.001f)
            {
                float t = Time.unscaledTime * 35f;
                shakeOffset = new Vector3(Mathf.PerlinNoise(t, 0.1f) - 0.5f, Mathf.PerlinNoise(0.3f, t) - 0.5f, 0f) * (0.25f * _shake);
                shakeRot = Quaternion.Euler((Mathf.PerlinNoise(t, 5f) - 0.5f) * 6f * _shake, (Mathf.PerlinNoise(7f, t) - 0.5f) * 6f * _shake, 0f);
                _shake = Mathf.MoveTowards(_shake, 0f, 1.5f * dt);
            }

            transform.position = pivot + back * dist + rot * shakeOffset;
            transform.rotation = rot * shakeRot;

            UpdateBodyVisibility();
        }

        float EyeHeight()
        {
            var cc = target.GetComponent<CharacterController>();
            if (cc == null) return heightOffset;
            // Follows crouching and the prop size of a disguised hider
            return cc.center.y - cc.height * 0.5f + cc.height * eyeRatio;
        }

        // In first person, the own body only casts shadows (it would block the view)
        void UpdateBodyVisibility()
        {
            bool hide = _fpBlend > 0.6f;
            if (!hide)
            {
                if (_hidden.Count > 0) RestoreHidden();
                return;
            }
            foreach (var r in target.GetComponentsInChildren<Renderer>())
            {
                if (r is not MeshRenderer && r is not SkinnedMeshRenderer) continue; // keep lines / particles
                if (_hidden.ContainsKey(r)) continue;
                _hidden[r] = r.shadowCastingMode;
                r.shadowCastingMode = ShadowCastingMode.ShadowsOnly;
            }
        }

        void RestoreHidden()
        {
            foreach (var pair in _hidden)
                if (pair.Key != null) pair.Key.shadowCastingMode = pair.Value;
            _hidden.Clear();
        }
    }
}
