using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>Very short line drawn for each shot (visual feedback only).</summary>
    public class ShotTracer : MonoBehaviour
    {
        LineRenderer _line;
        float _until;

        public static ShotTracer Create(Transform parent, Color start, Color end)
        {
            var shader = Shader.Find("Sprites/Default");
            if (shader == null) return null;
            var go = new GameObject("ShotTracer");
            go.transform.SetParent(parent, false);
            var tracer = go.AddComponent<ShotTracer>();
            var line = tracer._line = go.AddComponent<LineRenderer>();
            line.material = new Material(shader);
            line.startColor = start;
            line.endColor = end;
            line.startWidth = 0.04f;
            line.endWidth = 0.02f;
            line.positionCount = 2;
            line.useWorldSpace = true;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.enabled = false;
            return tracer;
        }

        public void Show(Vector3 from, Vector3 to, float duration = 0.06f)
        {
            _line.SetPosition(0, from);
            _line.SetPosition(1, to);
            _until = Time.time + duration;
            _line.enabled = true;
            PropHunt.Core.FxLibrary.Gunshot(gameObject);
        }

        void LateUpdate()
        {
            if (_line.enabled && Time.time >= _until) _line.enabled = false;
        }
    }
}
