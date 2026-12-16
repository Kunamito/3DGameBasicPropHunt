using System.Collections.Generic;
using PropHunt.Core;
using PropHunt.Hunt;
using UnityEngine;

namespace PropHunt.Grenades
{
    /// <summary>
    /// Skill 17 - thrown grenade following a ballistic (lob) trajectory.
    /// The flight is simulated by hand (gravity + sphere casts + bounces) at a fixed time step, so every
    /// machine of an online game computes the same path from the same launch values: only the launch
    /// is sent over the network. Pooled with <see cref="SimplePool"/>.
    /// </summary>
    public class GrenadeProjectile : MonoBehaviour
    {
        public const float Radius = 0.1f;
        const float MaxLifetime = 10f;
        const float Step = 0.02f;

        public GrenadeType type;

        GrenadeDefinition _def;
        GameObject _thrower;
        int _seed;
        Vector3 _pos, _vel;
        float _age, _accumulator, _restTime;
        bool _resting, _done;
        Vector3 _spinAxis;

        static readonly RaycastHit[] Hits = new RaycastHit[16];

        // ------------------------------------------------------------------ spawn

        /// <summary>Creates (or reuses) a grenade of this type and throws it. Called on every machine for an online throw.</summary>
        public static GrenadeProjectile Launch(GrenadeType type, Vector3 origin, Vector3 velocity, GameObject thrower, int seed)
        {
            var def = GrenadeDefinition.Get(type);
            var go = SimplePool.Get("Grenade_" + type, () => Build(def), origin, Random.rotation);
            var g = go.GetComponent<GrenadeProjectile>();
            g.Begin(def, origin, velocity, thrower, seed);
            return g;
        }

        static GameObject Build(GrenadeDefinition def)
        {
            GameObject go;
            if (def.prefab != null)
            {
                go = Instantiate(def.prefab);
                go.name = def.prefab.name;
            }
            else
            {
                // Fallback when the assets were not generated: coloured sphere
                go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                go.name = "Grenade_" + def.type;
                go.transform.localScale = Vector3.one * Radius * 2f;
                var r = go.GetComponent<Renderer>();
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", def.color);
                block.SetColor("_Color", def.color);
                r.SetPropertyBlock(block);
            }
            // The flight is simulated by hand: no physics on the projectile
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
            var g = go.GetComponent<GrenadeProjectile>();
            if (g == null) g = go.AddComponent<GrenadeProjectile>();
            g.type = def.type;
            return go;
        }

        void Begin(GrenadeDefinition def, Vector3 origin, Vector3 velocity, GameObject thrower, int seed)
        {
            _def = def;
            _thrower = thrower;
            _seed = seed;
            _pos = origin;
            _vel = velocity;
            _age = _accumulator = _restTime = 0f;
            _resting = _done = false;
            _spinAxis = Random.onUnitSphere;
            transform.position = origin;
        }

        // ------------------------------------------------------------------ flight

        void Update()
        {
            if (_done) return;
            _accumulator += Time.deltaTime;
            while (_accumulator >= Step && !_done)
            {
                _accumulator -= Step;
                Tick(Step);
            }
            transform.position = _pos;
            if (!_resting) transform.Rotate(_spinAxis, 540f * Time.deltaTime, Space.World);
        }

        void Tick(float dt)
        {
            _age += dt;
            if (!_resting)
            {
                bool bounced = Simulate(ref _pos, ref _vel, dt, _def.bounciness, _thrower, out Vector3 normal);
                if (bounced)
                {
                    if (_vel.magnitude > 1.5f) FxLibrary.Bounce(_pos);
                    if (normal.y > 0.6f && _vel.magnitude < 1.2f)
                    {
                        _resting = true;
                        _vel = Vector3.zero;
                    }
                }
            }
            else _restTime += dt;

            bool goOff = CurrentType == GrenadeType.Decoy
                ? (_resting && _restTime > 0.25f) || _age >= _def.fuseTime
                : _age >= _def.fuseTime;
            if (goOff || _age > MaxLifetime) Detonate();
        }

        GrenadeType CurrentType => _def != null ? _def.type : type;

        /// <summary>One step of the ballistic simulation. Returns true when the grenade bounced on something.</summary>
        public static bool Simulate(ref Vector3 pos, ref Vector3 vel, float dt, float bounciness, GameObject ignore, out Vector3 normal)
        {
            normal = Vector3.up;
            vel += Physics.gravity * dt;
            vel *= 1f - 0.05f * dt; // a little air drag
            Vector3 move = vel * dt;
            float dist = move.magnitude;
            if (dist < 1e-5f) return false;

            if (FindHit(pos, move / dist, dist, ignore, out RaycastHit hit))
            {
                normal = hit.normal;
                pos += move / dist * Mathf.Max(0f, hit.distance - 0.005f);
                Vector3 reflected = Vector3.Reflect(vel, normal);
                // Lose energy, mostly on the normal axis, a bit of friction along the surface
                Vector3 n = Vector3.Project(reflected, normal) * bounciness;
                Vector3 t = Vector3.ProjectOnPlane(reflected, normal) * 0.7f;
                vel = n + t;
                return true;
            }
            pos += move;
            return false;
        }

        static bool FindHit(Vector3 origin, Vector3 dir, float dist, GameObject ignore, out RaycastHit best)
        {
            best = default;
            int count = Physics.SphereCastNonAlloc(origin, Radius, dir, Hits, dist, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                var h = Hits[i];
                if (h.collider == null) continue;
                if (ignore != null && h.transform.IsChildOf(ignore.transform)) continue;
                if (h.distance <= 0f && h.point == Vector3.zero) continue; // started inside: ignore
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    best = h;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>Points of the predicted path (aim preview), until the first impact.</summary>
        public static void Predict(Vector3 origin, Vector3 velocity, float bounciness, GameObject ignore, List<Vector3> points, float maxTime = 2.5f)
        {
            points.Clear();
            points.Add(origin);
            Vector3 pos = origin, vel = velocity;
            for (float t = 0f; t < maxTime; t += Step)
            {
                bool hit = Simulate(ref pos, ref vel, Step, bounciness, ignore, out _);
                if (points.Count < 200 && (Mathf.RoundToInt(t / Step) % 2 == 0 || hit)) points.Add(pos);
                if (hit) break;
            }
        }

        // ------------------------------------------------------------------ detonation

        void Detonate()
        {
            if (_done) return;
            _done = true;
            Vector3 p = _pos;
            switch (CurrentType)
            {
                case GrenadeType.Flash:
                    FxLibrary.FlashBurst(p + Vector3.up * 0.1f);
                    FlashBang.Apply(p, _def.radius, _def.duration);
                    NoiseSystem.Emit(p, 30f, false, null, false, NoiseKind.Generic);
                    break;
                case GrenadeType.Smoke:
                    FxLibrary.SmokeCloud(p, _def.duration);
                    SmokeZone.Add(p + Vector3.up * 1.2f, _def.radius, _def.duration);
                    break;
                case GrenadeType.Decoy:
                    DecoyProp.Spawn(p, _seed, _def.duration, _def.radius);
                    break;
            }
            SimplePool.Release(gameObject);
        }
    }
}
