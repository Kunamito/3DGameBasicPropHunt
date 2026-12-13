using UnityEngine;
using UnityEngine.InputSystem;

namespace PropHunt.Hunt
{
    public class AIDebugOverlay : MonoBehaviour
    {
        static bool _visible;

        GUIStyle _style;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (FindAnyObjectByType<AIDebugOverlay>() != null) return;
            var go = new GameObject("AI Debug Overlay");
            DontDestroyOnLoad(go);
            go.AddComponent<AIDebugOverlay>();
        }

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard[Key.F3].wasPressedThisFrame) _visible = !_visible;
        }

        void OnGUI()
        {
            if (!_visible) return;
            var cam = Camera.main;
            if (cam == null) return;

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    alignment = TextAnchor.UpperCenter,
                    fontSize = 12,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = Color.white }
                };
            }

            foreach (var hunter in HunterBot.All)
            {
                if (hunter == null) continue;
                string text = hunter.name + "\n" + hunter.StateLabel + "\nHP " + hunter.Health.ToString("0") +
                              (hunter.IsCautious ? " (cautious)" : "");
                Draw(cam, hunter.transform.position + Vector3.up * 2.4f, text, hunter.Alertness, new Color(1f, 0.25f, 0.2f));
            }
            foreach (var hider in HiderBot.All)
            {
                if (hider == null) continue;
                Draw(cam, hider.transform.position + Vector3.up * 2f, hider.name + "\n" + hider.State, hider.Alertness, new Color(0.3f, 0.8f, 1f));
            }

            GUI.Label(new Rect(10f, Screen.height - 26f, 400f, 22f), "F3 : AI debug");
        }

        void Draw(Camera cam, Vector3 world, string text, float alertness, Color color)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z <= 0f || sp.z > 45f) return;

            var rect = new Rect(sp.x - 80f, Screen.height - sp.y - 50f, 160f, 50f);
            GUI.Label(rect, text, _style);

            var bar = new Rect(sp.x - 30f, rect.yMax, 60f, 5f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = color;
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * Mathf.Clamp01(alertness), bar.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
        }
    }
}
