using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    public static class MapMemory
    {
        struct Entry
        {
            public Vector3 Center;
            public float Radius;
            public PropSignature Signature;
        }

        public const float MaxObjectSize = 2.5f;

        const float CellSize = 3f;
        const float MinObjectSize = 0.08f;

        static readonly List<Entry> Entries = new List<Entry>();
        static readonly Dictionary<long, List<int>> Grid = new Dictionary<long, List<int>>();
        static readonly Dictionary<Transform, bool> FitCache = new Dictionary<Transform, bool>();
        static readonly HashSet<Transform> Roots = new HashSet<Transform>();

        static float _maxRadius = 1f;

        public static int Count => Entries.Count;

        public static void Capture()
        {
            Entries.Clear();
            Grid.Clear();
            FitCache.Clear();
            Roots.Clear();
            _maxRadius = 1f;

            foreach (var meshRenderer in Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Exclude))
            {
                if (!meshRenderer.enabled) continue;
                var filter = meshRenderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (meshRenderer.GetComponentInParent<Hider>() != null) continue;
                if (meshRenderer.GetComponentInParent<NavMeshAgent>() != null) continue;
                if (meshRenderer.GetComponentInParent<CharacterController>() != null) continue;

                Transform root = ClimbRoot(meshRenderer.transform);
                if (root == null || !Roots.Add(root)) continue;
                if (!PropSignature.TryCompute(root, out PropSignature signature)) continue;
                if (!PropMorph.TryGetBounds(root, out Bounds bounds)) continue;

                var entry = new Entry
                {
                    Center = bounds.center,
                    Radius = Mathf.Max(bounds.extents.x, bounds.extents.z),
                    Signature = signature
                };
                _maxRadius = Mathf.Max(_maxRadius, entry.Radius);

                int index = Entries.Count;
                Entries.Add(entry);
                long key = Key(Mathf.FloorToInt(entry.Center.x / CellSize), Mathf.FloorToInt(entry.Center.z / CellSize));
                if (!Grid.TryGetValue(key, out List<int> list))
                {
                    list = new List<int>();
                    Grid[key] = list;
                }
                list.Add(index);
            }

            FitCache.Clear();
            Roots.Clear();
        }

        public static bool Knows(PropSignature signature, Vector3 center)
        {
            if (Entries.Count == 0) return true;

            Range(center, 1.5f, out int minX, out int maxX, out int minZ, out int maxZ);
            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    if (!Grid.TryGetValue(Key(x, z), out List<int> list)) continue;
                    foreach (int index in list)
                    {
                        Entry e = Entries[index];
                        if (!e.Signature.Similar(signature)) continue;
                        float dx = e.Center.x - center.x;
                        float dz = e.Center.z - center.z;
                        float limit = Mathf.Max(0.55f, e.Radius * 0.7f);
                        if (dx * dx + dz * dz <= limit * limit) return true;
                    }
                }
            }
            return false;
        }

        public static int CountSimilar(PropSignature signature, Vector3 center, float radius, float excludeWithin)
        {
            if (Entries.Count == 0) return 0;

            int count = 0;
            Range(center, radius, out int minX, out int maxX, out int minZ, out int maxZ);
            for (int x = minX; x <= maxX; x++)
            {
                for (int z = minZ; z <= maxZ; z++)
                {
                    if (!Grid.TryGetValue(Key(x, z), out List<int> list)) continue;
                    foreach (int index in list)
                    {
                        Entry e = Entries[index];
                        if (!e.Signature.Similar(signature)) continue;
                        float dx = e.Center.x - center.x;
                        float dz = e.Center.z - center.z;
                        float distance = Mathf.Sqrt(dx * dx + dz * dz);
                        if (distance <= radius && distance > excludeWithin) count++;
                    }
                }
            }
            return count;
        }

        static void Range(Vector3 center, float radius, out int minX, out int maxX, out int minZ, out int maxZ)
        {
            float r = radius + _maxRadius;
            minX = Mathf.FloorToInt((center.x - r) / CellSize);
            maxX = Mathf.FloorToInt((center.x + r) / CellSize);
            minZ = Mathf.FloorToInt((center.z - r) / CellSize);
            maxZ = Mathf.FloorToInt((center.z + r) / CellSize);
        }

        static long Key(int x, int z) => ((long)x << 32) | (uint)z;

        static Transform ClimbRoot(Transform start)
        {
            if (!Fits(start)) return null;
            Transform current = start;
            while (current.parent != null && Fits(current.parent)) current = current.parent;
            return current;
        }

        static bool Fits(Transform t)
        {
            if (FitCache.TryGetValue(t, out bool cached)) return cached;
            bool result = ComputeFits(t);
            FitCache[t] = result;
            return result;
        }

        static bool ComputeFits(Transform t)
        {
            if (t.GetComponentInChildren<Hider>(true) != null) return false;
            if (t.GetComponentInChildren<HunterBot>(true) != null) return false;
            if (t.GetComponentInChildren<CharacterController>(true) != null) return false;
            if (!PropMorph.TryGetBounds(t, out Bounds bounds)) return false;
            float size = Mathf.Max(bounds.size.x, Mathf.Max(bounds.size.y, bounds.size.z));
            return size <= MaxObjectSize && size >= MinObjectSize;
        }
    }
}
