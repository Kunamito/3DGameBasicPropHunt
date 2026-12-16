using System;
using PropHunt.Core;
using PropHunt.Player;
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
        public bool manualMode;
        [Tooltip("Minimum time between two prop changes (ChangeProp)")]
        public float changeCooldown = 0.5f;

        [Header("References")]
        [Tooltip("Root of the normal visuals, hidden while disguised (defaults to the whole object)")]
        public Transform humanVisual;
        [Tooltip("Body collider disabled while disguised so only the prop hitbox remains (ignored for a CharacterController)")]
        public Collider bodyCollider;

        public bool IsDisguised => _disguise != null;
        public PropEntry CurrentProp { get; private set; }
        public string MorphPath { get; private set; }
        public Transform VisualTransform => _disguise != null ? _disguise.transform : null;
        public float Speed { get; private set; }
        public float LastMoveTime { get; private set; } = float.NegativeInfinity;
        public bool RecentlyMoved(float window) => Time.time - LastMoveTime < window;
        /// <summary>0..1 progress towards the transformation (1 while disguised).</summary>
        public float IdleProgress => IsDisguised ? 1f : Mathf.Clamp01(_stillTimer / Mathf.Max(0.01f, idleDelay));
        /// <summary>Time.time of the last ChangeProp (lets an AI hunter notice a prop changing in front of it).</summary>
        public float LastChangeTime { get; private set; } = float.NegativeInfinity;
        public bool CanChangeProp => IsDisguised && Time.time >= LastChangeTime + changeCooldown;

        [Tooltip("Small smoke puff each time the hider changes object (skill 35)")]
        public bool morphPuff = true;
        /// <summary>Set while showing the state of a player that was already disguised (late join): no puff.</summary>
        public bool SuppressFx { get; set; }

        public event Action<PropEntry> Disguised;
        public event Action Revealed;

        Renderer[] _humanRenderers;
        GameObject _disguise;
        PlayerController _pc;
        bool _bodyOverridden;
        PropEntry _lastProp;
        Vector3 _lastPos;
        Vector3 _speedPos;
        float _stillTimer;

        void Awake()
        {
            Transform root = humanVisual != null ? humanVisual : transform;
            _humanRenderers = root.GetComponentsInChildren<Renderer>(true);
            _lastPos = transform.position;
            _pc = GetComponent<PlayerController>();
        }

        void OnDisable() => Reveal();

        void Update()
        {
            float frameDt = Time.deltaTime;
            if (frameDt > 0f)
            {
                Speed = (transform.position - _speedPos).magnitude / frameDt;
                _speedPos = transform.position;
                if (Speed > moveThreshold) LastMoveTime = Time.time;
            }
            if (externallyDriven) return;
            if (manualMode)
            {
                if (IsDisguised && !allowDisguise) Reveal();
                return;
            }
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
            ReleaseBody();
            _disguise = BuildVisual(entry.prefab);
            _lastProp = CurrentProp = entry;
            MorphPath = null;

            SetHumanVisible(false);
            if (bodyCollider != null && bodyCollider is not CharacterController) bodyCollider.enabled = false;
            PlayPuff();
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
            MorphPath = null;
            ReleaseBody();

            SetHumanVisible(true);
            if (bodyCollider != null) bodyCollider.enabled = true;
            Revealed?.Invoke();
        }

        public bool DisguiseAsScene(Transform source, string path)
        {
            if (source == null) return false;
            var visual = BuildSceneVisual(source, out Bounds worldBounds);
            if (visual == null) return false;

            if (_disguise != null) Destroy(_disguise);
            _disguise = visual;
            CurrentProp = new PropEntry { displayName = PropMorph.CleanName(source.name) };
            MorphPath = path;
            LastChangeTime = Time.time;

            SetHumanVisible(false);
            if (bodyCollider != null && bodyCollider is not CharacterController) bodyCollider.enabled = false;
            FitBody(worldBounds);
            PlayPuff();
            Disguised?.Invoke(CurrentProp);
            return true;
        }

        // Skill 35: puff of smoke hiding the transformation. On remote machines this runs when the replicated
        // prop of the player changes (NetworkPlayer._morph), so everybody sees it (skill 47).
        void PlayPuff()
        {
            if (!morphPuff || SuppressFx || _disguise == null) return;
            float size = 1f;
            if (TryGetLocalBounds(_disguise.transform, out Bounds b))
                size = Mathf.Clamp(Vector3.Scale(b.size, _disguise.transform.lossyScale).magnitude * 0.6f, 0.6f, 2.2f);
            FxLibrary.MorphPuff(transform.position, size);
        }

        void FitBody(Bounds worldBounds)
        {
            ReleaseBody();
            if (_pc == null || externallyDriven) return;
            float radius = 0.5f * Mathf.Sqrt(Mathf.Max(0.0001f, worldBounds.size.x * worldBounds.size.z));
            _pc.SetBodyOverride(worldBounds.size.y, radius);
            _bodyOverridden = true;
        }

        void ReleaseBody()
        {
            if (!_bodyOverridden) return;
            _bodyOverridden = false;
            if (_pc != null) _pc.ClearBodyOverride();
        }

        GameObject BuildSceneVisual(Transform src, out Bounds worldBounds)
        {
            worldBounds = default;
            Vector3 sourceScale = src.lossyScale;
            Vector3 parentScale = transform.lossyScale;

            var go = new GameObject("Disguise (" + src.name + ")");
            var root = go.transform;
            root.SetParent(transform, false);
            root.localScale = Div(sourceScale, parentScale);
            root.localRotation = Quaternion.Inverse(Quaternion.Euler(0f, src.eulerAngles.y, 0f)) * src.rotation;
            root.localPosition = Vector3.zero;

            int count = 0;
            foreach (var filter in src.GetComponentsInChildren<MeshFilter>(false))
            {
                var renderer = filter.GetComponent<MeshRenderer>();
                if (renderer == null || !renderer.enabled || filter.sharedMesh == null) continue;

                // Static batching merges the meshes of all "Batching Static" objects into one big mesh baked in
                // world space: sharedMesh then returns that combined mesh, not the prop's own one. Copying it
                // gives an empty root and unrelated geometry floating around the player.
                if (renderer.isPartOfStaticBatch)
                {
                    Debug.LogWarning("[PropHunt] '" + src.name + "' is static-batched, its mesh can't be copied. " +
                                     "Untick 'Batching Static' on its prefab (menu PropHunt > Disable Batching Static On Prop Prefabs).", src);
                    Destroy(go);
                    return null;
                }

                var part = new GameObject(filter.name);
                var pt = part.transform;
                pt.SetParent(root, false);
                pt.localPosition = src.InverseTransformPoint(filter.transform.position);
                pt.localRotation = Quaternion.Inverse(src.rotation) * filter.transform.rotation;
                pt.localScale = Div(filter.transform.lossyScale, sourceScale);

                part.AddComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var copy = part.AddComponent<MeshRenderer>();
                copy.sharedMaterials = renderer.sharedMaterials;
                copy.shadowCastingMode = renderer.shadowCastingMode;
                copy.receiveShadows = renderer.receiveShadows;
                count++;
            }

            if (count == 0 || !TryGetLocalBounds(root, out Bounds b))
            {
                Destroy(go);
                return null;
            }

            float minY = float.MaxValue, maxY = float.MinValue;
            float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = b.center + Vector3.Scale(b.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 w = root.TransformPoint(corner);
                minX = Mathf.Min(minX, w.x); maxX = Mathf.Max(maxX, w.x);
                minY = Mathf.Min(minY, w.y); maxY = Mathf.Max(maxY, w.y);
                minZ = Mathf.Min(minZ, w.z); maxZ = Mathf.Max(maxZ, w.z);
            }

            Vector3 pivot = transform.position;
            root.position += new Vector3(pivot.x - (minX + maxX) * 0.5f, pivot.y - minY, pivot.z - (minZ + maxZ) * 0.5f);

            var box = go.AddComponent<BoxCollider>();
            box.center = b.center;
            box.size = b.size;
            box.isTrigger = GetComponent<CharacterController>() != null;

            worldBounds = new Bounds(
                new Vector3((minX + maxX) * 0.5f, (minY + maxY) * 0.5f, (minZ + maxZ) * 0.5f),
                new Vector3(maxX - minX, maxY - minY, maxZ - minZ));
            return go;
        }

        static Vector3 Div(Vector3 a, Vector3 b) => new Vector3(Safe(a.x, b.x), Safe(a.y, b.y), Safe(a.z, b.z));

        static float Safe(float a, float b) => Mathf.Abs(b) < 0.0001f ? a : a / b;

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

        public static bool TryGetLocalBounds(Transform root, out Bounds bounds)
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
