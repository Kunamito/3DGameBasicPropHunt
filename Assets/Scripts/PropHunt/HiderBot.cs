using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    /// <summary>
    /// AI hider: runs to a hiding spot (preferably next to a real prop of the same kind of size),
    /// stops, and lets <see cref="PropDisguise"/> turn it into an object. Flees to another spot when shot.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(Hider))]
    public class HiderBot : MonoBehaviour
    {
        static readonly List<HiderBot> Active = new();

        [Header("Hiding spot search")]
        [Tooltip("Radius around the game manager where random spots are searched")]
        public float searchRadius = 30f;
        public int candidateCount = 16;
        [Range(0f, 1f)] public float preferDecoyChance = 0.75f;
        [Tooltip("Distance kept from the decoy prop the bot hides next to")]
        public float decoyOffset = 1.1f;
        public float minDistanceFromHunter = 10f;
        public float minDistanceFromOtherHiders = 4f;

        [Header("Movement")]
        public float fleeSpeedMultiplier = 1.4f;
        public float stuckTime = 2.5f;

        public bool IsMoving => _moving;

        NavMeshAgent _agent;
        Hider _hider;
        Transform _hunter;
        Vector3 _areaCenter;
        Vector3 _destination;
        float _baseSpeed, _stuckTimer;
        bool _moving;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _hider = GetComponent<Hider>();
            _baseSpeed = _agent.speed;
            _hider.Damaged += OnDamaged;
        }

        void OnEnable() => Active.Add(this);
        void OnDisable() { Active.Remove(this); _moving = false; }
        void OnDestroy() => _hider.Damaged -= OnDamaged;

        /// <summary>Called by the game manager at the start of each round.</summary>
        public void BeginRound(Vector3 spawn, Quaternion rotation, Transform hunter, Vector3 areaCenter)
        {
            _hunter = hunter;
            _areaCenter = areaCenter;
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _agent.speed = _baseSpeed;
            GoTo(PickHidingSpot());
        }

        public void StopMoving()
        {
            _moving = false;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.ResetPath();
        }

        void OnDamaged(Hider hider, float amount)
        {
            if (!hider.IsAlive) return;
            _agent.speed = _baseSpeed * fleeSpeedMultiplier;
            GoTo(PickHidingSpot());
        }

        void Update()
        {
            if (!_moving || !_agent.isOnNavMesh) return;

            if (!_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.05f)
            {
                Arrive();
                return;
            }

            // Safety: never stay stuck forever
            _stuckTimer = _agent.velocity.sqrMagnitude < 0.05f ? _stuckTimer + Time.deltaTime : 0f;
            if (_stuckTimer > stuckTime) Arrive();
        }

        void GoTo(Vector3 point)
        {
            if (!_agent.isOnNavMesh) return;
            _destination = point;
            _agent.SetDestination(point);
            _moving = true;
            _stuckTimer = 0f;
        }

        void Arrive()
        {
            StopMoving();
            _agent.velocity = Vector3.zero;
            _agent.speed = _baseSpeed;
            // Random orientation so the prop doesn't always face the same way
            transform.rotation = Quaternion.Euler(0f, Random.Range(0f, 360f), 0f);
        }

        Vector3 PickHidingSpot()
        {
            Vector3 best = transform.position;
            float bestScore = float.MinValue;
            var path = new NavMeshPath();

            for (int i = 0; i < candidateCount; i++)
            {
                Vector3 candidate;
                if (PropDecoy.All.Count > 0 && Random.value < preferDecoyChance)
                {
                    var decoy = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)];
                    Vector2 o = Random.insideUnitCircle.normalized * decoyOffset;
                    candidate = decoy.transform.position + new Vector3(o.x, 0f, o.y);
                }
                else
                {
                    Vector2 r = Random.insideUnitCircle * searchRadius;
                    candidate = _areaCenter + new Vector3(r.x, 0f, r.y);
                }

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;
                if (!_agent.CalculatePath(hit.position, path) || path.status != NavMeshPathStatus.PathComplete) continue;

                float score = Random.Range(0f, 5f);
                if (_hunter != null)
                {
                    float d = Vector3.Distance(hit.position, _hunter.position);
                    score += Mathf.Min(d, 25f);
                    if (d < minDistanceFromHunter) score -= 50f;
                }
                foreach (var other in Active)
                {
                    if (other == this) continue;
                    Vector3 otherSpot = other._moving ? other._destination : other.transform.position;
                    if (Vector3.Distance(otherSpot, hit.position) < minDistanceFromOtherHiders) score -= 20f;
                }

                if (score > bestScore) { bestScore = score; best = hit.position; }
            }
            return best;
        }
    }
}
