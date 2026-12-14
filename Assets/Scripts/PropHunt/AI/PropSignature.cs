using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    public readonly struct PropSignature
    {
        const float SizeTolerance = 0.2f;

        public readonly int Hash;
        public readonly int Parts;
        public readonly Vector3 Size;
        public readonly float Radius;

        static readonly List<MeshFilter> Buffer = new List<MeshFilter>();

        PropSignature(int hash, int parts, Vector3 size, float radius)
        {
            Hash = hash;
            Parts = parts;
            Size = size;
            Radius = radius;
        }

        public bool IsValid => Parts > 0;

        public bool Similar(PropSignature other)
        {
            if (Parts == 0 || other.Parts == 0) return false;
            if (Hash != other.Hash || Parts != other.Parts) return false;
            return Mathf.Abs(Size.x - other.Size.x) <= SizeTolerance
                   && Mathf.Abs(Size.y - other.Size.y) <= SizeTolerance
                   && Mathf.Abs(Size.z - other.Size.z) <= SizeTolerance;
        }

        public static bool TryCompute(Transform root, out PropSignature signature)
        {
            signature = default;
            if (root == null) return false;

            root.GetComponentsInChildren(false, Buffer);
            int hash = 0;
            int parts = 0;
            bool hasBounds = false;
            Bounds bounds = default;

            foreach (var filter in Buffer)
            {
                var meshRenderer = filter.GetComponent<MeshRenderer>();
                if (meshRenderer == null || !meshRenderer.enabled || filter.sharedMesh == null) continue;

                int materialHash = 0;
                foreach (var material in meshRenderer.sharedMaterials)
                    if (material != null) materialHash += material.GetEntityId().GetHashCode();
                hash += filter.sharedMesh.GetEntityId().GetHashCode() * 31 + materialHash;
                parts++;

                Bounds mesh = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mesh.center + Vector3.Scale(mesh.extents,
                        new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f));
                    Vector3 local = root.InverseTransformPoint(filter.transform.TransformPoint(corner));
                    if (!hasBounds)
                    {
                        bounds = new Bounds(local, Vector3.zero);
                        hasBounds = true;
                    }
                    else bounds.Encapsulate(local);
                }
            }
            Buffer.Clear();

            if (parts == 0 || !hasBounds) return false;

            Vector3 scale = root.lossyScale;
            float sx = Mathf.Abs(bounds.size.x * scale.x);
            float sy = Mathf.Abs(bounds.size.y * scale.y);
            float sz = Mathf.Abs(bounds.size.z * scale.z);
            signature = new PropSignature(hash, parts, Sorted(sx, sy, sz), Mathf.Max(sx, sz) * 0.5f);
            return true;
        }

        static Vector3 Sorted(float a, float b, float c)
        {
            float low = Mathf.Min(a, Mathf.Min(b, c));
            float high = Mathf.Max(a, Mathf.Max(b, c));
            float mid = a + b + c - low - high;
            return new Vector3(low, mid, high);
        }
    }
}
