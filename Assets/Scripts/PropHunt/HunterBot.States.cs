using UnityEngine;
using Random = UnityEngine.Random;

namespace PropHunt.Hunt
{
    public partial class HunterBot
    {
        abstract class State
        {
            protected readonly HunterBot B;

            protected State(HunterBot bot) => B = bot;

            public virtual string Name => GetType().Name.Replace("State", "");
            public virtual void Enter() { }
            public virtual void Tick() { }
            public virtual void Exit() { }
        }

        sealed class IdleState : State
        {
            public IdleState(HunterBot bot) : base(bot) { }

            public override void Enter()
            {
                if (B._agent.enabled && B._agent.isOnNavMesh) B._agent.ResetPath();
            }
        }

        sealed class PatrolState : State
        {
            public PatrolState(HunterBot bot) : base(bot) { }

            public override string Name => B.role == HunterRole.Sweeper ? "Patrol/Sweep" : "Patrol/Track";

            public override void Enter()
            {
                B._agent.speed = B.patrolSpeed;
                B._agent.stoppingDistance = 0.5f;
                B.ResetStuck();
                for (int i = 0; i < 8; i++)
                    if (B.MoveTo(B.PickPatrolPoint())) return;
            }

            public override void Tick()
            {
                if (B.Arrived() || B.IsStuck()) Enter();
            }
        }

        sealed class InvestigateState : State
        {
            public Vector3 Point;

            public InvestigateState(HunterBot bot) : base(bot) { }

            public override void Enter()
            {
                B._agent.speed = B.patrolSpeed * 1.2f;
                B._agent.stoppingDistance = 0.8f;
                B.ResetStuck();
                if (!B.MoveTo(Point, 4f)) B.Patrol();
            }

            public override void Tick()
            {
                if (!B.Arrived() && !B.IsStuck()) return;
                int points = B.role == HunterRole.Sweeper ? B.searchPoints : Mathf.Max(1, B.searchPoints - 2);
                B.GoSearch(Point, points);
            }
        }

        sealed class InspectState : State
        {
            enum Phase { Approach, Orbit, Poke }

            const float Timeout = 14f;

            Transform _target;
            Hider _hider;
            float _score;
            float _best;
            float _timer;
            float _phaseTimer;
            float _nextRepath;
            float _nextEvaluate;
            float _angle;
            float _direction;
            float _radius;
            Phase _phase;

            public InspectState(HunterBot bot) : base(bot) { }

            public override string Name => "Inspect/" + _phase;

            public Vector3 CenterPoint => _target != null ? _target.position : B.transform.position;

            public void Begin(Transform target, Hider hider, float score)
            {
                _target = target;
                _hider = hider;
                _score = score;
            }

            public override void Enter()
            {
                _timer = 0f;
                _phaseTimer = 0f;
                _nextRepath = 0f;
                _nextEvaluate = 0f;
                _best = _score;
                _phase = Phase.Approach;
                _direction = Random.value < 0.5f ? -1f : 1f;
                _radius = ComputeRadius();
                B._agent.speed = B.patrolSpeed;
                B._agent.stoppingDistance = 0.3f;
                B.ResetStuck();
                if (_target != null) B.MoveTo(_target.position, 3f);
            }

            public override void Tick()
            {
                if (_target == null || !_target.gameObject.activeInHierarchy || (_hider != null && !_hider.IsAlive))
                {
                    B.Patrol();
                    return;
                }
                if (_hider != null && !IsDisguised(_hider))
                {
                    B.StartChase(_hider);
                    return;
                }

                _timer += Time.deltaTime;
                if (_timer > Timeout)
                {
                    Finish();
                    return;
                }

                Vector3 flat = _target.position - B.transform.position;
                flat.y = 0f;
                float distance = flat.magnitude;

                if (_phase == Phase.Approach) TickApproach(distance);
                else if (_phase == Phase.Orbit) TickOrbit();
                else TickPoke(distance);
            }

            void TickApproach(float distance)
            {
                if (distance > B.inspectDistance + _radius * 0.5f)
                {
                    if (Time.time >= _nextRepath)
                    {
                        _nextRepath = Time.time + 0.5f;
                        B.MoveTo(_target.position, 3f);
                    }
                    if (B.IsStuck()) Finish();
                    return;
                }

                _phase = Phase.Orbit;
                _phaseTimer = 0f;
                _angle = Mathf.Atan2(B.transform.position.z - _target.position.z, B.transform.position.x - _target.position.x);
                B._agent.stoppingDistance = 0.1f;
                B.ResetStuck();
            }

            void TickOrbit()
            {
                _phaseTimer += Time.deltaTime;
                float orbitRadius = Mathf.Max(B.orbitRadius, _radius + 1.1f);
                _angle += _direction * Time.deltaTime * B.patrolSpeed / orbitRadius;

                if (Time.time >= _nextRepath)
                {
                    _nextRepath = Time.time + 0.2f;
                    Vector3 c = _target.position;
                    B.MoveTo(c + new Vector3(Mathf.Cos(_angle), 0f, Mathf.Sin(_angle)) * orbitRadius, 2.5f);
                }

                if (Time.time >= _nextEvaluate)
                {
                    _nextEvaluate = Time.time + B.scanInterval;
                    float now = B.Suspicion(_target, _hider, 1f);
                    if (now > _best) _best = now;
                }

                if (_phaseTimer < B.orbitTime * (B.IsCautious ? 1.4f : 1f)) return;
                Decide();
            }

            void TickPoke(float distance)
            {
                _phaseTimer += Time.deltaTime;
                float reach = B.pokeDistance + _radius;

                if (distance > reach)
                {
                    if (Time.time >= _nextRepath)
                    {
                        _nextRepath = Time.time + 0.25f;
                        B.MoveTo(_target.position, 2.5f);
                    }
                    if (_phaseTimer > 5f || B.IsStuck()) Finish();
                    return;
                }

                B.Face(_target.position);
                if (B._agent.hasPath) B._agent.ResetPath();

                if (_hider != null && _hider.IsAlive)
                {
                    _hider.Poke();
                    if (B.shareIntel) HunterIntel.ReportSighting(B, _hider, _hider.transform.position);
                    HunterIntel.MarkChecked(_target);
                    B.StartChase(_hider);
                    return;
                }
                Finish();
            }

            void Decide()
            {
                float score = _best;
                float shootChance;
                if (score >= B.shootThreshold) shootChance = 0.85f;
                else if (score >= B.pokeThreshold) shootChance = 0f;
                else shootChance = B.suspectDecoyChance;
                if (B.IsCautious) shootChance *= B.cautiousSuspectMultiplier;

                if (Time.time >= B._nextFire && Random.value < shootChance)
                {
                    Vector3 point = _hider != null ? AimPoint(_hider) : _target.position + Vector3.up * 0.5f;
                    B.Shoot(_hider, point, true);
                    if (_hider != null && _hider.IsAlive)
                    {
                        if (B.shareIntel) HunterIntel.ReportSighting(B, _hider, _hider.transform.position);
                        HunterIntel.MarkChecked(_target);
                        B.StartChase(_hider);
                        return;
                    }
                    Finish();
                    return;
                }

                if (score >= B.pokeThreshold)
                {
                    _phase = Phase.Poke;
                    _phaseTimer = 0f;
                    _nextRepath = 0f;
                    B._agent.stoppingDistance = 0.1f;
                    B.ResetStuck();
                    return;
                }
                Finish();
            }

            void Finish()
            {
                HunterIntel.MarkChecked(_target);
                if (B._state == this) B.Patrol();
            }

            float ComputeRadius()
            {
                if (_target == null) return 0.5f;
                var decoy = _target.GetComponent<PropDecoy>();
                if (decoy != null) return decoy.Radius;
                if (_hider != null && _hider.Disguise != null)
                {
                    Transform visual = _hider.Disguise.VisualTransform;
                    if (visual != null && PropSignature.TryCompute(visual, out PropSignature signature)) return signature.Radius;
                }
                return 0.5f;
            }
        }

        sealed class ChaseState : State
        {
            public Hider Target;

            string _style = "Direct";
            Vector3 _lastPos;
            float _lastSeen;
            float _strafe = 1f;
            float _strafeSwitch;
            float _react;

            public ChaseState(HunterBot bot) : base(bot) { }

            public override string Name => "Chase/" + _style;

            public Vector3 LastPos => _lastPos;

            public override void Enter()
            {
                _lastSeen = Time.time;
                _lastPos = Target != null ? Target.transform.position : B.transform.position;
                _react = 0f;
                B._agent.speed = B.chaseSpeed;
                B._agent.stoppingDistance = 3f;
                B.ResetStuck();
            }

            public override void Tick()
            {
                var h = Target;
                if (!IsValid(h))
                {
                    B._aim = 0f;
                    B.GoSearch(_lastPos, B.searchPoints);
                    return;
                }

                float dt = Time.deltaTime;
                Vector3 aim = AimPoint(h);
                bool visible = B.CanSee(h.transform, aim);
                if (visible)
                {
                    _lastSeen = Time.time;
                    _lastPos = h.transform.position;
                    B._alert = 1f;
                    _react += dt;
                    B._aim = Mathf.Min(1f, B._aim + dt / Mathf.Max(0.1f, B.aimTime));
                    if (B.shareIntel) HunterIntel.ReportSighting(B, h, _lastPos);
                }
                else
                {
                    B._aim = Mathf.Max(0f, B._aim - dt * 1.5f);
                    if (Time.time - _lastSeen > B.loseTargetTime)
                    {
                        B._aim = 0f;
                        B.GoSearch(_lastPos, B.searchPoints);
                        return;
                    }
                }

                Vector3 pos = B.transform.position;
                Vector3 targetPos = h.transform.position;
                float dist = Vector3.Distance(pos, targetPos);
                Vector3 dest = visible ? targetPos : _lastPos;
                float speed = B.chaseSpeed;
                float stop = 4f;

                HunterBot partner = visible && B.shareIntel ? B.FindChasePartner(h) : null;
                if (partner != null)
                {
                    if (B.role == HunterRole.Sweeper)
                    {
                        _style = "CutOff";
                        dest = B.CutOffPoint(targetPos, partner.transform.position);
                    }
                    else
                    {
                        _style = "Flank";
                        dest = B.FlankPoint(targetPos, partner.transform.position);
                    }
                    stop = 1.5f;
                }
                else if (visible && dist < B.strafeDistance)
                {
                    _style = "Strafe";
                    if (Time.time >= _strafeSwitch)
                    {
                        _strafe = -_strafe;
                        _strafeSwitch = Time.time + Random.Range(1f, 2.2f);
                    }
                    Vector3 toTarget = targetPos - pos;
                    toTarget.y = 0f;
                    dest = pos + Vector3.Cross(Vector3.up, toTarget.normalized) * _strafe * 2.5f;
                    stop = 0.3f;
                }
                else if (dist > B.rushDistance)
                {
                    _style = "Rush";
                    speed = B.chaseSpeed * (B.role == HunterRole.Tracker ? 1.15f : 1.05f);
                    stop = 6f;
                }
                else
                {
                    _style = "Standoff";
                    stop = 4.5f;
                }

                B._agent.speed = speed;
                B._agent.stoppingDistance = stop;
                if (!B.MoveTo(dest, 2.5f)) B.MoveTo(targetPos, 3f);

                if (visible && dist <= B.engageDistance && _react >= B.reactionTime && Time.time >= B._nextFire)
                {
                    B.Face(targetPos);
                    float chance = B.HitChance(h, dist);
                    B.Shoot(h, aim, Random.value < chance, Mathf.Lerp(0.5f, 2.6f, 1f - chance));
                }
            }
        }

        sealed class SearchState : State
        {
            Vector3 _center;
            int _left;
            float _wait;
            bool _scanning;

            public SearchState(HunterBot bot) : base(bot) { }

            public Vector3 Center => _center;

            public void Setup(Vector3 center, int points)
            {
                _center = center;
                _left = points;
            }

            public override void Enter()
            {
                B._agent.speed = B.patrolSpeed;
                B._agent.stoppingDistance = 0.5f;
                B.ResetStuck();
                _wait = 0f;
                _scanning = !B.MoveTo(_center, 4f);
            }

            public override void Tick()
            {
                if (_scanning)
                {
                    B.transform.Rotate(0f, 140f * Time.deltaTime, 0f);
                    _wait += Time.deltaTime;
                    if (_wait >= B.searchPauseTime)
                    {
                        _scanning = false;
                        Next();
                    }
                    return;
                }

                if (B.Arrived() || B.IsStuck())
                {
                    _scanning = true;
                    _wait = 0f;
                    if (B._agent.hasPath) B._agent.ResetPath();
                }
            }

            void Next()
            {
                if (_left <= 0)
                {
                    B.Patrol();
                    return;
                }
                _left--;
                B.ResetStuck();

                Vector3 point;
                if (!SearchMemory.TryPickStaleNear(_center, B.searchRadius, B.transform.position, out point))
                {
                    Vector2 r = Random.insideUnitCircle * B.searchRadius;
                    point = _center + new Vector3(r.x, 0f, r.y);
                }
                if (!B.MoveTo(point, 4f))
                {
                    _scanning = true;
                    _wait = 0f;
                }
            }
        }
    }
}
