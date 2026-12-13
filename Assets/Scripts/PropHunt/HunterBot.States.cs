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
                if (B.Arrived() || B.IsStuck()) B.GoSearch(Point, Mathf.Max(1, B.searchPoints - 2));
            }
        }

        sealed class InspectState : State
        {
            Transform _target;
            Hider _hider;
            float _timer;

            public InspectState(HunterBot bot) : base(bot) { }

            public void Begin(Transform target, Hider hider)
            {
                _target = target;
                _hider = hider;
            }

            public override void Enter()
            {
                _timer = 0f;
                B._agent.speed = B.patrolSpeed;
                B._agent.stoppingDistance = B.inspectDistance * 0.8f;
                B.ResetStuck();
                if (_target != null) B._agent.SetDestination(_target.position);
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

                Vector3 flat = _target.position - B.transform.position;
                flat.y = 0f;
                if (flat.magnitude > B.inspectDistance)
                {
                    if (B.IsStuck())
                    {
                        HunterIntel.Checked[_target] = _target.position;
                        B.Patrol();
                    }
                    return;
                }

                if (B._agent.hasPath) B._agent.ResetPath();
                B.Face(_target.position);
                _timer += Time.deltaTime;
                if (_timer < B.inspectTime * (B.IsCautious ? 1.5f : 1f)) return;

                HunterIntel.Checked[_target] = _target.position;
                float chance = _hider != null ? B.suspectHiderChance : B.suspectDecoyChance;
                if (B.IsCautious) chance *= B.cautiousSuspectMultiplier;
                if (Random.value < chance && Time.time >= B._nextFire)
                {
                    Vector3 point = _hider != null ? AimPoint(_hider) : _target.position + Vector3.up * 0.5f;
                    B.Shoot(_hider, point, true);
                }
                if (B._state == this) B.Patrol();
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

            public ChaseState(HunterBot bot) : base(bot) { }

            public override string Name => "Chase/" + _style;

            public override void Enter()
            {
                _lastSeen = Time.time;
                _lastPos = Target != null ? Target.transform.position : B.transform.position;
                B._agent.speed = B.chaseSpeed;
                B._agent.stoppingDistance = 3f;
                B.ResetStuck();
            }

            public override void Tick()
            {
                var h = Target;
                if (!IsValid(h))
                {
                    B.GoSearch(_lastPos, B.searchPoints);
                    return;
                }

                Vector3 aim = AimPoint(h);
                bool visible = B.CanSee(h.transform, aim);
                if (visible)
                {
                    _lastSeen = Time.time;
                    _lastPos = h.transform.position;
                    B._alert = 1f;
                    if (B.shareIntel) HunterIntel.ReportSighting(B, h, _lastPos);
                }
                else if (Time.time - _lastSeen > B.loseTargetTime)
                {
                    B.GoSearch(_lastPos, B.searchPoints);
                    return;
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
                    _style = "Flank";
                    dest = B.FlankPoint(targetPos, partner.transform.position);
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
                    speed = B.chaseSpeed * 1.15f;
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

                if (visible && dist <= B.engageDistance && Time.time >= B._nextFire)
                {
                    B.Face(targetPos);
                    B.Shoot(h, aim, Random.value < B.HitChanceAt(dist));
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
                Vector2 r = Random.insideUnitCircle * B.searchRadius;
                if (!B.MoveTo(_center + new Vector3(r.x, 0f, r.y), 4f))
                {
                    _scanning = true;
                    _wait = 0f;
                }
            }
        }
    }
}
