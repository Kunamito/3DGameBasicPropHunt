using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    public enum HiderState { Idle, Relocating, Hidden, Fleeing }

    [RequireComponent(typeof(NavMeshAgent), typeof(Hider))]
    public class HiderBot : MonoBehaviour
    {
        public static readonly List<HiderBot> All = new();

        [Header("Hiding spot search")]
        public float searchRadius = 30f;
        public int candidateCount = 16;
        [Range(0f, 1f)] public float preferDecoyChance = 0.75f;
        public float decoyOffset = 1.1f;
        public float minDistanceFromHunter = 10f;
        public float minDistanceFromOtherHiders = 4f;

        [Header("Spot utility")]
        public float distanceWeight = 1f;
        public float coverBonus = 18f;
        public float decoyBonus = 6f;
        public float pathLengthPenalty = 0.08f;

        [Header("Awareness")]
        public float panicDistanceMin = 2f;
        public float panicDistanceMax = 4f;
        public float exposureRange = 14f;

        [Header("Movement")]
        public float fleeSpeedMultiplier = 1.4f;
        public float stuckTime = 2.5f;

        public HiderState State { get; private set; } = HiderState.Idle;
        public bool IsMoving => State == HiderState.Relocating || State == HiderState.Fleeing;
        public float Alertness => _alert;

        NavMeshAgent _agent;
        Hider _hider;
        Transform _hunter;
        Vector3 _areaCenter;
        Vector3 _destination;
        float _baseSpeed;
        float _stuckTimer;
        float _alert;
        float _panicDistance;
        float _nextAwareness;
        float _nextReplan;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _hider = GetComponent<Hider>();
            _baseSpeed = _agent.speed;
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            _agent.avoidancePriority = Random.Range(50, 90);
            _panicDistance = Random.Range(panicDistanceMin, panicDistanceMax);
            _hider.Damaged += OnDamaged;
            if (GetComponent<NoiseEmitter>() == null) gameObject.AddComponent<NoiseEmitter>();
        }

        void OnEnable()
        {
            All.Add(this);
            NoiseSystem.Emitted += OnNoise;
        }

        void OnDisable()
        {
            All.Remove(this);
            NoiseSystem.Emitted -= OnNoise;
            State = HiderState.Idle;
        }

        void OnDestroy() => _hider.Damaged -= OnDamaged;

        public void BeginRound(Vector3 spawn, Quaternion rotation, Transform hunter, Vector3 areaCenter)
        {
            _hunter = hunter;
            _areaCenter = areaCenter;
            _alert = 0f;
            _panicDistance = Random.Range(panicDistanceMin, panicDistanceMax);
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _agent.speed = _baseSpeed;
            GoTo(PickHidingSpot(false), HiderState.Relocating);
        }

        public void StopMoving()
        {
            State = HiderState.Idle;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
        }

        void OnDamaged(Hider hider, float amount)
        {
            if (!hider.IsAlive) return;
            _alert = 1f;
            Flee();
        }

        void OnNoise(NoiseEvent e)
        {
            if (!e.FromHunter || State == HiderState.Idle) return;
            float loud = NoiseSystem.Loudness(e, transform);
            if (loud <= 0f) return;

            _alert = Mathf.Min(1f, _alert + 0.3f + 0.4f * loud);
            if (State == HiderState.Relocating && _alert > 0.5f && Time.time >= _nextReplan)
            {
                _nextReplan = Time.time + 2f;
                GoTo(PickHidingSpot(true), HiderState.Relocating);
            }
        }

        void Update()
        {
            if (!_agent.isOnNavMesh) return;
            _alert = Mathf.Max(0f, _alert - 0.25f * Time.deltaTime);

            if (State == HiderState.Relocating || State == HiderState.Fleeing) UpdateMoving();
            else if (State == HiderState.Hidden) UpdateHidden();
        }

        void UpdateMoving()
        {
            if (!_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.05f)
            {
                Arrive();
                return;
            }

            _stuckTimer = _agent.velocity.sqrMagnitude < 0.05f ? _stuckTimer + Time.deltaTime : 0f;
            if (_stuckTimer > stuckTime) Arrive();
        }

        void UpdateHidden()
        {
            if (Time.time < _nextAwareness) return;
            _nextAwareness = Time.time + 0.25f;
            if (!HuntRegistry.Nearest(transform.position, out IHunter hunter, out float distance)) return;

            bool exposed = distance < exposureRange && IsSeenBy(hunter);
            if (exposed) _alert = Mathf.Min(1f, _alert + 0.25f);
            if (exposed && distance < _panicDistance) Flee();
        }

        void Flee()
        {
            _agent.speed = _baseSpeed * fleeSpeedMultiplier;
            GoTo(PickHidingSpot(true), HiderState.Fleeing);
        }

        void GoTo(Vector3 point, HiderState state)
        {
            if (!_agent.isOnNavMesh) return;
            _destination = point;
            _agent.SetDestination(point);
            State = state;
            _stuckTimer = 0f;
        }

        void Arrive()
        {
            StopMoving();
            _agent.velocity = Vector3.zero;
            _agent.speed = _baseSpeed;
            transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
            State = HiderState.Hidden;
        }

        bool IsSeenBy(IHunter hunter)
        {
            Vector3 from = hunter.transform.position + Vector3.up * 1.6f;
            Vector3 to = transform.position + Vector3.up * 0.6f;
            if (!Physics.Linecast(from, to, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)) return true;
            return hit.transform.IsChildOf(transform);
        }

        static bool IsCoveredFrom(IHunter hunter, Vector3 spot)
        {
            Vector3 from = hunter.transform.position + Vector3.up * 1.6f;
            return Physics.Linecast(from, spot + Vector3.up * 0.7f, ~0, QueryTriggerInteraction.Ignore);
        }

        static float PathLength(NavMeshPath path)
        {
            float length = 0f;
            var corners = path.corners;
            for (int i = 1; i < corners.Length; i++) length += Vector3.Distance(corners[i - 1], corners[i]);
            return length;
        }

        Vector3 PickHidingSpot(bool cover)
        {
            Vector3 best = transform.position;
            float bestScore = float.MinValue;
            var path = new NavMeshPath();

            for (int i = 0; i < candidateCount; i++)
            {
                Vector3 candidate;
                bool nearDecoy = false;
                if (PropDecoy.All.Count > 0 && Random.value < preferDecoyChance)
                {
                    var decoy = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)];
                    Vector2 o = Random.insideUnitCircle.normalized * decoyOffset;
                    candidate = decoy.transform.position + new Vector3(o.x, 0f, o.y);
                    nearDecoy = true;
                }
                else
                {
                    Vector2 r = Random.insideUnitCircle * searchRadius;
                    candidate = _areaCenter + new Vector3(r.x, 0f, r.y);
                }

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;
                if (!_agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) continue;

                float score = Random.Range(0f, 4f);
                if (nearDecoy) score += decoyBonus;
                score -= PathLength(path) * pathLengthPenalty * (cover ? 2f : 1f);

                bool anyHunter = false;
                foreach (var hunter in HuntRegistry.Hunters)
                {
                    if (hunter == null || !hunter.IsAlive) continue;
                    anyHunter = true;
                    float d = Vector3.Distance(hit.position, hunter.transform.position);
                    score += Mathf.Min(d, 25f) * distanceWeight;
                    if (d < minDistanceFromHunter) score -= 50f;
                    if (IsCoveredFrom(hunter, hit.position)) score += coverBonus;
                }
                if (!anyHunter && _hunter != null)
                {
                    float d = Vector3.Distance(hit.position, _hunter.position);
                    score += Mathf.Min(d, 25f) * distanceWeight;
                    if (d < minDistanceFromHunter) score -= 50f;
                }

                foreach (var other in All)
                {
                    if (other == this) continue;
                    Vector3 otherSpot = other.IsMoving ? other._destination : other.transform.position;
                    if (Vector3.Distance(otherSpot, hit.position) < minDistanceFromOtherHiders) score -= 20f;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = hit.position;
                }
            }
            return best;
        }
    }
}
