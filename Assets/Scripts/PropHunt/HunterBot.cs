using System;
using System.Collections.Generic;
using PropHunt.Interaction;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace PropHunt.Hunt
{
    public enum HunterRole { Tracker, Sweeper }

    [RequireComponent(typeof(NavMeshAgent))]
    public partial class HunterBot : MonoBehaviour, IHunter
    {
        public static readonly List<HunterBot> All = new();

        public HunterRole role = HunterRole.Tracker;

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
        public float movingGain = 0.7f;
        public float movingMemory = 0.9f;
        public float closeNoiseDistance = 4.5f;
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
        public float aimTime = 0.7f;
        public float reactionTime = 0.35f;
        [Range(0f, 1f)] public float movingAimPenalty = 0.3f;
        [Range(0f, 1f)] public float targetMovingPenalty = 0.25f;
        [Range(0f, 1f)] public float recoilPenalty = 0.35f;

        [Header("Combat")]
        public float engageDistance = 15f;
        public float rushDistance = 11f;
        public float strafeDistance = 5f;
        public float flankDistance = 5f;

        [Header("Prop guessing")]
        public float inspectDistance = 2.5f;
        public float inspectTime = 1.2f;
        [Range(0f, 1f)] public float suspectDecoyChance = 0.15f;
        public float inspectScore = 0.3f;
        public float pokeThreshold = 0.2f;
        public float shootThreshold = 0.6f;
        public float curiosityInterval = 6f;
        public float orbitTime = 1.5f;
        public float orbitRadius = 2.2f;
        public float pokeDistance = 0.9f;

        [Header("Patrol and search")]
        public float patrolRadius = 30f;
        public float patrolSpeed = 3.5f;
        public float chaseSpeed = 5.5f;
        public int searchPoints = 4;
        public float searchRadius = 7f;
        public float searchPauseTime = 1.2f;
        public float claimSeconds = 14f;

        [Header("Cooperation")]
        public bool shareIntel = true;
        public bool useSectors = true;

        public float Health { get; private set; }
        public float MaxHealth => maxHealth;
        public bool IsAlive => Health > 0f;
        public bool CanShoot { get; set; }
        public bool IsCautious => Health <= maxHealth * cautiousHealthRatio;
        public float Alertness => _alert;
        public float AimProgress => _aim;
        public string StateLabel => _state != null ? _state.Name : "Idle";
        public string LastTransition { get; private set; } = "-";
        public string LastEvaluation { get; private set; } = "-";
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
        float _aim;
        float _recoil;
        float _nextScan;
        float _nextFire;
        float _nextDoorCheck;
        float _nextNoiseReaction;
        float _nextCuriosity;
        float _stuckTimer;

        bool _baseCaptured;
        float _baseViewRange;
        float _baseViewAngle;
        float _baseFireCooldown;
        float _baseChaseSpeed;
        float _basePatrolSpeed;
        float _hearing = 1f;
        float _suspicionBonus;
        float _anomalyWeight = 0.45f;
        float _hitMultiplier = 1f;
        float _recheck = 30f;

        readonly Dictionary<Transform, float> _scrutiny = new();
        readonly HashSet<Transform> _touched = new();
        readonly List<Transform> _scrutinyKeys = new();

        Vector3 EyePos => transform.position + Vector3.up * eyeHeight;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            _agent.avoidancePriority = Random.Range(30, 60);
            Health = maxHealth;
            _tracer = ShotTracer.Create(transform, new Color(1f, 0.3f, 0.2f, 1f), new Color(1f, 0.1f, 0.1f, 0.4f));

            CaptureBase();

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

        public void SetRole(HunterRole value)
        {
            role = value;
            ApplyDifficulty(AIDifficulty.Current);
        }

        void CaptureBase()
        {
            if (_baseCaptured) return;
            _baseCaptured = true;
            _baseViewRange = viewRange;
            _baseViewAngle = viewAngle;
            _baseFireCooldown = fireCooldown;
            _baseChaseSpeed = chaseSpeed;
            _basePatrolSpeed = patrolSpeed;
        }

        public void ApplyDifficulty(AIDifficultyPreset p)
        {
            CaptureBase();
            bool sweeper = role == HunterRole.Sweeper;
            viewRange = _baseViewRange * p.viewRangeMultiplier * (sweeper ? 1.1f : 1f);
            viewAngle = Mathf.Min(300f, _baseViewAngle * p.viewAngleMultiplier * (sweeper ? 1.1f : 1f));
            fireCooldown = _baseFireCooldown * p.fireCooldownMultiplier;
            chaseSpeed = _baseChaseSpeed * p.chaseSpeedMultiplier * (sweeper ? 1f : 1.08f);
            patrolSpeed = _basePatrolSpeed * (sweeper ? 0.92f : 1f);
            aimTime = p.aimTime;
            reactionTime = p.reactionTime;
            _hearing = p.hearingMultiplier;
            _suspicionBonus = p.suspicionBonus;
            _anomalyWeight = p.anomalyWeight;
            _hitMultiplier = p.hitChanceMultiplier;
            _recheck = p.recheckSeconds;
            SearchMemory.Memory = p.searchMemorySeconds;
        }

        public void BeginRound(Vector3 spawn, Quaternion rotation, Vector3 areaCenter, IReadOnlyList<Hider> targets)
        {
            ApplyDifficulty(AIDifficulty.Current);
            _areaCenter = areaCenter;
            _targets = targets ?? Array.Empty<Hider>();
            _doors = FindObjectsByType<Door>(FindObjectsInactive.Include);
            if (!_agent.enabled) _agent.enabled = true;
            _agent.Warp(spawn);
            transform.rotation = rotation;
            _alert = 0f;
            _aim = 0f;
            _recoil = 0f;
            _nextCuriosity = 0f;
            _scrutiny.Clear();
            LastEvaluation = "-";
            ResetHunter();
            Stop();
            SearchMemory.BeginRound(areaCenter, patrolRadius + 8f);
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

            float dt = Time.deltaTime;
            _alert = Mathf.Max(0f, _alert - alertDecay * dt);
            _recoil = Mathf.Max(0f, _recoil - dt / 1.6f);
            if (_state != _chase) _aim = Mathf.Max(0f, _aim - dt * 2f);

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
            SearchMemory.MarkView(EyePos, transform.forward, viewRange * 0.8f, viewAngle * 0.5f);
            if (_state == _chase) return;

            Hider strongest = null;
            float gain = 0f;
            foreach (var h in _targets)
            {
                if (!IsValid(h)) continue;
                bool disguised = IsDisguised(h);
                bool exposed = disguised && (Time.time - h.Disguise.LastChangeTime < noticeChangeTime || h.IsExposed);
                bool moving = disguised && h.Disguise.RecentlyMoved(movingMemory);
                if (disguised && !exposed && !moving) continue;
                if (!CanSee(h.transform, AimPoint(h))) continue;

                float d = Vector3.Distance(transform.position, h.transform.position);
                float g = exposed ? 1f : moving ? movingGain : Mathf.Lerp(closeGain, farGain, Mathf.Clamp01(d / viewRange)) * scanInterval;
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
            else if (_alert >= investigateThreshold && _state != _inspect)
            {
                Vector3 seen = strongest.transform.position;
                if (_state != _investigate) GoInvestigate(seen);
                else if ((seen - _investigate.Point).sqrMagnitude > 4f)
                {
                    _investigate.Point = seen;
                    MoveTo(seen, 4f);
                }
            }
        }

        void ConsiderProps()
        {
            Transform best = null;
            Hider bestHider = null;
            float bestScore = 0f;
            float bestPriority = float.MinValue;
            bool bestIsCuriosity = false;

            _touched.Clear();
            foreach (var decoy in PropDecoy.All) Consider(decoy.transform, null);
            foreach (var h in _targets)
                if (IsValid(h) && IsDisguised(h)) Consider(h.transform, h);
            DecayScrutiny();

            if (best == null) return;
            if (bestIsCuriosity) _nextCuriosity = Time.time + curiosityInterval;
            _inspect.Begin(best, bestHider, bestScore);
            SetState(_inspect);

            void Consider(Transform t, Hider h)
            {
                if (HunterIntel.IsRecentlyChecked(t, _recheck)) return;
                Vector3 position = h != null ? h.transform.position : t.position;
                Vector3 point = h != null ? AimPoint(h) : t.position + Vector3.up * 0.5f;
                float d = Vector3.Distance(transform.position, position);
                if (d > viewRange || !CanSee(t, point)) return;

                float recognition = Mathf.Clamp01(AddScrutiny(t, d) / 1.2f);
                float score = Suspicion(t, h, recognition);
                float priority;
                bool curiosity = false;
                if (score >= inspectScore) priority = score * 8f - d * 0.25f;
                else if (h == null && Time.time >= _nextCuriosity)
                {
                    priority = 0.5f - d * 0.25f;
                    curiosity = true;
                }
                else return;

                if (priority <= bestPriority) return;
                bestPriority = priority;
                best = t;
                bestHider = h;
                bestScore = score;
                bestIsCuriosity = curiosity;
            }
        }

        float AddScrutiny(Transform t, float distance)
        {
            float gain = scanInterval * Mathf.Lerp(1.4f, 0.4f, Mathf.Clamp01(distance / Mathf.Max(1f, viewRange)));
            _scrutiny.TryGetValue(t, out float value);
            value = Mathf.Min(3f, value + gain);
            _scrutiny[t] = value;
            _touched.Add(t);
            return value;
        }

        void DecayScrutiny()
        {
            _scrutinyKeys.Clear();
            _scrutinyKeys.AddRange(_scrutiny.Keys);
            foreach (var key in _scrutinyKeys)
            {
                if (_touched.Contains(key)) continue;
                float value = _scrutiny[key] - scanInterval * 0.5f;
                if (value <= 0f || key == null) _scrutiny.Remove(key);
                else _scrutiny[key] = value;
            }
        }

        float Suspicion(Transform t, Hider h, float recognition)
        {
            Vector3 position = h != null ? h.transform.position : t.position;
            float memory = 0f;
            float duplicate = 0f;
            float context = 0f;
            float movement = 0f;
            float exposure = 0f;

            if (h != null)
            {
                Transform visual = h.Disguise != null ? h.Disguise.VisualTransform : null;
                if (visual != null && PropSignature.TryCompute(visual, out PropSignature signature))
                {
                    if (!MapMemory.Knows(signature, position)) memory = _anomalyWeight * recognition;
                    if (MapMemory.CountSimilar(signature, position, 2.2f, 0.3f) > 0) duplicate = 0.12f * recognition;

                    int near = MapMemory.CountSimilar(signature, position, 9f, 0.3f);
                    if (near == 0) context = 0.18f * recognition;
                    else if (near >= 3) context = -0.1f * recognition;
                }
                if (h.Disguise != null && h.Disguise.RecentlyMoved(6f)) movement = 0.45f;
                if (h.IsExposed) exposure = 0.8f;
            }

            float noise = HuntRegistry.NoiseEvidence(position) * 0.3f;
            float score = Mathf.Clamp01(_suspicionBonus + memory + duplicate + context + movement + exposure + noise);
            LastEvaluation = $"{CleanName(t)}: {score:0.00} (mem {memory:0.00} dup {duplicate:0.00} ctx {context:0.00} mov {movement:0.00} exp {exposure:0.00} noise {noise:0.00})";
            return score;
        }

        static string CleanName(Transform t) => PropMorph.CleanName(t.name);

        void OnNoise(NoiseEvent e)
        {
            if (!hearingEnabled || !CanShoot || !IsAlive || e.FromHunter) return;
            if (e.Source != null && e.Source.transform.IsChildOf(transform)) return;
            if (e.Alerting) HuntRegistry.NoteNoise(e.Position, e.Kind);
            if (_state == _chase || (_state == _inspect && !e.Alerting) || Time.time < _nextNoiseReaction) return;

            float distance = Vector3.Distance(e.Position, transform.position);
            if (e.Alerting && e.Source != null && distance <= closeNoiseDistance)
            {
                var source = e.Source.GetComponent<Hider>();
                if (IsValid(source) && CanSee(source.transform, AimPoint(source)))
                {
                    StartChase(source);
                    return;
                }
            }

            float loud = NoiseSystem.Loudness(e, transform) * _hearing;
            if (e.Alerting && distance < e.Radius) loud = Mathf.Max(loud, 0.6f);
            if (loud <= 0f) return;
            if (role == HunterRole.Sweeper && !e.Alerting && loud < 0.5f) return;

            _nextNoiseReaction = Time.time + 0.5f;
            _alert = Mathf.Min(0.9f, _alert + 0.25f + 0.5f * loud);
            if (_alert < investigateThreshold) return;

            float spread = e.Alerting ? Mathf.Clamp(distance * 0.4f, 3f, 14f) : Mathf.Clamp(distance * 0.1f, 0f, 3f);
            if (role == HunterRole.Sweeper) spread *= 1.3f;
            Vector2 offset = Random.insideUnitCircle * spread;
            GoInvestigate(e.Position + new Vector3(offset.x, 0f, offset.y));
        }

        void OnTeamSighting(HunterBot reporter, Hider target, Vector3 position)
        {
            if (!shareIntel || reporter == this || !CanShoot || !IsAlive) return;
            if (_state == _chase || _state == _inspect) return;

            _alert = Mathf.Max(_alert, 0.6f);
            _investigate.Point = role == HunterRole.Sweeper
                ? CutOffPoint(position, reporter.transform.position)
                : FlankPoint(position, reporter.transform.position);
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

        public bool TryGetFocusPoint(out Vector3 point, out string label)
        {
            point = default;
            label = null;
            if (_state == _investigate)
            {
                point = _investigate.Point;
                label = "investigate";
                return true;
            }
            if (_state == _search)
            {
                point = _search.Center;
                label = "search";
                return true;
            }
            if (_state == _chase)
            {
                point = _chase.LastPos;
                label = "last seen";
                return true;
            }
            if (_state == _inspect)
            {
                point = _inspect.CenterPoint;
                label = "inspect";
                return true;
            }
            if (_state == _patrol && _agent != null && _agent.hasPath)
            {
                point = _agent.destination;
                label = "patrol";
                return true;
            }
            return false;
        }

        float HitChance(Hider target, float distance)
        {
            float chance = Mathf.Lerp(hitChanceNear, hitChanceFar, Mathf.Clamp01(distance / Mathf.Max(1f, viewRange)));
            float aim = Mathf.Lerp(0.45f, 1f, Mathf.Clamp01(_aim));
            float own = 1f - movingAimPenalty * Mathf.Clamp01(_agent.velocity.magnitude / Mathf.Max(0.1f, chaseSpeed));
            float theirs = 1f - targetMovingPenalty * Mathf.Clamp01(TargetSpeed(target) / 6f);
            float recoil = 1f - recoilPenalty * Mathf.Clamp01(_recoil);
            return Mathf.Clamp01(chance * aim * own * theirs * recoil * _hitMultiplier);
        }

        static float TargetSpeed(Hider h) => h != null && h.Disguise != null ? h.Disguise.Speed : 0f;

        void Shoot(Hider target, Vector3 point, bool hit, float spread = 1.2f)
        {
            _nextFire = Time.time + fireCooldown;
            _recoil = Mathf.Min(1.5f, _recoil + 0.6f);
            Vector3 end = point;
            if (!hit) end += Random.insideUnitSphere * spread;
            else if (target != null) target.TakeDamage(damage, name);
            else ApplyPenalty();

            NoiseSystem.Emit(transform.position, shotNoiseRadius, true, gameObject, false, NoiseKind.Shot);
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

        Vector3 CutOffPoint(Vector3 target, Vector3 partnerPosition)
        {
            Vector3 dir = target - partnerPosition;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = transform.forward;
            Vector3 point = target + dir.normalized * (flankDistance + 4f);
            return NavMesh.SamplePosition(point, out NavMeshHit hit, 6f, NavMesh.AllAreas) ? hit.position : target;
        }

        Vector3 PickPatrolPoint()
        {
            if (SearchMemory.Ready)
            {
                float sweep = role == HunterRole.Sweeper ? 0.85f : 0.4f;
                if (Random.value < sweep && SearchMemory.TryPickFrontier(All.IndexOf(this) + 1, transform.position, claimSeconds, out Vector3 frontier))
                    return frontier;
            }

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

        float _blindUntil;

        /// <summary>Flashbang: the bot sees nothing for <paramref name="seconds"/>.</summary>
        public void Blind(float seconds) => _blindUntil = Mathf.Max(_blindUntil, Time.time + seconds);
        public bool IsBlind => Time.time < _blindUntil;

        bool CanSee(Transform target, Vector3 point)
        {
            if (IsBlind) return false;
            Vector3 eye = EyePos;
            if (PropHunt.Grenades.SmokeZone.Blocks(eye, point)) return false;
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
