using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace PropHunt.Hunt
{
    /// <summary>
    /// AI seeker used when the player plays as a hider.
    ///  - Patrol  : wanders between props and random points of the level.
    ///  - Inspect : walks up to a visible prop it has not checked yet, looks at it, then decides to shoot or not
    ///              (more likely if it really is a hider: the AI "finds it suspicious").
    ///  - Chase   : a hider seen moving (not disguised) is chased and shot at.
    /// Like the player, it loses health when it shoots a real prop.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class HunterBot : MonoBehaviour, IHunter
    {
        enum State { Idle, Patrol, Inspect, Chase }

        [Header("Health")]
        public float maxHealth = 100f;
        public float wrongPropPenalty = 10f;

        [Header("Senses")]
        public float viewRange = 18f;
        public float viewAngle = 140f;
        public float eyeHeight = 1.6f;
        public float scanInterval = 0.3f;
        [Tooltip("Time a hider can stay out of sight before the bot gives up the chase")]
        public float loseTargetTime = 3f;
        [Tooltip("A prop that changed shape less than this many seconds ago is spotted if in view")]
        public float noticeChangeTime = 0.6f;

        [Header("Weapon")]
        public float damage = 50f;
        public float fireCooldown = 0.9f;
        [Range(0f, 1f)] public float hitChance = 0.65f;

        [Header("Prop guessing")]
        public float inspectDistance = 2.5f;
        public float inspectTime = 1.2f;
        [Range(0f, 1f)] public float suspectHiderChance = 0.5f;
        [Range(0f, 1f)] public float suspectDecoyChance = 0.15f;

        [Header("Patrol")]
        public float patrolRadius = 30f;
        public float patrolSpeed = 3.5f;
        public float chaseSpeed = 5.5f;

        public float Health { get; private set; }
        public float MaxHealth => maxHealth;
        public bool IsAlive => Health > 0f;
        public bool CanShoot { get; set; }
        public string StateLabel => _state.ToString();
        public event Action Died;

        NavMeshAgent _agent;
        ShotTracer _tracer;
        State _state = State.Idle;
        Vector3 _areaCenter;
        IReadOnlyList<Hider> _targets = Array.Empty<Hider>();

        Transform _inspectTarget;
        Hider _inspectHider;
        Hider _chaseTarget;
        float _nextScan, _nextFire, _inspectTimer, _lastSeenTime, _stuckTimer;
        Vector3 _lastSeenPos;
        // Props already checked, with their position at that time (a hider that moved is checked again)
        readonly Dictionary<Transform, Vector3> _checked = new();

        Vector3 EyePos => transform.position + Vector3.up * eyeHeight;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            Health = maxHealth;
            _tracer = ShotTracer.Create(transform, new Color(1f, 0.3f, 0.2f, 1f), new Color(1f, 0.1f, 0.1f, 0.4f));
        }

        // ------------------------------------------------------------------ called by the game manager

        public void BeginRound(Vector3 spawn, Quaternion rotation, Vector3 areaCenter, IReadOnlyList<Hider> targets)
        {
            _areaCenter = areaCenter;
            _targets = targets ?? Array.Empty<Hider>();
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _checked.Clear();
            ResetHunter();
            Stop();
        }

        /// <summary>Start hunting (end of the hiding phase).</summary>
        public void Activate()
        {
            CanShoot = true;
            Patrol();
        }

        public void Stop()
        {
            CanShoot = false;
            _state = State.Idle;
            _chaseTarget = null;
            _inspectTarget = null;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
        }

        public void ResetHunter() => Health = maxHealth;

        // ------------------------------------------------------------------ brain

        void Update()
        {
            if (!CanShoot || !IsAlive || !_agent.isOnNavMesh) return;

            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + scanInterval;
                Scan();
            }

            switch (_state)
            {
                case State.Patrol: UpdatePatrol(); break;
                case State.Inspect: UpdateInspect(); break;
                case State.Chase: UpdateChase(); break;
            }
        }

        void Scan()
        {
            if (_state == State.Chase) return;

            // 1) A hider seen in its normal form, or a prop seen changing shape, is an obvious target
            foreach (var h in _targets)
            {
                if (!IsValid(h)) continue;
                bool suspicious = !IsDisguised(h) || Time.time - h.Disguise.LastChangeTime < noticeChangeTime;
                if (suspicious && CanSee(h.transform, AimPoint(h))) { StartChase(h); return; }
            }

            if (_state != State.Patrol) return;

            // 2) Otherwise go and check the closest visible prop not checked yet
            Transform best = null;
            Hider bestHider = null;
            float bestDist = float.MaxValue;

            foreach (var decoy in PropDecoy.All)
                Consider(decoy.transform, null, decoy.transform.position + Vector3.up * 0.5f);
            foreach (var h in _targets)
                if (IsValid(h) && IsDisguised(h)) Consider(h.transform, h, AimPoint(h));

            if (best != null)
            {
                _state = State.Inspect;
                _inspectTarget = best;
                _inspectHider = bestHider;
                _inspectTimer = 0f;
                _agent.speed = patrolSpeed;
                _agent.stoppingDistance = inspectDistance * 0.8f;
                _agent.SetDestination(best.position);
            }

            void Consider(Transform t, Hider h, Vector3 point)
            {
                if (_checked.TryGetValue(t, out Vector3 at) && Vector3.Distance(at, t.position) < 1.5f) return;
                float d = Vector3.Distance(transform.position, t.position);
                if (d >= bestDist || !CanSee(t, point)) return;
                bestDist = d;
                best = t;
                bestHider = h;
            }
        }

        void UpdatePatrol()
        {
            if (Arrived()) Patrol();
        }

        void UpdateInspect()
        {
            if (_inspectTarget == null || !_inspectTarget.gameObject.activeInHierarchy ||
                (_inspectHider != null && !_inspectHider.IsAlive)) { Patrol(); return; }

            // The "prop" moved: it was a hider!
            if (_inspectHider != null && !IsDisguised(_inspectHider)) { StartChase(_inspectHider); return; }

            Vector3 flat = _inspectTarget.position - transform.position;
            flat.y = 0f;
            if (flat.magnitude > inspectDistance) { StuckCheck(); return; }

            // Close enough: stop and stare at it
            if (_agent.hasPath) _agent.ResetPath();
            Face(_inspectTarget.position);
            _inspectTimer += Time.deltaTime;
            if (_inspectTimer < inspectTime) return;

            _checked[_inspectTarget] = _inspectTarget.position;
            float chance = _inspectHider != null ? suspectHiderChance : suspectDecoyChance;
            if (Random.value < chance)
            {
                Vector3 point = _inspectHider != null ? AimPoint(_inspectHider) : _inspectTarget.position + Vector3.up * 0.5f;
                Shoot(_inspectHider, point, true);
            }
            if (_state == State.Inspect) Patrol();
        }

        void UpdateChase()
        {
            var h = _chaseTarget;
            if (!IsValid(h)) { Patrol(); return; }

            Vector3 aim = AimPoint(h);
            bool visible = CanSee(h.transform, aim);
            if (visible) { _lastSeenTime = Time.time; _lastSeenPos = h.transform.position; }
            else if (Time.time - _lastSeenTime > loseTargetTime) { Patrol(); return; }

            _agent.SetDestination(visible ? h.transform.position : _lastSeenPos);

            if (visible && Time.time >= _nextFire)
            {
                Face(h.transform.position);
                Shoot(h, aim, Random.value < hitChance);
            }
        }

        // ------------------------------------------------------------------ actions

        void Patrol()
        {
            _state = State.Patrol;
            _chaseTarget = null;
            _inspectTarget = null;
            _agent.speed = patrolSpeed;
            _agent.stoppingDistance = 0.5f;
            _stuckTimer = 0f;

            for (int i = 0; i < 10; i++)
            {
                Vector3 p;
                if (PropDecoy.All.Count > 0 && Random.value < 0.5f)
                    p = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)].transform.position;
                else
                {
                    Vector2 r = Random.insideUnitCircle * patrolRadius;
                    p = _areaCenter + new Vector3(r.x, 0f, r.y);
                }
                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, NavMesh.AllAreas) && _agent.SetDestination(hit.position))
                    return;
            }
        }

        void StartChase(Hider h)
        {
            _state = State.Chase;
            _chaseTarget = h;
            _lastSeenTime = Time.time;
            _lastSeenPos = h.transform.position;
            _agent.speed = chaseSpeed;
            _agent.stoppingDistance = 4f;
        }

        void Shoot(Hider target, Vector3 point, bool hit)
        {
            _nextFire = Time.time + fireCooldown;
            Vector3 end = point;
            if (!hit) end += Random.insideUnitSphere * 1.2f;
            else if (target != null) target.TakeDamage(damage);
            else ApplyPenalty();

            if (_tracer != null) _tracer.Show(EyePos - Vector3.up * 0.2f + transform.forward * 0.3f, end);
        }

        void ApplyPenalty()
        {
            Health = Mathf.Max(0f, Health - wrongPropPenalty);
            if (!IsAlive) { Stop(); Died?.Invoke(); }
        }

        // ------------------------------------------------------------------ helpers

        bool Arrived() => !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.1f || StuckCheck();

        bool StuckCheck()
        {
            _stuckTimer = _agent.velocity.sqrMagnitude < 0.05f ? _stuckTimer + Time.deltaTime : 0f;
            if (_stuckTimer < 2.5f) return false;
            _stuckTimer = 0f;
            if (_state == State.Inspect && _inspectTarget != null) _checked[_inspectTarget] = _inspectTarget.position;
            if (_state != State.Patrol) Patrol();
            return true;
        }

        void Face(Vector3 point)
        {
            Vector3 dir = point - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude > 0.01f) transform.rotation = Quaternion.LookRotation(dir);
        }

        static bool IsValid(Hider h) => h != null && h.isActiveAndEnabled && h.IsAlive;
        static bool IsDisguised(Hider h) => h.Disguise != null && h.Disguise.isActiveAndEnabled && h.Disguise.IsDisguised;
        static Vector3 AimPoint(Hider h) => h.transform.position + Vector3.up * (IsDisguised(h) ? 0.4f : 1f);

        bool CanSee(Transform target, Vector3 point)
        {
            Vector3 eye = EyePos;
            Vector3 to = point - eye;
            float dist = to.magnitude;
            if (dist > viewRange || dist < 0.01f) return false;
            if (dist > 3f && Vector3.Angle(transform.forward, to) > viewAngle * 0.5f) return false;

            var hits = Physics.RaycastAll(eye, to / dist, dist, ~0, QueryTriggerInteraction.Collide);
            Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;
                if (h.transform.IsChildOf(target)) return true;
                if (h.collider.isTrigger) continue;
                return false; // something blocks the view
            }
            return true;
        }
    }
}
