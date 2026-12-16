using System.Collections.Generic;
using PropHunt.Hunt;
using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.World
{
    /// <summary>
    /// Skill 24 - Render Texture: a TV that, every <see cref="interval"/> seconds, shows for
    /// <see cref="liveDuration"/> seconds what a randomly drawn player (or bot) sees.
    /// A second camera renders into a RenderTexture displayed on the screen material.
    /// Online, the draw uses the shared server clock, so every player sees the same feed, and the
    /// view direction of remote players comes from their replicated aim (NetworkPlayer.AimRotation).
    /// </summary>
    public class SecurityTv : MonoBehaviour
    {
        [Header("Feed")]
        public float interval = 10f;
        public float liveDuration = 4f;
        public Vector2Int resolution = new Vector2Int(384, 216);
        public float fieldOfView = 70f;
        public float farClip = 90f;

        [Header("References (built automatically when empty)")]
        public Renderer screen;
        public TextMesh label;

        static readonly int BaseMapId = Shader.PropertyToID("_BaseMap");
        static readonly int MainTexId = Shader.PropertyToID("_MainTex");
        static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        Camera _cam;
        RenderTexture _rt;
        Material _screenMat;
        Texture2D _noise;
        Color32[] _noisePixels;
        float _nextNoise;
        bool _live;
        readonly List<Viewer> _viewers = new();

        struct Viewer
        {
            public string Name;
            public Transform Body;
            public NetworkPlayer Net;
            public bool IsLocal;
        }

        public bool IsLive => _live;
        public string CurrentName { get; private set; }

        // ------------------------------------------------------------------ setup

        void Awake()
        {
            if (screen == null) BuildVisuals(gameObject, null, null, out screen, out label);

            _rt = new RenderTexture(resolution.x, resolution.y, 16) { name = "SecurityTV_RT" };
            _rt.Create();

            var camGo = new GameObject("SecurityTV Camera");
            _cam = camGo.AddComponent<Camera>();
            _cam.targetTexture = _rt;
            _cam.fieldOfView = fieldOfView;
            _cam.nearClipPlane = 0.2f;
            _cam.farClipPlane = farClip;
            _cam.enabled = false;

            _noise = new Texture2D(96, 54, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, name = "TV_Static" };
            _noisePixels = new Color32[96 * 54];

            _screenMat = screen.material; // instance
            _screenMat.SetColor(EmissionColorId, Color.white);
            _screenMat.EnableKeyword("_EMISSION");
            _screenMat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            ShowTexture(_noise);
        }

        void OnDestroy()
        {
            if (_cam != null) Destroy(_cam.gameObject);
            if (_rt != null) _rt.Release();
            if (_noise != null) Destroy(_noise);
            if (_screenMat != null) Destroy(_screenMat);
        }

        // ------------------------------------------------------------------ feed

        void LateUpdate()
        {
            double now = Clock();
            long cycle = (long)System.Math.Floor(now / interval);
            double inCycle = now - cycle * interval;

            GatherViewers();
            bool wantLive = inCycle < liveDuration && _viewers.Count > 0;

            if (wantLive)
            {
                var v = _viewers[Pick(cycle, _viewers.Count)];
                if (!_live) ShowTexture(_rt);
                _live = true;
                CurrentName = v.Name;
                PlaceCamera(v);
                _cam.enabled = true;
                SetLabel($"<color=#ff4040>REC</color>  LIVE: {v.Name}");
            }
            else
            {
                if (_live) ShowTexture(_noise);
                _live = false;
                CurrentName = null;
                _cam.enabled = false;
                UpdateNoise();
                float next = (float)(interval - inCycle);
                SetLabel(_viewers.Count > 0 ? $"NO SIGNAL  -  next feed in {Mathf.CeilToInt(next)} s" : "NO SIGNAL");
            }
        }

        static double Clock()
        {
            var nm = NetworkManager.Singleton;
            var game = PropHuntGameManager.Instance;
            if (nm != null && nm.IsListening && game != null && game.OnlineSession) return nm.ServerTime.Time;
            return Time.time;
        }

        /// <summary>Same "random" choice on every machine for a given cycle.</summary>
        static int Pick(long cycle, int count)
        {
            unchecked
            {
                uint h = (uint)cycle * 2654435761u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return (int)(h % (uint)count);
            }
        }

        void GatherViewers()
        {
            _viewers.Clear();
            var game = PropHuntGameManager.Instance;

            if (game != null && game.OnlineSession)
            {
                foreach (var p in NetworkPlayer.All)
                    if (p != null && p.IsSpawned && p.IsAliveFlag && p.Role != NetworkPlayer.RoleSpectator)
                        _viewers.Add(new Viewer { Name = p.DisplayName, Body = p.transform, Net = p, IsLocal = p.IsOwner });
                _viewers.Sort((a, b) => a.Net.OwnerClientId.CompareTo(b.Net.OwnerClientId));
                return;
            }

            if (game != null && game.playerMovement != null && game.playerMovement.gameObject.activeInHierarchy)
                _viewers.Add(new Viewer { Name = "You", Body = game.playerMovement.transform, IsLocal = true });
            foreach (var bot in HunterBot.All)
                if (bot != null && bot.isActiveAndEnabled && bot.IsAlive)
                    _viewers.Add(new Viewer { Name = bot.name, Body = bot.transform });
            foreach (var bot in HiderBot.All)
                if (bot != null && bot.isActiveAndEnabled)
                    _viewers.Add(new Viewer { Name = bot.name, Body = bot.transform });
        }

        void PlaceCamera(Viewer v)
        {
            Vector3 pos;
            Quaternion rot;
            var main = Camera.main;
            if (v.IsLocal && main != null)
            {
                // Exactly what the local player sees
                pos = main.transform.position;
                rot = main.transform.rotation;
            }
            else
            {
                rot = v.Net != null ? v.Net.AimRotation : Quaternion.Euler(8f, v.Body.eulerAngles.y, 0f);
                pos = v.Body.position + Vector3.up * EyeHeight(v.Body) + Vector3.ProjectOnPlane(rot * Vector3.forward, Vector3.up).normalized * 0.35f;
            }
            _cam.transform.SetPositionAndRotation(pos, rot);
        }

        static float EyeHeight(Transform body)
        {
            if (body.TryGetComponent(out CharacterController cc)) return cc.center.y - cc.height * 0.5f + cc.height * 0.9f;
            if (body.TryGetComponent(out UnityEngine.AI.NavMeshAgent agent)) return agent.height * 0.9f;
            return 1.6f;
        }

        // ------------------------------------------------------------------ screen

        void ShowTexture(Texture tex)
        {
            if (_screenMat == null) return;
            if (_screenMat.HasProperty(BaseMapId)) _screenMat.SetTexture(BaseMapId, tex);
            if (_screenMat.HasProperty(MainTexId)) _screenMat.SetTexture(MainTexId, tex);
            if (_screenMat.HasProperty(EmissionMapId)) _screenMat.SetTexture(EmissionMapId, tex);
        }

        void UpdateNoise()
        {
            if (Time.time < _nextNoise) return;
            _nextNoise = Time.time + 0.05f;
            for (int i = 0; i < _noisePixels.Length; i++)
            {
                byte g = (byte)Random.Range(20, 150);
                _noisePixels[i] = new Color32(g, g, g, 255);
            }
            _noise.SetPixels32(_noisePixels);
            _noise.Apply(false);
        }

        void SetLabel(string text)
        {
            if (label != null && label.text != text) label.text = text;
        }

        // ------------------------------------------------------------------ visuals (also used by the editor to build the prefab)

        /// <summary>Frame + screen + label, facing +Z. Materials are created when null.</summary>
        public static void BuildVisuals(GameObject root, Material frameMat, Material screenMat, out Renderer screen, out TextMesh label)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            if (frameMat == null && lit != null)
            {
                frameMat = new Material(lit) { name = "TV_Frame" };
                frameMat.SetColor("_BaseColor", new Color(0.08f, 0.08f, 0.09f));
                frameMat.SetFloat("_Smoothness", 0.6f);
            }
            if (screenMat == null && lit != null) screenMat = CreateScreenMaterial(lit);

            var frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
            frame.name = "Frame";
            frame.transform.SetParent(root.transform, false);
            frame.transform.localPosition = new Vector3(0f, 0f, 0f);
            frame.transform.localScale = new Vector3(1.7f, 1.0f, 0.1f);
            if (frameMat != null) frame.GetComponent<Renderer>().sharedMaterial = frameMat;

            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "Screen";
            Object.DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(root.transform, false);
            quad.transform.localPosition = new Vector3(0f, 0f, 0.052f);
            quad.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            quad.transform.localScale = new Vector3(1.6f, 0.9f, 1f);
            screen = quad.GetComponent<Renderer>();
            screen.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            if (screenMat != null) screen.sharedMaterial = screenMat;

            var text = new GameObject("Label");
            text.transform.SetParent(root.transform, false);
            text.transform.localPosition = new Vector3(0f, 0.62f, 0.06f);
            text.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            label = text.AddComponent<TextMesh>();
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.GetComponent<MeshRenderer>().sharedMaterial = label.font.material;
            label.fontSize = 48;
            label.characterSize = 0.025f;
            label.anchor = TextAnchor.MiddleCenter;
            label.alignment = TextAlignment.Center;
            label.richText = true;
            label.color = Color.white;
            label.text = "NO SIGNAL";
        }

        public static Material CreateScreenMaterial(Shader lit)
        {
            var m = new Material(lit) { name = "TV_Screen" };
            m.SetColor("_BaseColor", Color.white);
            m.SetFloat("_Smoothness", 0.85f);
            m.SetColor("_EmissionColor", Color.white);
            m.EnableKeyword("_EMISSION");
            return m;
        }
    }
}
