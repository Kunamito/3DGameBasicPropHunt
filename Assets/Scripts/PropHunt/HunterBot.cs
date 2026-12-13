using System;
using System.Collections.Generic;
using PropHunt.Interaction;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace PropHunt.Hunt
{
    [RequireComponent(typeof(NavMeshAgent))]
    public partial class HunterBot : MonoBehaviour, IHunter
    {
        public static readonly List<HunterBot> All = new();

        [Header("Health")]
        public float maxHealth = 100f;
        public float wrongPropPenalty = 10f;
        [Range(0f, 1f)] public float cautiousHealthRatio = 0.4f;
        [Range(0f, 1f)] public float cautiousSuspectMultiplier = 0.5f;

        [Header("Senses")]
        public float viewRange = 18f;
        public float viewAngle = 140f;
        public float eyeHeight = 1.6f;
        public float scanInterval = 0.3f;
        public float loseTargetTime = 3f;
        public float noticeChangeTime = 0.6f;
        public float closeGain = 1.4f;
        public float farGain = 0.35f;
        public float alertDecay = 0.12f;
        [Range(0f, 1f)] public float investigateThreshold = 0.35f;
        public bool hearingEnabled = true;

        [Header("Weapon")]
        public float damage = 50f;
        public float fireCooldown = 0.9f;
        [Range(0f, 1f)] public float hitChanceNear = 0.85f;
        [Range(0f, 1f)] public float hitChanceFar = 0.35f;
        public float shotNoiseRadius = 28f;

        [Header("Combat")]
        public float engageDistance = 15f;
        public float rushDistance = 11f;
        public float strafeDistance = 5f;
        public float flankDistance = 5f;

        [Header("Prop guessing")]
        public float inspectDistance = 2.5f;
        public float inspectTime = 1.2f;
        [Range(0f, 1f)] public float suspectHiderChance = 0.5f;
        [Range(0f, 1f)] public float suspectDecoyChance = 0.15f;

        [Header("Patrol and search")]
        public float patrolRadius = 30f;
        public float patrolSpeed = 3.5f;
        public float chaseSpeed = 5.5f;
        public int searchPoints = 4;
        public float searchRadius = 7f;
        public float searchPauseTime = 1.2f;

        [Header("Cooperation")]
        public bool shareIntel = true;
        public bool useSectors = true;

        public float Health { get; private set; }
        public float MaxHealth => maxHealth;
        public bool IsAlive => Health > 0f;
        public bool CanShoot { get; set; }
        public bool IsCautious => Health <= maxHealth * cautiousHealthRatio;
        public float Alertness => _alert;
        public string StateLabel => _state != null ? _state.Name : "Idle";
        public string LastTransition { get; private set; } = "-";
        public event Action Died;

        NavMeshAgent _agent;
        ShotTracer _tracer;
        State _state;
        IdleState _idle;
        PatrolState _patrol;
        InvestigateState _investigate;
        InspectState _inspect;
        ChaseState _chase;
        SearchState _search;

        Vector3 _areaCenter;
        IReadOnlyList<Hider> _targets = Array.Empty<Hider>();
        Door[] _doors = Array.Empty<Door>();
        float _alert;
        float _nextScan;
        float _nextFire;
        float _nextDoorCheck;
        float _nextNoiseReaction;
        float _stuckTimer;

        Vector3 EyePos => transform.position + Vector3.up * eyeHeight;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            _agent.avoidancePriority = Random.Range(30, 60);
            Health = maxHealth;
            _tracer = ShotTracer.Create(transform, new Color(1f, 0.3f, 0.2f, 1f), new Color(1f, 0.1f, 0.1f, 0.4f));

            _idle = new IdleState(this);
            _patrol = new PatrolState(this);
            _investigate = new InvestigateState(this);
            _inspect = new InspectState(this);
            _chase = new ChaseState(this);
            _search = new SearchState(this);
            _state = _idle;

            if (GetComponent<NoiseEmitter>() == null) gameObject.AddComponent<NoiseEmitter>();
        }

        void OnEnable()
        {
            All.Add(this);
            HuntRegistry.Register(this);
            NoiseSystem.Emitted += OnNoise;
            HunterIntel.Sighting += OnTeamSighting;
        }

        void OnDisable()
        {
            All.Remove(this);
            HuntRegistry.Unregister(this);
            NoiseSystem.Emitted -= OnNoise;
            HunterIntel.Sighting -= OnTeamSighting;
        }

        public void BeginRound(Vector3 spawn, Quaternion rotation, Vector3 areaCenter, IReadOnlyList<Hider> targets)
        {
            _areaCenter = areaCenter;
            _targets = targets ?? Array.Empty<Hider>();
            _doors = FindObjectsByType<Door>(FindObjectsInactive.Include);
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _alert = 0f;
            ResetHunter();
            Stop();
        }

        public void Activate()
        {
            CanShoot = true;
            _alert = 0f;
            Patrol();
        }

        public void Stop()
        {
            CanShoot = false;
            _alert = 0f;
            if (_idle == null) return;
            SetState(_idle);
        }

        public void ResetHunter() => Health = maxHealth;

        void Update()
        {
            if (!CanShoot || !IsAlive || !_agent.isOnNavMesh) return;

            _alert = Mathf.Max(0f, _alert - alertDecay * Time.deltaTime);

            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + scanInterval;
                Perceive();
            }
            if (Time.time >= _nextDoorCheck)
            {
                _nextDoorCheck = Time.time + 0.4f;
                OpenDoorAhead();
            }
            _state.Tick();
        }

        void SetState(State next)
        {
            if (_state != next)
            {
                _state.Exit();
                LastTransition = _state.Name + " > " + next.Name + " @" + Time.time.ToString("0.0");
                _state = next;
            }
            _state.Enter();
        }

        void Perceive()
        {
            if (_state == _chase) return;

            Hider strongest = null;
            float gain = 0f;
            foreach (var h in _targets)
            {
                if (!IsValid(h)) continue;
                bool disguised = IsDisguised(h);
                bool changed = disguised && Time.time - h.Disguise.LastChangeTime < noticeChangeTime;
                if (disguised && !changed) continue;
                if (!CanSee(h.transform, AimPoint(h))) continue;

                float d = Vector3.Distance(transform.position, h.transform.position);
                float g = changed ? 1f : Mathf.Lerp(closeGain, farGain, Mathf.Clamp01(d / viewRange)) * scanInterval;
                if (g > gain)
                {
                    gain = g;
                    strongest = h;
                }
            }

            if (strongest == null)
            {
                if (_state == _patrol || _state == _search) ConsiderProps();
                return;
            }

            _alert = Mathf.Min(1f, _alert + gain);
            if (_alert >= 1f) StartChase(strongest);
            else if (_alert >= investigateThreshold && _state != _inspect) GoInvestigate(strongest.transform.position);
        }

        void ConsiderProps()
        {
            Transform best = null;
            Hider bestHider = null;
            float bestDist = float.MaxValue;

            foreach (var decoy in PropDecoy.All)
                Consider(decoy.transform, null, decoy.transform.position + Vector3.up * 0.5f);
            foreach (var h in _targets)
                if (IsValid(h) && IsDisguised(h)) Consider(h.transform, h, AimPoint(h));

            if (best == null) return;
            _inspect.Begin(best, bestHider);
            SetState(_inspect);

            void Consider(Transform t, Hider h, Vector3 point)
            {
                if (HunterIntel.Checked.TryGetValue(t, out Vector3 at) && Vector3.Distance(at, t.position) < 1.5f) return;
                float d = Vector3.Distance(transform.position, t.position);
                if (d >= bestDist || !CanSee(t, point)) return;
                bestDist = d;
                best = t;
                bestHider = h;
            }
        }

        void OnNoise(NoiseEvent e)
        {
            if (!hearingEnabled || !CanShoot || !IsAlive || e.FromHunter) return;
            if (e.Source != null && e.Source.transform.IsChildOf(transform)) return;
            if (_state == _chase || (_state == _inspect && !e.Alerting) || Time.time < _nextNoiseReaction) return;

            float loud = NoiseSystem.Loudness(e, transform);
            if (e.Alerting && Vector3.Distance(e.Position, transform.position) < e.Radius) loud = Mathf.Max(loud, 0.6f);
            if (loud <= 0f) return;

            _nextNoiseReaction = Time.time + 0.5f;
            _alert = Mathf.Min(0.9f, _alert + 0.25f + 0.5f * loud);
            if (_alert >= investigateThreshold) GoInvestigate(e.Position);
        }

        void OnTeamSighting(HunterBot reporter, Hider target, Vector3 position)
        {
            if (!shareIntel || reporter == this || !CanShoot || !IsAlive) return;
            if (_state == _chase || _state == _inspect) return;

            _alert = Mathf.Max(_alert, 0.6f);
            _investigate.Point = FlankPoint(position, reporter.transform.position);
            SetState(_investigate);
        }

        void OpenDoorAhead()
        {
            if (_doors.Length == 0 || _state == _idle) return;
            Vector3 heading = _agent.desiredVelocity;
            heading.y = 0f;
            if (heading.sqrMagnitude < 0.01f) return;
            heading.Normalize();

            foreach (var door in _doors)
            {
                if (door == null || door.locked || door.IsOpen) continue;
                var col = door.GetComponentInChildren<Collider>();
                Vector3 center = col != null ? col.bounds.center : door.transform.position;
                Vector3 to = center - transform.position;
                to.y = 0f;
                if (to.magnitude > 2.4f || Vector3.Dot(heading, to.normalized) < 0.5f) continue;
                door.Toggle();
                return;
            }
        }

        public void Patrol() => SetState(_patrol);

        void GoInvestigate(Vector3 point)
        {
            _investigate.Point = point;
            SetState(_investigate);
        }

        void GoSearch(Vector3 center, int points)
        {
            _search.Setup(center, points);
            SetState(_search);
        }

        void StartChase(Hider h)
        {
            _alert = 1f;
            _chase.Target = h;
            SetState(_chase);
        }

        float HitChanceAt(float distance) =>
            Mathf.Lerp(hitChanceNear, hitChanceFar, Mathf.Clamp01(distance / viewRange));

        void Shoot(Hider target, Vector3 point, bool hit)
        {
            _nextFire = Time.time + fireCooldown;
            Vector3 end = point;
            if (!hit) end += Random.insideUnitSphere * 1.2f;
            else if (target != null) target.TakeDamage(damage);
            else ApplyPenalty();

            NoiseSystem.Emit(transform.position, shotNoiseRadius, true, gameObject);
            if (_tracer != null) _tracer.Show(EyePos - Vector3.up * 0.2f + transform.forward * 0.3f, end);
        }

        void ApplyPenalty()
        {
            Health = Mathf.Max(0f, Health - wrongPropPenalty);
            if (!IsAlive)
            {
                Stop();
                Died?.Invoke();
            }
        }

        HunterBot FindChasePartner(Hider target)
        {
            int me = All.IndexOf(this);
            for (int i = 0; i < me; i++)
            {
                var other = All[i];
                if (other == this || !other.IsAlive || other._state != other._chase || other._chase.Target != target) continue;
                return other;
            }
            return null;
        }

        Vector3 FlankPoint(Vector3 target, Vector3 partnerPosition)
        {
            Vector3 dir = partnerPosition - target;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = -transform.forward;
            return target + Quaternion.AngleAxis(110f, Vector3.up) * dir.normalized * flankDistance;
        }

        Vector3 PickPatrolPoint()
        {
            int count = All.Count;
            int index = useSectors && count > 1 ? All.IndexOf(this) : -1;
            Vector3 p = _areaCenter;
            for (int i = 0; i < 12; i++)
            {
                if (PropDecoy.All.Count > 0 && Random.value < 0.5f)
                    p = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)].transform.position;
                else
                {
                    Vector2 r = Random.insideUnitCircle * patrolRadius;
                    p = _areaCenter + new Vector3(r.x, 0f, r.y);
                }
                if (index < 0 || InSector(p, index, count)) return p;
            }
            return p;
        }

        bool InSector(Vector3 p, int index, int count)
        {
            Vector3 d = p - _areaCenter;
            float angle = Mathf.Atan2(d.z, d.x) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;
            float size = 360f / count;
            return angle >= index * size && angle < (index + 1) * size;
        }

        bool MoveTo(Vector3 point, float sampleRange = 3f)
        {
            return NavMesh.SamplePosition(point, out NavMeshHit hit, sampleRange, NavMesh.AllAreas)
                   && _agent.SetDestination(hit.position);
        }

        bool Arrived() => !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.1f;

        bool IsStuck()
        {
            _stuckTimer = _agent.velocity.sqrMagnitude < 0.05f ? _stuckTimer + Time.deltaTime : 0f;
            if (_stuckTimer < 2.5f) return false;
            _stuckTimer = 0f;
            return true;
        }

        void ResetStuck() => _stuckTimer = 0f;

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
                return false;
            }
            return true;
        }

        void OnDrawGizmosSelected()
        {
            Vector3 eye = Application.isPlaying ? EyePos : transform.position + Vector3.up * eyeHeight;
            Gizmos.color = Color.yellow;
            float half = viewAngle * 0.5f;
            Vector3 prev = eye + Quaternion.AngleAxis(-half, Vector3.up) * transform.forward * viewRange;
            Gizmos.DrawLine(eye, prev);
            for (int i = 1; i <= 16; i++)
            {
                float a = -half + viewAngle * i / 16f;
                Vector3 next = eye + Quaternion.AngleAxis(a, Vector3.up) * transform.forward * viewRange;
                Gizmos.DrawLine(prev, next);
                prev = next;
            }
            Gizmos.DrawLine(eye, prev);
        }
    }
}
