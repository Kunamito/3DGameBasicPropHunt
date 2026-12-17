using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace PropHunt.Core
{
    /// <summary>
    /// Draws a pulsing outline around one object (skill 39). Uses the Shader Graph
    /// Resources/PropHunt/Shaders/SG_Outline ("inverted hull": the mesh is drawn again, pushed out along its
    /// normals and showing only its back faces, so only a rim stays visible around the object).
    /// </summary>
    public class OutlineHighlighter
    {
        static readonly int ColorId = Shader.PropertyToID("_OutlineColor");
        static readonly int WidthId = Shader.PropertyToID("_OutlineWidth");
        static Material _material;
        static bool _loaded;

        public Color color = new Color(1f, 0.85f, 0.2f, 1f);
        public float width = 0.025f;     // world units
        public float pulse = 0.35f;      // width variation
        public float pulseSpeed = 5f;

        readonly List<(MeshRenderer renderer, float scale)> _outlines = new List<(MeshRenderer, float)>();
        MaterialPropertyBlock _block; // created on first use: Unity refuses it inside a MonoBehaviour constructor
        Transform _target;

        public Transform Target => _target;

        static Material OutlineMaterial
        {
            get
            {
                if (_loaded) return _material;
                _loaded = true;
                _material = Resources.Load<Material>("PropHunt/Shaders/M_Outline");
                if (_material == null)
                {
                    var shader = Resources.Load<Shader>("PropHunt/Shaders/SG_Outline");
                    if (shader != null) _material = new Material(shader) { name = "M_Outline (runtime)" };
                }
                return _material;
            }
        }

        /// <summary>Call every frame with the object to outline (null = none).</summary>
        public void Update(Transform target)
        {
            if (target != _target) Show(target);
            if (_target == null || _outlines.Count == 0) return;

            _block ??= new MaterialPropertyBlock();
            float w = width * (1f + pulse * Mathf.Sin(Time.time * pulseSpeed));
            foreach (var (renderer, scale) in _outlines)
            {
                if (renderer == null) continue;
                _block.SetColor(ColorId, color);
                _block.SetFloat(WidthId, w / Mathf.Max(0.0001f, scale)); // object space -> constant world thickness
                renderer.SetPropertyBlock(_block);
            }
        }

        public void Clear() => Show(null);

        void Show(Transform target)
        {
            foreach (var (renderer, _) in _outlines)
                if (renderer != null)
                {
                    renderer.gameObject.SetActive(false); // gone right away for anything reading the object this frame
                    Object.Destroy(renderer.gameObject);
                }
            _outlines.Clear();
            _target = target;

            var material = OutlineMaterial;
            if (target == null || material == null) return;

            foreach (var source in target.GetComponentsInChildren<MeshRenderer>(false))
            {
                if (!source.enabled || source.name == "Outline") continue;
                var filter = source.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;

                var go = new GameObject("Outline");
                go.transform.SetParent(source.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var mr = go.AddComponent<MeshRenderer>();
                var mats = new Material[Mathf.Max(1, filter.sharedMesh.subMeshCount)];
                for (int i = 0; i < mats.Length; i++) mats[i] = material;
                mr.sharedMaterials = mats;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.lightProbeUsage = LightProbeUsage.Off;

                Vector3 s = source.transform.lossyScale;
                float scale = (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
                _outlines.Add((mr, scale));
            }
        }
    }
}
