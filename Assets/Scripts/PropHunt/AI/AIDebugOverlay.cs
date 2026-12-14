using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PropHunt.Hunt
{
    public class AIDebugOverlay : MonoBehaviour
    {
        struct NoiseMark
        {
            public Vector3 Position;
            public float Time;
            public NoiseKind Kind;
            public bool FromHunter;
        }

        const float MapSize = 280f;
        const float NoiseLife = 5f;

        static bool _visible;

        readonly List<NoiseMark> _noises = new();
        readonly StringBuilder _text = new();
        GUIStyle _style;
        GUIStyle _panel;
        GUIStyle _letter;
        Texture2D _heat;
        Color32[] _pixels;
        float _nextHeat;
        float _nextCoverage;
        float _coverage;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (FindAnyObjectByType<AIDebugOverlay>() != null) return;
            var go = new GameObject("AI Debug Overlay");
            DontDestroyOnLoad(go);
            go.AddComponent<AIDebugOverlay>();
        }

        public static void SetVisible(bool visible) => _visible = visible;

        void OnEnable() => NoiseSystem.Emitted += OnNoise;

        void OnDisable() => NoiseSystem.Emitted -= OnNoise;

        void OnDestroy()
        {
            if (_heat != null) Destroy(_heat);
        }

        void OnNoise(NoiseEvent e)
        {
            if (!e.Alerting && e.Kind == NoiseKind.Generic) return;
            _noises.Add(new NoiseMark { Position = e.Position, Time = Time.time, Kind = e.Kind, FromHunter = e.FromHunter });
            while (_noises.Count > 12) _noises.RemoveAt(0);
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard[Key.F3].wasPressedThisFrame) _visible = !_visible;
        }

        void EnsureStyles()
        {
            if (_style != null) return;
            _style = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.UpperCenter,
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
            _panel = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.UpperLeft,
                fontSize = 12,
                richText = true,
                wordWrap = false,
                normal = { textColor = Color.white }
            };
            _letter = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 10,
                fontStyle = FontStyle.Bold,
                normal = { textColor = Color.white }
            };
        }

        void OnGUI()
        {
            if (!_visible) return;
            EnsureStyles();

            var cam = Camera.main;
            if (cam != null) DrawWorldLabels(cam);
            DrawPanel();
            DrawMinimap(cam);
            GUI.Label(new Rect(10f, Screen.height - 26f, 400f, 22f), "F3 : AI debug");
        }

        void DrawWorldLabels(Camera cam)
        {
            foreach (var hunter in HunterBot.All)
            {
                if (hunter == null) continue;
                string text = hunter.name + " [" + hunter.role + "]\n" + hunter.StateLabel + "\nHP " + hunter.Health.ToString("0") +
                              (hunter.IsCautious ? " (cautious)" : "");
                DrawLabel(cam, hunter.transform.position + Vector3.up * 2.4f, text, hunter.Alertness, new Color(1f, 0.25f, 0.2f));
            }
            foreach (var hider in HiderBot.All)
            {
                if (hider == null) continue;
                DrawLabel(cam, hider.transform.position + Vector3.up * 2f, hider.name + " [" + hider.Personality + "]\n" + hider.State, hider.Alertness, new Color(0.3f, 0.8f, 1f));
            }
        }

        void DrawLabel(Camera cam, Vector3 world, string text, float alertness, Color color)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f || sp.z > 45f) return;

            var rect = new Rect(sp.x - 90f, Screen.height - sp.y - 62f, 180f, 62f);
            GUI.Label(rect, text, _style);

            var bar = new Rect(sp.x - 30f, rect.yMax, 60f, 5f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(alertness), bar.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        void DrawPanel()
        {
            if (Time.time >= _nextCoverage)
            {
                _nextCoverage = Time.time + 0.5f;
                _coverage = SearchMemory.VisitedFraction();
            }

            _text.Clear();
            _text.Append("<b>IA : ").Append(AIDifficulty.Current.label).Append("</b>   carte : ").Append(MapMemory.Count)
                .Append(" objets   fouillé : ").Append(Mathf.RoundToInt(_coverage * 100f)).Append(" %");

            foreach (var hunter in HunterBot.All)
            {
                if (hunter == null) continue;
                _text.Append("\n<color=#FF7B6B>").Append(hunter.name).Append(" [").Append(hunter.role).Append("]</color> ")
                    .Append(hunter.StateLabel).Append("  alerte ").Append(hunter.Alertness.ToString("0.00"))
                    .Append("  visée ").Append(hunter.AimProgress.ToString("0.00"));
                _text.Append("\n   éval : ").Append(hunter.LastEvaluation);
                _text.Append("\n   trans : ").Append(hunter.LastTransition);
            }
            foreach (var hider in HiderBot.All)
            {
                if (hider == null) continue;
                _text.Append("\n<color=#6FD3FF>").Append(hider.name).Append(" [").Append(hider.Personality).Append("]</color> ")
                    .Append(hider.State).Append("  ").Append(hider.LastAction);
            }

            string content = _text.ToString();
            int lines = 1;
            for (int i = 0; i < content.Length; i++)
                if (content[i] == '\n') lines++;
            GUI.Box(new Rect(10f, 10f, 640f, lines * 16f + 12f), content, _panel);
        }

        void DrawMinimap(Camera cam)
        {
            var map = new Rect(Screen.width - MapSize - 14f, 14f, MapSize, MapSize);
            Fill(new Rect(map.x - 5f, map.y - 5f, map.width + 10f, map.height + 24f), new Color(0f, 0f, 0f, 0.72f));

            if (!SearchMemory.Ready)
            {
                GUI.Label(map, "Pas de carte de fouille\n(aucun chasseur IA actif)", _style);
                return;
            }

            UpdateHeat();
            GUI.DrawTexture(map, _heat, ScaleMode.StretchToFill, true);

            foreach (var mark in _noises)
            {
                float age = Time.time - mark.Time;
                if (age > NoiseLife) continue;
                float k = age / NoiseLife;
                Color color = mark.Kind == NoiseKind.Taunt ? new Color(1f, 0.3f, 1f) : mark.Kind == NoiseKind.Shot ? new Color(1f, 0.55f, 0.1f) : new Color(1f, 1f, 0.4f);
                color.a = 1f - k;
                DrawRing(ToMap(map, mark.Position), Mathf.Lerp(5f, 22f, k), color);
            }

            foreach (var hider in HiderBot.All)
            {
                if (hider == null) continue;
                Color color = hider.State == HiderState.Fleeing ? new Color(1f, 0.55f, 0.2f)
                    : hider.State == HiderState.Sneaking ? new Color(0.6f, 1f, 0.6f)
                    : hider.State == HiderState.Relocating ? new Color(1f, 0.95f, 0.4f)
                    : new Color(0.3f, 0.85f, 1f);
                Fill(Dot(ToMap(map, hider.transform.position), 6f), color);
            }

            foreach (var hunter in HunterBot.All)
            {
                if (hunter == null) continue;
                Vector2 p = ToMap(map, hunter.transform.position);
                if (hunter.TryGetFocusPoint(out Vector3 focus, out string label))
                {
                    Vector2 f = ToMap(map, focus);
                    DrawLine(p, f, new Color(1f, 0.85f, 0.2f, 0.7f), 1.5f);
                    DrawRing(f, 6f, new Color(1f, 0.85f, 0.2f, 0.95f));
                }
                Vector3 forward = hunter.transform.forward;
                DrawLine(p, p + new Vector2(forward.x, -forward.z).normalized * 16f, Color.white, 2f);
                Fill(Dot(p, 11f), hunter.role == HunterRole.Tracker ? new Color(0.95f, 0.2f, 0.2f) : new Color(0.75f, 0.25f, 0.95f));
                GUI.Label(Dot(p, 11f), hunter.role == HunterRole.Tracker ? "T" : "S", _letter);
            }

            if (cam != null)
            {
                Vector2 p = ToMap(map, cam.transform.position);
                Fill(Dot(p, 8f), Color.white);
                Vector3 forward = cam.transform.forward;
                DrawLine(p, p + new Vector2(forward.x, -forward.z).normalized * 14f, Color.white, 2f);
            }

            GUI.Label(new Rect(map.x, map.yMax + 2f, map.width, 18f), "T traqueur  S fouilleur  bleu : caché  vert : zone fouillée", _style);
        }

        void UpdateHeat()
        {
            int w = SearchMemory.Width;
            int h = SearchMemory.Height;
            if (_heat == null || _heat.width != w || _heat.height != h)
            {
                if (_heat != null) Destroy(_heat);
                _heat = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    filterMode = FilterMode.Point,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                _pixels = new Color32[w * h];
                _nextHeat = 0f;
            }
            if (Time.time < _nextHeat) return;
            _nextHeat = Time.time + 0.25f;

            var cold = new Color(0.16f, 0.2f, 0.3f, 0.95f);
            var warm = new Color(0.25f, 0.95f, 0.4f, 0.95f);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    Color32 pixel = new Color32(0, 0, 0, 0);
                    if (SearchMemory.CellWalkable(x, y)) pixel = Color.Lerp(cold, warm, SearchMemory.CellFreshness(x, y));
                    _pixels[y * w + x] = pixel;
                }
            }
            _heat.SetPixels32(_pixels);
            _heat.Apply(false);
        }

        static Vector2 ToMap(Rect map, Vector3 world)
        {
            Vector3 origin = SearchMemory.Origin;
            float size = Mathf.Max(1f, SearchMemory.WorldSize);
            float u = Mathf.Clamp01((world.x - origin.x) / size);
            float v = Mathf.Clamp01((world.z - origin.z) / size);
            return new Vector2(map.x + u * map.width, map.yMax - v * map.height);
        }

        static Rect Dot(Vector2 center, float size) => new Rect(center.x - size * 0.5f, center.y - size * 0.5f, size, size);

        static void Fill(Rect rect, Color color)
        {
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        static void DrawRing(Vector2 center, float radius, Color color)
        {
            float t = 1.5f;
            Fill(new Rect(center.x - radius, center.y - radius, radius * 2f, t), color);
            Fill(new Rect(center.x - radius, center.y + radius - t, radius * 2f, t), color);
            Fill(new Rect(center.x - radius, center.y - radius, t, radius * 2f), color);
            Fill(new Rect(center.x + radius - t, center.y - radius, t, radius * 2f), color);
        }

        static void DrawLine(Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 d = b - a;
            float length = d.magnitude;
            if (length < 0.5f) return;

            Matrix4x4 previous = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, a);
            GUI.color = color;
            GUI.DrawTexture(new Rect(a.x, a.y - width * 0.5f, length, width), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.matrix = previous;
        }
    }
}
