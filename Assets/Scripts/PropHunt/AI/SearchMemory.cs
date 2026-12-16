using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    public static class SearchMemory
    {
        public const float CellSize = 4f;

        const float Never = -1000000f;

        public static float Memory = 70f;

        static float[] _seenAt;
        static bool[] _walkable;
        static Vector3[] _positions;
        static int[] _claimOwner;
        static float[] _claimUntil;
        static int _width;
        static int _height;
        static Vector3 _origin;
        static float _beginRealtime = float.NegativeInfinity;

        public static bool Ready => _seenAt != null;
        public static int Width => _width;
        public static int Height => _height;
        public static Vector3 Origin => _origin;
        public static float WorldSize => _width * CellSize;

        public static void BeginRound(Vector3 center, float radius)
        {
            if (Ready && Time.realtimeSinceStartup - _beginRealtime < 0.25f) return;
            _beginRealtime = Time.realtimeSinceStartup;
            MapMemory.Capture();

            int cells = Mathf.Clamp(Mathf.CeilToInt(radius * 2f / CellSize), 4, 40);
            _width = cells;
            _height = cells;
            _origin = new Vector3(center.x - cells * CellSize * 0.5f, center.y, center.z - cells * CellSize * 0.5f);

            int count = cells * cells;
            _seenAt = new float[count];
            _walkable = new bool[count];
            _positions = new Vector3[count];
            _claimOwner = new int[count];
            _claimUntil = new float[count];

            for (int y = 0; y < cells; y++)
            {
                for (int x = 0; x < cells; x++)
                {
                    int i = y * cells + x;
                    _seenAt[i] = Never;
                    Vector3 c = CellCenter(x, y);
                    _positions[i] = c;
                    if (!NavMesh.SamplePosition(c, out NavMeshHit hit, 6f, NavMesh.AllAreas)) continue;
                    float dx = hit.position.x - c.x;
                    float dz = hit.position.z - c.z;
                    if (Mathf.Sqrt(dx * dx + dz * dz) > CellSize * 0.8f) continue;
                    _walkable[i] = true;
                    _positions[i] = hit.position;
                }
            }
        }

        public static void Clear()
        {
            _seenAt = null;
            _walkable = null;
            _positions = null;
            _claimOwner = null;
            _claimUntil = null;
            _width = 0;
            _height = 0;
        }

        public static Vector3 CellCenter(int x, int y)
        {
            return new Vector3(_origin.x + (x + 0.5f) * CellSize, _origin.y, _origin.z + (y + 0.5f) * CellSize);
        }

        public static bool CellWalkable(int x, int y) => Ready && _walkable[y * _width + x];

        public static float CellFreshness(int x, int y) => Ready ? FreshnessAt(y * _width + x) : 0f;

        public static bool TryGetIndex(Vector3 p, out int index)
        {
            index = -1;
            if (!Ready) return false;
            int x = Mathf.FloorToInt((p.x - _origin.x) / CellSize);
            int y = Mathf.FloorToInt((p.z - _origin.z) / CellSize);
            if (x < 0 || y < 0 || x >= _width || y >= _height) return false;
            index = y * _width + x;
            return true;
        }

        public static float Freshness(Vector3 p) => TryGetIndex(p, out int i) ? FreshnessAt(i) : 0f;

        public static float Staleness(Vector3 p) => 1f - Freshness(p);

        public static float VisitedFraction()
        {
            if (!Ready) return 0f;
            int walkable = 0;
            int visited = 0;
            for (int i = 0; i < _seenAt.Length; i++)
            {
                if (!_walkable[i]) continue;
                walkable++;
                if (_seenAt[i] > Never + 1f) visited++;
            }
            return walkable == 0 ? 0f : visited / (float)walkable;
        }

        public static void MarkView(Vector3 eye, Vector3 forward, float range, float halfAngle)
        {
            if (!Ready) return;

            Vector3 flatForward = new Vector3(forward.x, 0f, forward.z);
            if (flatForward.sqrMagnitude < 0.0001f) flatForward = Vector3.forward;
            flatForward.Normalize();

            int minX = Mathf.Max(0, Mathf.FloorToInt((eye.x - range - _origin.x) / CellSize));
            int maxX = Mathf.Min(_width - 1, Mathf.FloorToInt((eye.x + range - _origin.x) / CellSize));
            int minY = Mathf.Max(0, Mathf.FloorToInt((eye.z - range - _origin.z) / CellSize));
            int maxY = Mathf.Min(_height - 1, Mathf.FloorToInt((eye.z + range - _origin.z) / CellSize));

            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    int i = y * _width + x;
                    if (!_walkable[i]) continue;

                    Vector3 target = _positions[i];
                    Vector3 flat = new Vector3(target.x - eye.x, 0f, target.z - eye.z);
                    float distance = flat.magnitude;
                    if (distance > range) continue;

                    if (distance > CellSize * 0.9f)
                    {
                        if (Vector3.Angle(flatForward, flat) > halfAngle) continue;
                        if (Physics.Linecast(eye, target + Vector3.up, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore)
                            && (hit.point - target).sqrMagnitude > 4f) continue;
                    }
                    _seenAt[i] = Time.time;
                }
            }
        }

        public static bool TryPickFrontier(int owner, Vector3 from, float claimSeconds, out Vector3 point)
        {
            point = default;
            if (!Ready) return false;

            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < _seenAt.Length; i++)
            {
                if (!_walkable[i]) continue;
                if (_claimUntil[i] > Time.time && _claimOwner[i] != owner) continue;

                float stale = 1f - FreshnessAt(i);
                if (stale < 0.25f) continue;

                Vector3 p = _positions[i];
                float dx = p.x - from.x;
                float dz = p.z - from.z;
                float distance = Mathf.Sqrt(dx * dx + dz * dz);
                if (distance < CellSize) continue;

                float score = stale * 10f - distance * 0.12f + Random.value * 1.5f;
                if (score <= bestScore) continue;
                bestScore = score;
                best = i;
            }
            if (best < 0) return false;

            for (int i = 0; i < _claimOwner.Length; i++)
                if (_claimOwner[i] == owner) _claimUntil[i] = 0f;

            _claimOwner[best] = owner;
            _claimUntil[best] = Time.time + claimSeconds;
            Vector2 jitter = Random.insideUnitCircle * CellSize * 0.35f;
            point = _positions[best] + new Vector3(jitter.x, 0f, jitter.y);
            return true;
        }

        public static bool TryPickStaleNear(Vector3 center, float radius, Vector3 from, out Vector3 point)
        {
            point = default;
            if (!Ready) return false;

            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < _seenAt.Length; i++)
            {
                if (!_walkable[i]) continue;
                Vector3 p = _positions[i];
                float dx = p.x - center.x;
                float dz = p.z - center.z;
                if (dx * dx + dz * dz > radius * radius) continue;

                float stale = 1f - FreshnessAt(i);
                float fx = p.x - from.x;
                float fz = p.z - from.z;
                float score = stale * 6f - Mathf.Sqrt(fx * fx + fz * fz) * 0.15f + Random.value;
                if (score <= bestScore) continue;
                bestScore = score;
                best = i;
            }
            if (best < 0) return false;

            Vector2 jitter = Random.insideUnitCircle * CellSize * 0.3f;
            point = _positions[best] + new Vector3(jitter.x, 0f, jitter.y);
            return true;
        }

        static float FreshnessAt(int i)
        {
            float t = _seenAt[i];
            if (t <= Never + 1f) return 0f;
            return 1f - Mathf.Clamp01((Time.time - t) / Mathf.Max(1f, Memory));
        }
    }
}
