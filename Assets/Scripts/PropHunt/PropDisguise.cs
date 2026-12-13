using System;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Turns its owner into a random prop of a <see cref="PropCatalog"/> after it has stood still
    /// for <see cref="idleDelay"/> seconds, and back into its normal look as soon as it moves.
    /// Works on any character: AI bots (NavMeshAgent) or the player (CharacterController).
    /// </summary>
    [DisallowMultipleComponent]
    public class PropDisguise : MonoBehaviour
    {
        [Header("Props")]
        public PropCatalog catalog;
        [Tooltip("Pick a new random prop each time the hider stops (otherwise keep the same one for the round)")]
        public bool newPropEachTime = true;

        [Header("Idle detection")]
        [Tooltip("Seconds without moving before turning into a prop")]
        public float idleDelay = 1.2f;
        [Tooltip("Speed (m/s) above which the hider is considered as moving")]
        public float moveThreshold = 0.15f;
        [Tooltip("Turned off by the game manager when disguising is not allowed")]
        public bool allowDisguise = true;
        public bool externallyDriven;
        [Tooltip("Minimum time between two prop changes (ChangeProp)")]
        public float changeCooldown = 0.5f;

        [Header("References")]
        [Tooltip("Root of the normal visuals, hidden while disguised (defaults to the whole object)")]
        public Transform humanVisual;
        [Tooltip("Body collider disabled while disguised so only the prop hitbox remains (ignored for a CharacterController)")]
        public Collider bodyCollider;

        public bool IsDisguised => _disguise != null;
        public PropEntry CurrentProp { get; private set; }
        /// <summary>0..1 progress towards the transformation (1 while disguised).</summary>
        public float IdleProgress => IsDisguised ? 1f : Mathf.Clamp01(_stillTimer / Mathf.Max(0.01f, idleDelay));
        /// <summary>Time.time of the last ChangeProp (lets an AI hunter notice a prop changing in front of it).</summary>
        public float LastChangeTime { get; private set; } = float.NegativeInfinity;
        public bool CanChangeProp => IsDisguised && Time.time >= LastChangeTime + changeCooldown;

        public event Action<PropEntry> Disguised;
        public event Action Revealed;

        Renderer[] _humanRenderers;
        GameObject _disguise;
        PropEntry _lastProp;
        Vector3 _lastPos;
        float _stillTimer;

        void Awake()
        {
            Transform root = humanVisual != null ? humanVisual : transform;
            _humanRenderers = root.GetComponentsInChildren<Renderer>(true);
            _lastPos = transform.position;
        }

        void OnDisable() => Reveal();

        void Update()
        {
            if (externallyDriven) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            float speed = (transform.position - _lastPos).magnitude / dt;
            _lastPos = transform.position;

            if (speed > moveThreshold || !allowDisguise)
            {
                _stillTimer = 0f;
                if (IsDisguised) Reveal();
                return;
            }

            _stillTimer += dt;
            if (!IsDisguised && _stillTimer >= idleDelay) Disguise();
        }

        /// <summary>Back to the initial state (used when a round restarts).</summary>
        public void ResetState()
        {
            Reveal();
            _stillTimer = 0f;
            _lastProp = null;
            _lastPos = transform.position;
            LastChangeTime = float.NegativeInfinity;
        }

        /// <summary>Turns into <paramref name="entry"/>, or a random prop of the catalog when null.</summary>
        public void Disguise(PropEntry entry = null)
        {
            if (entry == null && catalog != null)
                entry = newPropEachTime || _lastProp == null ? catalog.GetRandom(_lastProp) : _lastProp;
            if (entry == null || entry.prefab == null) return;

            if (_disguise != null) Destroy(_disguise);
            _disguise = BuildVisual(entry.prefab);
            _lastProp = CurrentProp = entry;

            SetHumanVisible(false);
            if (bodyCollider != null && bodyCollider is not CharacterController) bodyCollider.enabled = false;
            Disguised?.Invoke(entry);
        }

        /// <summary>
        /// While already disguised: turns into another random prop of the catalog (never the current one).
        /// Returns false when not disguised, on cooldown or when the catalog has a single prop.
        /// </summary>
        public bool ChangeProp()
        {
            if (!CanChangeProp || catalog == null) return false;
            var next = catalog.GetRandom(CurrentProp);
            if (next == null || next == CurrentProp) return false;
            Disguise(next);
            LastChangeTime = Time.time;
            return true;
        }

        public void Reveal()
        {
            if (_disguise == null) return;
            Destroy(_disguise);
            _disguise = null;
            CurrentProp = null;

            SetHumanVisible(true);
            if (bodyCollider != null) bodyCollider.enabled = true;
            Revealed?.Invoke();
        }

        void SetHumanVisible(bool visible)
        {
            if (_humanRenderers == null) return;
            foreach (var r in _humanRenderers)
                if (r != null) r.enabled = visible;
        }

        /// <summary>Copies the look of the prefab (renderers only) and adds a hitbox matching its size.</summary>
        GameObject BuildVisual(GameObject prefab)
        {
            var go = Instantiate(prefab, transform.position, transform.rotation, transform);
            go.name = "Disguise (" + prefab.name + ")";

            // Keep only the look: no physics, no gameplay scripts
            foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
            foreach (var c in go.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
            foreach (var mb in go.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);

            // Put the base of the prop on our pivot (the feet) and add a hitbox for the hunter
            if (TryGetLocalBounds(go.transform, out Bounds b))
            {
                go.transform.localPosition = Vector3.up * (-b.min.y * go.transform.localScale.y);
                var box = go.AddComponent<BoxCollider>();
                box.center = b.center;
                box.size = b.size;
                // A CharacterController must not collide with its own hitbox: use a trigger (the hunter's ray still hits it)
                box.isTrigger = GetComponent<CharacterController>() != null;
            }
            return go;
        }

        static bool TryGetLocalBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            bool has = false;
            foreach (var mf in root.GetComponentsInChildren<MeshFilter>())
            {
                if (mf.sharedMesh == null) continue;
                Bounds mb = mf.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = mb.center + Vector3.Scale(mb.extents,
                        new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = root.InverseTransformPoint(mf.transform.TransformPoint(corner));
                    if (!has) { bounds = new Bounds(p, Vector3.zero); has = true; }
                    else bounds.Encapsulate(p);
                }
            }
            return has;
        }
    }
}
