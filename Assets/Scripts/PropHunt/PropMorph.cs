using System.Collections.Generic;
using PropHunt.Input;
using PropHunt.Ui;
using UnityEngine;

namespace PropHunt.Hunt
{
    [DisallowMultipleComponent]
    public class PropMorph : MonoBehaviour
    {
        public float range = 12f;
        public float maxSize = 2.5f;
        public float minSize = 0.08f;
        public float cooldown = 0.4f;
        public PlayerInputReader input;
        public Transform cameraTransform;

        public Transform Target { get; private set; }
        public string TargetName => Target != null ? CleanName(Target.name) : null;
        public bool Allowed => _hider != null && _hider.IsAlive && _disguise != null && _disguise.isActiveAndEnabled &&
                               _disguise.allowDisguise && !_disguise.externallyDriven;

        static readonly List<MeshRenderer> RendererBuffer = new List<MeshRenderer>();

        PropDisguise _disguise;
        Hider _hider;
        float _next;
        float _scanAt;

        void Awake()
        {
            if (input == null) input = GetComponent<PlayerInputReader>();
            _disguise = GetComponent<PropDisguise>();
            _hider = GetComponent<Hider>();
            if (_disguise != null) _disguise.manualMode = true;
        }

        void OnEnable()
        {
            if (input != null) input.ChangePropPressed += Morph;
        }

        void OnDisable()
        {
            if (input != null) input.ChangePropPressed -= Morph;
            Target = null;
        }

        void Update()
        {
            if (!Allowed)
            {
                Target = null;
                return;
            }
            if (Time.time < _scanAt) return;
            _scanAt = Time.time + 0.08f;
            Target = FindTarget();
        }

        void Morph()
        {
            if (!Allowed || Time.time < _next) return;
            if (Target == null)
            {
                PlayerDebugHUD.ShowMessage("Vise un objet pour te transformer", 1.5f);
                return;
            }

            string path = MorphPaths.GetPath(Target);
            if (path == null) return;
            if (!_disguise.DisguiseAsScene(Target, path)) return;
            _next = Time.time + cooldown;
            PlayerDebugHUD.ShowMessage("Tu es maintenant : " + CleanName(Target.name), 1.5f);
        }

        Transform FindTarget()
        {
            if (cameraTransform == null && Camera.main != null) cameraTransform = Camera.main.transform;
            if (cameraTransform == null) return null;

            var hits = Physics.RaycastAll(cameraTransform.position, cameraTransform.forward, range, ~0, QueryTriggerInteraction.Ignore);
            System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
            foreach (var h in hits)
            {
                if (h.transform.IsChildOf(transform)) continue;
                return Resolve(h.collider);
            }
            return null;
        }

        Transform Resolve(Collider collider)
        {
            Transform current = collider.attachedRigidbody != null ? collider.attachedRigidbody.transform : collider.transform;
            while (current.parent != null && Fits(current.parent) && !Forbidden(current.parent)) current = current.parent;
            return Fits(current) && !Forbidden(current) ? current : null;
        }

        bool Fits(Transform t)
        {
            if (!TryGetBounds(t, out Bounds b)) return false;
            float size = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            return size <= maxSize && size >= minSize;
        }

        static bool Forbidden(Transform t) =>
            t.GetComponentInChildren<Hider>(true) != null ||
            t.GetComponentInChildren<HunterBot>(true) != null ||
            t.GetComponentInChildren<UnityEngine.CharacterController>(true) != null;

        public static bool TryGetBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool has = false;
            root.GetComponentsInChildren(false, RendererBuffer);
            foreach (var r in RendererBuffer)
            {
                if (!r.enabled) continue;
                var filter = r.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;
                if (!has) { bounds = r.bounds; has = true; }
                else bounds.Encapsulate(r.bounds);
            }
            RendererBuffer.Clear();
            return has;
        }

        public static string CleanName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "objet";
            int paren = name.IndexOf(" (", System.StringComparison.Ordinal);
            if (paren > 0) name = name.Substring(0, paren);
            return name.Replace("_", " ").Trim();
        }
    }
}
