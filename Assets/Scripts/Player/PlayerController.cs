using PropHunt.Input;
using PropHunt.Interaction;
using UnityEngine;

namespace PropHunt.Player
{
    public enum MovementMode { Walk, Jog, Sprint, Crouch }
    public enum MovementState { Grounded, Airborne, Sliding, Dashing, Climbing, Swimming }

    /// <summary>
    /// Features 11, 12, 13 - CharacterController based, camera-relative movement.
    ///  - Acceleration / deceleration, smooth rotation, modes Walk / Jog / Sprint / Crouch
    ///  - Jump variants: variable height, coyote time, jump buffer, double jump, slide jump, wall jump
    ///  - Dash (ground + 1 air dash), slide, climb (on Climbable surfaces), swim (in WaterVolume)
    ///  - Pushes rigidbodies it walks into
    /// Pivot of the object = feet of the character.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class PlayerController : MonoBehaviour
    {
        [Header("References")]
        public PlayerInputReader input;
        public Transform cameraTransform;
        [Tooltip("Visual mesh scaled when crouching (optional)")]
        public Transform visual;

        [Header("Speeds (11)")]
        public float walkSpeed = 2f;
        public float jogSpeed = 4.5f;
        public float sprintSpeed = 7.5f;
        public float crouchSpeed = 2f;
        public float acceleration = 30f;
        public float deceleration = 40f;
        [Range(0f, 1f)] public float airControl = 0.35f;
        public float rotationSpeed = 720f;
        [Tooltip("Set by the camera: face the camera direction (first person / aiming) instead of the movement direction")]
        public bool alignToCamera;
        /// <summary>Ignores movement and keeps position + rotation (hider locked in place, or watching another hider).</summary>
        public bool HoldPosition { get; set; }

        [Header("Jump (12)")]
        public float gravity = -25f;
        public float fallGravityMultiplier = 1.6f;
        public float jumpHeight = 1.4f;
        public int maxAirJumps = 1;
        public float coyoteTime = 0.12f;
        public float jumpBufferTime = 0.12f;
        [Range(0f, 1f)] public float jumpCutMultiplier = 0.5f;
        public float slideJumpBoost = 3f;

        [Header("Dash (12)")]
        public float dashSpeed = 18f;
        public float dashDuration = 0.18f;
        public float dashCooldown = 0.7f;

        [Header("Slide (12)")]
        public float slideMinSpeed = 5f;
        public float slideBoost = 2f;
        public float slideFriction = 6f;

        [Header("Climb (12)")]
        public float climbSpeed = 2.5f;
        public float wallJumpPush = 6f;
        public float ledgeVaultUp = 8.5f;

        [Header("Swim (12)")]
        public float swimSpeed = 3.5f;
        public float swimAcceleration = 8f;
        public float buoyancy = 6f;
        [Tooltip("Height above the feet considered as the chest (for water detection)")]
        public float chestHeight = 1.2f;

        [Header("Capsule")]
        public float standHeight = 1.8f;
        public float crouchHeight = 1.0f;

        [Header("Physics push")]
        public float pushPower = 2.5f;

        // ---- Public state (read by HUD / other scripts) ----
        public MovementMode Mode { get; private set; } = MovementMode.Jog;
        public MovementState State { get; private set; } = MovementState.Grounded;
        public bool IsGrounded { get; private set; }
        public Vector3 Velocity => _velocity;
        public float HorizontalSpeed => new Vector3(_velocity.x, 0f, _velocity.z).magnitude;
        public string LastAction { get; private set; } = "-";

        CharacterController _cc;
        float _baseRadius;
        bool _bodyOverride;
        Vector3 _velocity;
        Vector3 _inputDir;
        bool _walkToggled;

        float _coyoteTimer, _jumpBufferTimer, _dashCooldownTimer, _dashTimer, _climbCooldownTimer;
        int _airJumpsLeft;
        bool _airDashAvailable = true;
        Vector3 _dashDir;
        Vector3 _wallNormal;
        float _waterSurfaceY;

        void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _cc.height = standHeight;
            _cc.center = Vector3.up * standHeight * 0.5f;
            _baseRadius = _cc.radius;
            if (input == null) input = GetComponent<PlayerInputReader>();
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
        }

        void OnEnable()
        {
            input.JumpPressed += OnJumpPressed;
            input.JumpReleased += OnJumpReleased;
            input.DashPressed += OnDashPressed;
            input.WalkTogglePressed += OnWalkToggle;
        }

        void OnDisable()
        {
            input.JumpPressed -= OnJumpPressed;
            input.JumpReleased -= OnJumpReleased;
            input.DashPressed -= OnDashPressed;
            input.WalkTogglePressed -= OnWalkToggle;
        }

        // ----------------------------------------------------------------- input callbacks

        void OnJumpPressed() => _jumpBufferTimer = jumpBufferTime;

        void OnJumpReleased()
        {
            // Variable jump height: releasing early cuts the ascent
            if (State == MovementState.Airborne && _velocity.y > 0f)
                _velocity.y *= jumpCutMultiplier;
        }

        void OnWalkToggle()
        {
            _walkToggled = !_walkToggled;
            LastAction = _walkToggled ? "Walk mode ON" : "Walk mode OFF";
        }

        void OnDashPressed()
        {
            if (_dashCooldownTimer > 0f) return;
            if (State == MovementState.Climbing || State == MovementState.Swimming || State == MovementState.Dashing) return;
            if (!IsGrounded && !_airDashAvailable) return;

            if (!IsGrounded) _airDashAvailable = false;
            _dashDir = _inputDir.sqrMagnitude > 0.01f ? _inputDir.normalized : transform.forward;
            _dashTimer = dashDuration;
            _dashCooldownTimer = dashCooldown;
            State = MovementState.Dashing;
            LastAction = IsGrounded ? "Dash" : "Air dash";
        }

        // ----------------------------------------------------------------- main loop

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (HoldPosition)
            {
                _velocity = Vector3.zero;
                return;
            }

            _inputDir = CameraRelative(input.Move);
            _jumpBufferTimer -= dt;
            _coyoteTimer -= dt;
            _dashCooldownTimer -= dt;
            _climbCooldownTimer -= dt;

            bool inWater = CheckWater(out _waterSurfaceY, out WaterVolume enteredWater);
            if (inWater && State != MovementState.Swimming && State != MovementState.Dashing
                && transform.position.y + chestHeight < _waterSurfaceY)
            {
                State = MovementState.Swimming;
                _velocity *= 0.4f;
                LastAction = "Enter water";
                if (enteredWater != null) enteredWater.PlaySplash(transform.position);
            }

            switch (State)
            {
                case MovementState.Dashing: UpdateDash(dt); break;
                case MovementState.Sliding: UpdateSlide(dt); break;
                case MovementState.Climbing: UpdateClimb(dt); break;
                case MovementState.Swimming: UpdateSwim(dt, inWater); break;
                default: UpdateLocomotion(dt); break;
            }

            CollisionFlags flags = _cc.Move(_velocity * dt);
            IsGrounded = _cc.isGrounded;
            if ((flags & CollisionFlags.Above) != 0 && _velocity.y > 0f) _velocity.y = 0f;

            UpdateCapsule(dt);
        }

        // ----------------------------------------------------------------- Grounded / Airborne

        void UpdateLocomotion(float dt)
        {
            if (IsGrounded)
            {
                _coyoteTimer = coyoteTime;
                _airJumpsLeft = maxAirJumps;
                _airDashAvailable = true;
            }

            Mode = ResolveMode();

            // Horizontal: accelerate towards the target velocity
            Vector3 horizontal = new Vector3(_velocity.x, 0f, _velocity.z);
            Vector3 target = _inputDir * SpeedFor(Mode);
            float rate = target.sqrMagnitude > 0.01f ? acceleration : deceleration;
            if (!IsGrounded) rate *= airControl;
            horizontal = Vector3.MoveTowards(horizontal, target, rate * dt);

            FaceDirection(_inputDir, dt);

            // Vertical
            if (IsGrounded && _velocity.y < 0f) _velocity.y = -2f;
            else _velocity.y += gravity * (_velocity.y < 0f ? fallGravityMultiplier : 1f) * dt;

            _velocity = new Vector3(horizontal.x, _velocity.y, horizontal.z);

            if (_jumpBufferTimer > 0f) TryJump();

            // Slide: crouch while running fast on the ground
            if (IsGrounded && input.CrouchAction.WasPressedThisFrame() && horizontal.magnitude >= slideMinSpeed)
            {
                Vector3 dir = horizontal.normalized;
                _velocity = dir * (horizontal.magnitude + slideBoost) + Vector3.up * _velocity.y;
                State = MovementState.Sliding;
                LastAction = "Slide";
                return;
            }

            // Climb: push towards a Climbable surface
            if (_climbCooldownTimer <= 0f && TryFindClimbable(out RaycastHit wallHit))
            {
                StartClimb(wallHit);
                return;
            }

            State = IsGrounded ? MovementState.Grounded : MovementState.Airborne;
        }

        MovementMode ResolveMode()
        {
            if (input.CrouchHeld || (Mode == MovementMode.Crouch && !CanStand())) return MovementMode.Crouch;
            if (_walkToggled) return MovementMode.Walk;
            if (input.SprintHeld && _inputDir.sqrMagnitude > 0.01f) return MovementMode.Sprint;
            return MovementMode.Jog;
        }

        float SpeedFor(MovementMode mode) => mode switch
        {
            MovementMode.Walk => walkSpeed,
            MovementMode.Sprint => sprintSpeed,
            MovementMode.Crouch => crouchSpeed,
            _ => jogSpeed
        };

        void TryJump()
        {
            float jumpVelocity = Mathf.Sqrt(2f * jumpHeight * -gravity);

            if (_coyoteTimer > 0f)
            {
                _velocity.y = jumpVelocity;
                if (State == MovementState.Sliding)
                {
                    Vector3 h = new Vector3(_velocity.x, 0f, _velocity.z);
                    _velocity += h.normalized * slideJumpBoost;
                    LastAction = "Slide jump";
                }
                else LastAction = IsGrounded ? "Jump" : "Coyote jump";
            }
            else if (_airJumpsLeft > 0)
            {
                _airJumpsLeft--;
                _velocity.y = jumpVelocity * 0.9f;
                // Double jump lets you redirect instantly
                if (_inputDir.sqrMagnitude > 0.01f)
                {
                    Vector3 h = _inputDir * Mathf.Max(SpeedFor(Mode), HorizontalSpeed);
                    _velocity = new Vector3(h.x, _velocity.y, h.z);
                }
                LastAction = "Double jump";
            }
            else return;

            _coyoteTimer = 0f;
            _jumpBufferTimer = 0f;
            State = MovementState.Airborne;
        }

        // ----------------------------------------------------------------- Dash

        void UpdateDash(float dt)
        {
            _dashTimer -= dt;
            _velocity = _dashDir * dashSpeed; // no gravity during the dash
            FaceDirection(_dashDir, dt);

            if (_dashTimer <= 0f)
            {
                _velocity = _dashDir * jogSpeed;
                State = IsGrounded ? MovementState.Grounded : MovementState.Airborne;
            }
        }

        // ----------------------------------------------------------------- Slide

        void UpdateSlide(float dt)
        {
            Vector3 h = new Vector3(_velocity.x, 0f, _velocity.z);
            float speed = Mathf.Max(0f, h.magnitude - slideFriction * dt);
            Vector3 dir = h.sqrMagnitude > 0.001f ? h.normalized : transform.forward;
            // Small steering
            if (_inputDir.sqrMagnitude > 0.01f)
                dir = Vector3.RotateTowards(dir, _inputDir, 1.5f * dt, 0f);

            _velocity.y = IsGrounded ? -2f : _velocity.y + gravity * dt;
            _velocity = dir * speed + Vector3.up * _velocity.y;
            FaceDirection(dir, dt);

            if (IsGrounded) _coyoteTimer = coyoteTime;
            if (_jumpBufferTimer > 0f) { TryJump(); return; }

            if (!IsGrounded) { State = MovementState.Airborne; return; }
            if (speed <= crouchSpeed || !input.CrouchHeld)
            {
                Mode = MovementMode.Crouch;
                State = MovementState.Grounded;
            }
        }

        // ----------------------------------------------------------------- Climb

        Vector3 ChestPoint => transform.position + Vector3.up * (_cc.height * 0.6f);

        bool TryFindClimbable(out RaycastHit hit)
        {
            hit = default;
            if (_inputDir.sqrMagnitude < 0.01f) return false;
            if (!Physics.Raycast(ChestPoint, _inputDir.normalized, out hit, _cc.radius + 0.4f, ~0, QueryTriggerInteraction.Ignore))
                return false;
            if (hit.collider.GetComponentInParent<Climbable>() == null) return false;
            return Vector3.Dot(_inputDir.normalized, -hit.normal) > 0.5f;
        }

        void StartClimb(RaycastHit hit)
        {
            _wallNormal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;
            _velocity = Vector3.zero;
            _airJumpsLeft = maxAirJumps;
            _airDashAvailable = true;
            State = MovementState.Climbing;
            LastAction = "Climb";
        }

        void UpdateClimb(float dt)
        {
            Vector2 m = input.Move;
            transform.rotation = Quaternion.LookRotation(-_wallNormal, Vector3.up);

            // Wall jump
            if (_jumpBufferTimer > 0f)
            {
                _jumpBufferTimer = 0f;
                _velocity = _wallNormal * wallJumpPush + Vector3.up * Mathf.Sqrt(2f * jumpHeight * -gravity);
                transform.rotation = Quaternion.LookRotation(_wallNormal, Vector3.up);
                ExitClimb("Wall jump");
                return;
            }

            // Let go
            if (input.CrouchAction.WasPressedThisFrame()) { _velocity = _wallNormal * 1.5f; ExitClimb("Let go"); return; }

            // Still on the wall ?
            bool onWall = Physics.Raycast(ChestPoint, -_wallNormal, out RaycastHit hit, _cc.radius + 0.6f, ~0, QueryTriggerInteraction.Ignore)
                          && hit.collider.GetComponentInParent<Climbable>() != null;
            if (onWall) _wallNormal = new Vector3(hit.normal.x, 0f, hit.normal.z).normalized;

            if (!onWall)
            {
                if (m.y > 0.1f)
                {
                    // Reached the top: vault onto the ledge
                    _velocity = Vector3.up * ledgeVaultUp - _wallNormal * 4f;
                    ExitClimb("Ledge vault");
                }
                else ExitClimb("Fell off");
                return;
            }

            if (IsGrounded && m.y < -0.1f) { _velocity = Vector3.zero; ExitClimb("Climb down"); return; }

            Vector3 right = Vector3.Cross(_wallNormal, Vector3.up);
            _velocity = Vector3.up * (m.y * climbSpeed) + right * (m.x * climbSpeed) - _wallNormal * 1f;
        }

        void ExitClimb(string label)
        {
            _climbCooldownTimer = 0.35f;
            State = MovementState.Airborne;
            LastAction = label;
        }

        // ----------------------------------------------------------------- Swim

        bool CheckWater(out float surfaceY, out WaterVolume volume)
        {
            surfaceY = float.MinValue;
            volume = null;
            var hits = Physics.OverlapSphere(transform.position + Vector3.up * 0.5f, 0.3f, ~0, QueryTriggerInteraction.Collide);
            foreach (var c in hits)
            {
                var water = c.GetComponent<WaterVolume>();
                if (water != null) { surfaceY = water.SurfaceY; volume = water; return true; }
            }
            return false;
        }

        void UpdateSwim(float dt, bool inWater)
        {
            Mode = MovementMode.Jog;
            float chestY = transform.position.y + chestHeight;

            if (!inWater) { State = MovementState.Airborne; LastAction = "Leave water"; return; }

            // 3D movement following the camera
            Vector2 m = input.Move;
            Vector3 camFwd = cameraTransform != null ? cameraTransform.forward : transform.forward;
            Vector3 camRight = cameraTransform != null ? cameraTransform.right : transform.right;
            Vector3 dir = camFwd * m.y + camRight * m.x;
            if (input.JumpHeld) dir += Vector3.up;
            if (input.CrouchHeld) dir += Vector3.down;
            dir = Vector3.ClampMagnitude(dir, 1f);

            Vector3 target = dir * swimSpeed;
            // Buoyancy: float back up when idle
            bool atSurface = chestY >= _waterSurfaceY - 0.15f;
            if (Mathf.Abs(dir.y) < 0.1f && !atSurface) target.y += buoyancy * 0.3f;
            _velocity = Vector3.MoveTowards(_velocity, target, swimAcceleration * dt);

            // Do not leave the water by floating
            if (atSurface && _velocity.y > 0f && !input.JumpHeld) _velocity.y = 0f;

            Vector3 flat = new Vector3(dir.x, 0f, dir.z);
            FaceDirection(flat, dt);

            // Jump out of the water when at the surface
            if (atSurface && _jumpBufferTimer > 0f)
            {
                _jumpBufferTimer = 0f;
                _velocity.y = Mathf.Sqrt(2f * jumpHeight * 1.3f * -gravity);
                State = MovementState.Airborne;
                LastAction = "Water jump";
                return;
            }

            // Walked out in shallow water
            if (IsGrounded && chestY > _waterSurfaceY + 0.2f) State = MovementState.Grounded;
        }

        // ----------------------------------------------------------------- Helpers

        Vector3 CameraRelative(Vector2 move)
        {
            if (move.sqrMagnitude < 0.0001f) return Vector3.zero;
            Transform reference = cameraTransform != null ? cameraTransform : transform;
            Vector3 fwd = Vector3.ProjectOnPlane(reference.forward, Vector3.up).normalized;
            Vector3 right = Vector3.ProjectOnPlane(reference.right, Vector3.up).normalized;
            return Vector3.ClampMagnitude(fwd * move.y + right * move.x, 1f);
        }

        void FaceDirection(Vector3 dir, float dt)
        {
            if (alignToCamera && cameraTransform != null)
            {
                transform.rotation = Quaternion.Euler(0f, cameraTransform.eulerAngles.y, 0f);
                return;
            }
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            Quaternion target = Quaternion.LookRotation(dir.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, rotationSpeed * dt);
        }

        bool CanStand()
        {
            if (_bodyOverride) return true;
            float r = _cc.radius * 0.9f;
            Vector3 origin = transform.position + Vector3.up * (_cc.radius);
            return !Physics.SphereCast(origin, r, Vector3.up, out _, standHeight - _cc.radius * 2f + 0.05f, ~0, QueryTriggerInteraction.Ignore);
        }

        public void SetBodyOverride(float height, float radius)
        {
            _bodyOverride = true;
            float r = Mathf.Clamp(radius, 0.12f, _baseRadius);
            float h = Mathf.Clamp(height, r * 2f + 0.02f, standHeight);
            _cc.radius = r;
            _cc.height = h;
            _cc.center = Vector3.up * h * 0.5f;
        }

        public void ClearBodyOverride()
        {
            if (!_bodyOverride) return;
            _bodyOverride = false;
            _cc.radius = _baseRadius;
        }

        void UpdateCapsule(float dt)
        {
            if (_bodyOverride) return;
            bool small = State == MovementState.Sliding || (Mode == MovementMode.Crouch && State != MovementState.Swimming);
            float targetHeight = small ? crouchHeight : standHeight;
            float h = Mathf.MoveTowards(_cc.height, targetHeight, 8f * dt);
            _cc.height = h;
            _cc.center = Vector3.up * h * 0.5f;

            if (visual != null)
            {
                visual.localScale = new Vector3(1f, h / standHeight, 1f);
                visual.localPosition = Vector3.up * h * 0.5f;
            }
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            Rigidbody body = hit.collider.attachedRigidbody;
            if (body == null || hit.moveDirection.y < -0.3f) return;
            Vector3 pushDir = new Vector3(hit.moveDirection.x, 0f, hit.moveDirection.z);
            // Networked props are simulated by the host (kinematic replicas on clients): ask the prop to be pushed.
            if (body.TryGetComponent(out PhysicsPickup pickup))
            {
                if (!pickup.IsHeld) pickup.Push(pushDir * pushPower);
                return;
            }
            if (body.isKinematic) return;
            body.linearVelocity = pushDir * pushPower;
        }
    }
}
