using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    public enum HiderState { Idle, Relocating, Hidden, Fleeing, Sneaking }

    public enum HiderPersonality { Timid, Stoic, Wanderer, Sneaky }

    [RequireComponent(typeof(NavMeshAgent), typeof(Hider))]
    public class HiderBot : MonoBehaviour
    {
        struct Profile
        {
            public float Panic;
            public float ShotReaction;
            public float Noise;
            public float Taunt;
            public float FleeSpeed;
            public float Restless;
        }

        public static readonly List<HiderBot> All = new();

        [Header("Hiding spot search")]
        public float searchRadius = 30f;
        public int candidateCount = 18;
        [Range(0f, 1f)] public float preferDecoyChance = 0.75f;
        public float decoyOffset = 1.1f;
        public float minDistanceFromHunter = 10f;
        public float minDistanceFromOtherHiders = 4f;

        [Header("Spot utility")]
        public float distanceWeight = 1f;
        public float coverBonus = 18f;
        public float decoyBonus = 6f;
        public float pathLengthPenalty = 0.08f;
        public float blendBonus = 2f;
        public float blendRadius = 9f;
        public float duplicateRadius = 2.4f;
        public float duplicatePenalty = 6f;

        [Header("Awareness")]
        public float panicDistanceMin = 2f;
        public float panicDistanceMax = 4f;
        public float exposureRange = 14f;

        [Header("Movement")]
        public float fleeSpeedMultiplier = 1.4f;
        public float sneakSpeedMultiplier = 0.55f;
        public float stuckTime = 2.5f;

        [Header("Evasion")]
        public float jinkInterval = 1.1f;
        public float unseenBeforeSneak = 1.8f;
        public float maxFreezeTime = 6f;
        public float shotHearingRadius = 10f;
        public float shotAlwaysReactRadius = 5f;

        [Header("Decoy taunt")]
        public float decoyTauntMinDistance = 16f;
        public float decoyTauntMaxDistance = 40f;
        public float allyThreatDistance = 8f;
        public float decoyTauntCooldown = 14f;

        public HiderState State { get; private set; } = HiderState.Idle;
        public HiderPersonality Personality { get; private set; }
        public bool IsMoving => State == HiderState.Relocating || State == HiderState.Fleeing || State == HiderState.Sneaking;
        public float Alertness => _alert;
        public string LastAction { get; private set; } = "-";

        NavMeshAgent _agent;
        NavMeshPath _path;
        Hider _hider;
        PropDisguise _disguise;
        BotTaunt _taunt;
        AIDifficultyPreset _preset;
        Profile _profile;
        Transform _hunter;
        Vector3 _areaCenter;
        Vector3 _destination;
        readonly List<PropDecoy> _near = new();
        int _rounds;
        float _baseSpeed;
        float _stuckTimer;
        float _alert;
        float _panicDistance;
        float _nextAwareness;
        float _nextReplan;
        float _nextJink;
        float _nextDecoyCheck;
        float _nextDecoyTaunt;
        float _nextRestless;
        float _nextShotReaction;
        float _lastSeenByHunter;
        float _freezeStart;
        bool _frozen;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _path = new NavMeshPath();
            _hider = GetComponent<Hider>();
            _disguise = GetComponent<PropDisguise>();
            if (_disguise != null) _disguise.manualMode = true;
            _baseSpeed = _agent.speed;
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            _agent.avoidancePriority = Random.Range(50, 90);
            _hider.Damaged += OnDamaged;
            _hider.Poked += OnPoked;
            if (GetComponent<NoiseEmitter>() == null) gameObject.AddComponent<NoiseEmitter>();
            _taunt = GetComponent<BotTaunt>();
            if (_taunt == null) _taunt = gameObject.AddComponent<BotTaunt>();
            AssignPersonality();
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

        void OnDestroy()
        {
            if (_hider == null) return;
            _hider.Damaged -= OnDamaged;
            _hider.Poked -= OnPoked;
        }

        static Profile ProfileOf(HiderPersonality personality)
        {
            switch (personality)
            {
                case HiderPersonality.Timid:
                    return new Profile { Panic = 1.5f, ShotReaction = 0.9f, Noise = 1.4f, Taunt = 0.15f, FleeSpeed = 1.1f, Restless = 0f };
                case HiderPersonality.Stoic:
                    return new Profile { Panic = 0.6f, ShotReaction = 0.25f, Noise = 0.6f, Taunt = 0.5f, FleeSpeed = 1f, Restless = 0f };
                case HiderPersonality.Wanderer:
                    return new Profile { Panic = 1f, ShotReaction = 0.6f, Noise = 1f, Taunt = 1f, FleeSpeed = 1f, Restless = 1f };
                default:
                    return new Profile { Panic = 1f, ShotReaction = 0.5f, Noise = 1f, Taunt = 0.7f, FleeSpeed = 0.95f, Restless = 0f };
            }
        }

        void AssignPersonality()
        {
            _preset = AIDifficulty.Current;
            int index = Mathf.Max(0, All.IndexOf(this));
            Personality = (HiderPersonality)((index + _rounds) % 4);
            _profile = ProfileOf(Personality);
            _panicDistance = Random.Range(panicDistanceMin, panicDistanceMax) * _profile.Panic * _preset.panicDistanceMultiplier;
        }

        float SpeedFor(HiderState state)
        {
            switch (state)
            {
                case HiderState.Fleeing: return _baseSpeed * fleeSpeedMultiplier * _profile.FleeSpeed * _preset.fleeSpeedMultiplier;
                case HiderState.Sneaking: return _baseSpeed * sneakSpeedMultiplier;
                default: return _baseSpeed;
            }
        }

        public void BeginRound(Vector3 spawn, Quaternion rotation, Transform hunter, Vector3 areaCenter)
        {
            _hunter = hunter;
            _areaCenter = areaCenter;
            _rounds++;
            AssignPersonality();
            _alert = 0f;
            _frozen = false;
            _lastSeenByHunter = float.NegativeInfinity;
            _nextDecoyCheck = Time.time + 4f;
            _nextDecoyTaunt = Time.time + 8f;
            _nextRestless = Time.time + Random.Range(25f, 45f);
            _nextShotReaction = 0f;
            LastAction = "début de manche";
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _agent.isStopped = false;
            _agent.speed = _baseSpeed;
            MorphRandom();
            GoTo(PickHidingSpot(false), HiderState.Relocating);
        }

        public void StopMoving()
        {
            State = HiderState.Idle;
            _frozen = false;
            if (_agent.enabled && _agent.isOnNavMesh)
            {
                _agent.isStopped = false;
                _agent.ResetPath();
            }
        }

        void OnDamaged(Hider hider, float amount)
        {
            if (!hider.IsAlive) return;
            _alert = 1f;
            Flee();
        }

        void OnPoked(Hider hider)
        {
            if (!hider.IsAlive) return;
            _alert = 1f;
            LastAction = "touché : je fuis";
            Flee();
        }

        void OnNoise(NoiseEvent e)
        {
            if (!e.FromHunter || State == HiderState.Idle) return;

            if (e.Kind == NoiseKind.Shot)
            {
                ReactToShot(Vector3.Distance(e.Position, transform.position));
                return;
            }

            float loud = NoiseSystem.Loudness(e, transform) * _profile.Noise * _preset.noiseReactionMultiplier;
            if (loud <= 0f) return;

            _alert = Mathf.Min(1f, _alert + 0.3f + 0.4f * Mathf.Min(1f, loud));
            if (State == HiderState.Relocating && _alert > 0.5f && Time.time >= _nextReplan)
            {
                _nextReplan = Time.time + 2f;
                GoTo(PickHidingSpot(true), HiderState.Relocating);
            }
        }

        void ReactToShot(float distance)
        {
            if (State != HiderState.Hidden && State != HiderState.Sneaking) return;
            if (Time.time < _nextShotReaction) return;

            float radius = shotHearingRadius * _preset.noiseReactionMultiplier;
            if (distance > radius) return;

            _nextShotReaction = Time.time + 6f;
            _alert = Mathf.Min(1f, _alert + 0.4f);

            float chance = 1f;
            if (distance > shotAlwaysReactRadius)
            {
                float t = Mathf.InverseLerp(shotAlwaysReactRadius, Mathf.Max(shotAlwaysReactRadius + 0.1f, radius), distance);
                chance = _profile.ShotReaction * Mathf.Lerp(1f, 0.5f, t);
            }
            if (Random.value >= chance) return;

            LastAction = "tir proche : je me déplace";
            GoTo(PickHidingSpot(true), HiderState.Sneaking);
        }

        void Update()
        {
            if (!_agent.isOnNavMesh) return;
            if (!_hider.IsAlive)
            {
                if (State != HiderState.Idle) StopMoving();
                return;
            }

            _alert = Mathf.Max(0f, _alert - 0.25f * Time.deltaTime);

            switch (State)
            {
                case HiderState.Relocating: UpdateRelocating(); break;
                case HiderState.Fleeing: UpdateFleeing(); break;
                case HiderState.Sneaking: UpdateSneaking(); break;
                case HiderState.Hidden: UpdateHidden(); break;
            }
        }

        bool PathDone() => !_agent.pathPending && _agent.remainingDistance <= _agent.stoppingDistance + 0.05f;

        bool Stuck()
        {
            _stuckTimer = _agent.velocity.sqrMagnitude < 0.05f ? _stuckTimer + Time.deltaTime : 0f;
            return _stuckTimer > stuckTime;
        }

        void UpdateRelocating()
        {
            if (PathDone() || Stuck()) Arrive();
        }

        void UpdateFleeing()
        {
            if (Time.time >= _nextAwareness)
            {
                _nextAwareness = Time.time + 0.2f;
                if (IsWatched(exposureRange * 1.4f, out IHunter watcher))
                {
                    _lastSeenByHunter = Time.time;
                    if (Time.time >= _nextJink)
                    {
                        _nextJink = Time.time + jinkInterval * Random.Range(0.8f, 1.3f);
                        Jink(watcher);
                    }
                }
                else if (Time.time - _lastSeenByHunter >= unseenBeforeSneak)
                {
                    LastAction = "perdu de vue : je me fais discret";
                    GoTo(PickHidingSpot(true), HiderState.Sneaking);
                    return;
                }
            }

            if (PathDone())
            {
                if (IsWatched(exposureRange * 1.4f, out IHunter watcher))
                {
                    _lastSeenByHunter = Time.time;
                    Jink(watcher);
                    if (PathDone()) Arrive();
                }
                else Arrive();
                return;
            }

            if (Stuck()) Arrive();
        }

        void UpdateSneaking()
        {
            if (Time.time >= _nextAwareness)
            {
                _nextAwareness = Time.time + 0.15f;
                if (IsWatched(exposureRange * 1.3f, out IHunter watcher))
                {
                    float distance = Vector3.Distance(transform.position, watcher.transform.position);
                    if (distance < _panicDistance)
                    {
                        LastAction = "repéré de près : je fuis";
                        Flee();
                        return;
                    }
                    if (!_frozen)
                    {
                        _frozen = true;
                        _freezeStart = Time.time;
                        _agent.isStopped = true;
                    }
                }
                else if (_frozen)
                {
                    _frozen = false;
                    _agent.isStopped = false;
                }
            }

            if (_frozen)
            {
                if (Time.time - _freezeStart > maxFreezeTime) Arrive();
                return;
            }

            if (PathDone() || Stuck()) Arrive();
        }

        void UpdateHidden()
        {
            if (Time.time < _nextAwareness) return;
            _nextAwareness = Time.time + 0.25f;
            if (!HuntRegistry.Nearest(transform.position, out IHunter hunter, out float distance)) return;

            bool exposed = distance < exposureRange && IsSeenBy(hunter);
            if (exposed) _alert = Mathf.Min(1f, _alert + 0.25f);
            if (exposed && distance < _panicDistance)
            {
                LastAction = "chasseur trop près : je fuis";
                Flee();
                return;
            }

            if (TryDecoyTaunt()) return;
            TryRestless(distance);
        }

        void TryRestless(float hunterDistance)
        {
            if (_profile.Restless <= 0f || Time.time < _nextRestless) return;
            _nextRestless = Time.time + Random.Range(25f, 45f);
            if (hunterDistance < 24f) return;
            LastAction = "bougeon : je change de coin";
            GoTo(PickHidingSpot(true), HiderState.Sneaking);
        }

        bool TryDecoyTaunt()
        {
            if (_taunt == null || Time.time < _nextDecoyCheck) return false;
            _nextDecoyCheck = Time.time + 1.5f;
            if (Time.time < _nextDecoyTaunt || !_taunt.Ready) return false;

            float chance = _profile.Taunt * _preset.decoyTauntMultiplier;
            if (chance <= 0.01f) return false;

            HiderBot threatened = null;
            foreach (var ally in All)
            {
                if (ally == this || ally.State != HiderState.Hidden || !ally._hider.IsAlive) continue;
                foreach (var hunter in HuntRegistry.Hunters)
                {
                    if (hunter == null || !hunter.IsAlive || !hunter.CanShoot) continue;
                    if (Vector3.Distance(hunter.transform.position, ally.transform.position) > allyThreatDistance) continue;
                    float mine = Vector3.Distance(hunter.transform.position, transform.position);
                    if (mine < decoyTauntMinDistance || mine > decoyTauntMaxDistance) continue;
                    if (IsSeenBy(hunter)) continue;
                    threatened = ally;
                    break;
                }
                if (threatened != null) break;
            }
            if (threatened == null) return false;

            _nextDecoyTaunt = Time.time + decoyTauntCooldown * Random.Range(0.8f, 1.4f);
            if (Random.value > chance || !_taunt.TryTaunt()) return false;

            LastAction = "diversion pour " + threatened.name;
            GoTo(PickHidingSpot(true), HiderState.Sneaking);
            return true;
        }

        void Flee()
        {
            _lastSeenByHunter = Time.time;
            _nextJink = Time.time + 0.6f;
            GoTo(PickHidingSpot(true), HiderState.Fleeing);
        }

        void Jink(IHunter hunter)
        {
            Vector3 me = transform.position;
            Vector3 hunterPos = hunter.transform.position;
            Vector3 away = me - hunterPos;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) away = transform.forward;
            away.Normalize();

            bool found = false;
            Vector3 best = me;
            float bestScore = float.MinValue;
            for (int i = 0; i < 6; i++)
            {
                float angle = Random.Range(-75f, 75f);
                Vector3 candidate = me + Quaternion.AngleAxis(angle, Vector3.up) * away * Random.Range(7f, 12f);
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 3f, NavMesh.AllAreas)) continue;
                if (!_agent.CalculatePath(hit.position, _path) || _path.status != NavMeshPathStatus.PathComplete) continue;

                float score = Vector3.Distance(hit.position, hunterPos) * 0.8f - PathLength(_path) * 0.3f + Random.Range(0f, 3f);
                if (IsCoveredFrom(hunter, hit.position)) score += 8f;
                if (Mathf.Abs(angle) > 25f) score += 2f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = hit.position;
                found = true;
            }
            if (found) GoTo(best, HiderState.Fleeing);
        }

        void GoTo(Vector3 point, HiderState state)
        {
            if (!_agent.isOnNavMesh) return;
            _destination = point;
            _frozen = false;
            _agent.isStopped = false;
            _agent.speed = SpeedFor(state);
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
            MorphBlend();
        }

        bool CanMorph => _disguise != null && _disguise.isActiveAndEnabled && _disguise.allowDisguise;

        void MorphRandom()
        {
            if (!CanMorph) return;
            if (PropDecoy.All.Count > 0)
            {
                var decoy = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)];
                if (_disguise.DisguiseAsScene(decoy.transform, null)) return;
            }
            _disguise.Disguise();
        }

        void MorphBlend()
        {
            if (!CanMorph) return;
            if (_disguise.IsDisguised && IsWatched(exposureRange * 1.5f, out _)) return;

            BlendScore(transform.position, out PropDecoy pick);
            if (pick != null && _disguise.DisguiseAsScene(pick.transform, null))
            {
                LastAction = "je me fonds : " + pick.name;
                return;
            }

            PropDecoy nearest = null;
            float bestSqr = 144f;
            foreach (var decoy in PropDecoy.All)
            {
                float sqr = (decoy.transform.position - transform.position).sqrMagnitude;
                if (sqr >= bestSqr) continue;
                bestSqr = sqr;
                nearest = decoy;
            }
            if (nearest != null && _disguise.DisguiseAsScene(nearest.transform, null)) return;
            if (!_disguise.IsDisguised) _disguise.Disguise();
        }

        float BlendScore(Vector3 spot, out PropDecoy pick)
        {
            pick = null;
            _near.Clear();
            float radiusSqr = blendRadius * blendRadius;
            foreach (var decoy in PropDecoy.All)
            {
                Vector3 delta = decoy.transform.position - spot;
                delta.y = 0f;
                if (delta.sqrMagnitude <= radiusSqr) _near.Add(decoy);
            }
            if (_near.Count == 0) return -4f;

            float best = float.MinValue;
            float duplicateSqr = duplicateRadius * duplicateRadius;
            for (int i = 0; i < _near.Count; i++)
            {
                if (!_near[i].TryGetSignature(out PropSignature signature)) continue;

                int far = 0;
                bool tooClose = false;
                for (int j = 0; j < _near.Count; j++)
                {
                    if (!_near[j].TryGetSignature(out PropSignature other) || !signature.Similar(other)) continue;
                    Vector3 delta = _near[j].transform.position - spot;
                    delta.y = 0f;
                    if (delta.sqrMagnitude < duplicateSqr) tooClose = true;
                    else far++;
                }

                float score = blendBonus * Mathf.Min(3, far) - (tooClose ? duplicatePenalty : 0f) + Random.value * 0.5f;
                if (score <= best) continue;
                best = score;
                pick = _near[i];
            }
            return pick == null ? -4f : best;
        }

        bool IsWatched(float range, out IHunter watcher)
        {
            watcher = null;
            foreach (var hunter in HuntRegistry.Hunters)
            {
                if (hunter == null || !hunter.IsAlive) continue;
                Vector3 to = transform.position - hunter.transform.position;
                float distance = to.magnitude;
                if (distance > range) continue;
                if (distance > 3f && hunter is HunterBot bot && Vector3.Angle(bot.transform.forward, to) > bot.viewAngle * 0.5f) continue;
                if (!IsSeenBy(hunter)) continue;
                watcher = hunter;
                return true;
            }
            return false;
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

        float SneakyBonus(IHunter hunter, Vector3 spot)
        {
            float bonus = SearchMemory.Freshness(spot) * 6f;
            Vector3 to = spot - hunter.transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 1f && Vector3.Angle(hunter.transform.forward, to) > 120f) bonus += 5f;
            return bonus;
        }

        Vector3 PickHidingSpot(bool cover)
        {
            Vector3 best = transform.position;
            float bestScore = float.MinValue;
            float randomRange = _profile.Restless > 0f ? 8f : 4f;
            float lengthFactor = Personality == HiderPersonality.Stoic ? 1.8f : 1f;
            float spread = distanceWeight * (Personality == HiderPersonality.Timid ? 1.6f : 1f);

            for (int i = 0; i < candidateCount; i++)
            {
                Vector3 candidate;
                bool nearDecoy = false;
                if (PropDecoy.All.Count > 0 && Random.value < preferDecoyChance)
                {
                    var decoy = PropDecoy.All[Random.Range(0, PropDecoy.All.Count)];
                    Vector2 o = Random.insideUnitCircle.normalized * (decoyOffset + decoy.Radius);
                    candidate = decoy.transform.position + new Vector3(o.x, 0f, o.y);
                    nearDecoy = true;
                }
                else
                {
                    Vector2 r = Random.insideUnitCircle * searchRadius;
                    candidate = _areaCenter + new Vector3(r.x, 0f, r.y);
                }

                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;
                if (!_agent.CalculatePath(hit.position, _path) || _path.status != NavMeshPathStatus.PathComplete) continue;

                float score = Random.Range(0f, randomRange);
                if (nearDecoy) score += decoyBonus;
                score -= PathLength(_path) * pathLengthPenalty * (cover ? 2f : 1f) * lengthFactor;
                score += BlendScore(hit.position, out _);

                bool anyHunter = false;
                foreach (var hunter in HuntRegistry.Hunters)
                {
                    if (hunter == null || !hunter.IsAlive) continue;
                    anyHunter = true;
                    float d = Vector3.Distance(hit.position, hunter.transform.position);
                    score += Mathf.Min(d, 25f) * spread;
                    if (d < minDistanceFromHunter) score -= 50f;
                    if (IsCoveredFrom(hunter, hit.position)) score += coverBonus;
                    if (Personality == HiderPersonality.Sneaky) score += SneakyBonus(hunter, hit.position);
                }
                if (!anyHunter && _hunter != null)
                {
                    float d = Vector3.Distance(hit.position, _hunter.position);
                    score += Mathf.Min(d, 25f) * spread;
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
