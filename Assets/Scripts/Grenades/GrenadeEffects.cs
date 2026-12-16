using System.Collections.Generic;
using PropHunt.Core;
using PropHunt.Hunt;
using PropHunt.Player;
using UnityEngine;

namespace PropHunt.Grenades
{
    /// <summary>Active smoke clouds. The AI hunters cannot see through them (<see cref="HunterBot"/> line of sight).</summary>
    public static class SmokeZone
    {
        struct Zone { public Vector3 Center; public float Radius; public float Start; public float End; }

        static readonly List<Zone> Zones = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Zones.Clear();

        public static void Add(Vector3 center, float radius, float duration) =>
            Zones.Add(new Zone { Center = center, Radius = radius, Start = Time.time, End = Time.time + duration });

        /// <summary>True when the segment a-b goes through a smoke cloud.</summary>
        public static bool Blocks(Vector3 a, Vector3 b)
        {
            float now = Time.time;
            for (int i = Zones.Count - 1; i >= 0; i--)
            {
                var z = Zones[i];
                if (now > z.End) { Zones.RemoveAt(i); continue; }
                // The cloud grows during the first second
                float r = z.Radius * Mathf.Clamp01((now - z.Start) / 1f);
                if (r <= 0.1f) continue;
                if (DistanceToSegment(z.Center, a, b) < r) return true;
            }
            return false;
        }

        static float DistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude < 1e-6f ? 0f : Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude);
            return Vector3.Distance(p, a + ab * t);
        }
    }

    /// <summary>Flashbang: blinds the local player (white screen) and the AI hunters that look at it.</summary>
    public static class FlashBang
    {
        public static void Apply(Vector3 point, float radius, float maxDuration)
        {
            // Local player: what the main camera sees
            var cam = Camera.main;
            if (cam != null)
            {
                float k = Exposure(cam.transform.position, cam.transform.forward, point, radius, null);
                if (k > 0.05f)
                {
                    ScreenFlash.Trigger(k, maxDuration * k);
                    ThirdPersonCamera.AddShake(0.5f * k);
                }
            }

            // AI hunters
            foreach (var bot in HunterBot.All)
            {
                if (bot == null || !bot.isActiveAndEnabled) continue;
                Vector3 eye = bot.transform.position + Vector3.up * bot.eyeHeight;
                float k = Exposure(eye, bot.transform.forward, point, radius, bot.transform);
                if (k > 0.05f) bot.Blind(maxDuration * Mathf.Max(0.4f, k));
            }
        }

        /// <summary>0..1: how much an eye at <paramref name="eye"/> looking along <paramref name="forward"/> is flashed.</summary>
        static float Exposure(Vector3 eye, Vector3 forward, Vector3 point, float radius, Transform self)
        {
            Vector3 to = point + Vector3.up * 0.15f - eye;
            float dist = to.magnitude;
            if (dist > radius) return 0f;
            if (dist > 0.5f && Physics.Linecast(eye, point + Vector3.up * 0.15f, out RaycastHit hit, ~0, QueryTriggerInteraction.Ignore))
            {
                bool own = self != null && hit.transform.IsChildOf(self);
                bool player = hit.collider.GetComponentInParent<PlayerController>() != null;
                if (!own && !player) return 0f; // behind a wall
            }
            float facing = dist < 1.5f ? 1f : Mathf.InverseLerp(-0.2f, 0.8f, Vector3.Dot(forward.normalized, to / dist));
            float near = 1f - Mathf.Clamp01(dist / radius);
            return Mathf.Clamp01(facing * (0.35f + 0.65f * near));
        }
    }

    /// <summary>White screen of the flashbang, drawn above every HUD.</summary>
    public class ScreenFlash : MonoBehaviour
    {
        static ScreenFlash _instance;
        static Texture2D _white;
        float _start, _duration, _strength;

        public static void Trigger(float strength, float duration)
        {
            if (_instance == null) _instance = new GameObject("[ScreenFlash]").AddComponent<ScreenFlash>();
            // Keep the strongest flash
            float remaining = _instance.Current;
            if (strength < remaining) return;
            _instance._start = Time.time;
            _instance._duration = Mathf.Max(0.3f, duration);
            _instance._strength = Mathf.Clamp01(strength);
        }

        float Current
        {
            get
            {
                if (_duration <= 0f) return 0f;
                float t = (Time.time - _start) / _duration;
                if (t >= 1f) return 0f;
                // Full white for the first 40%, then fades out
                return _strength * (t < 0.4f ? 1f : 1f - (t - 0.4f) / 0.6f);
            }
        }

        void OnGUI()
        {
            float a = Current;
            if (a <= 0f) return;
            if (_white == null) _white = Texture2D.whiteTexture;
            GUI.depth = -100;
            var old = GUI.color;
            GUI.color = new Color(1f, 1f, 0.97f, a);
            GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), _white);
            GUI.color = old;
        }
    }

    /// <summary>
    /// Decoy grenade: turns into a fake object of the prop catalog where it lands. It is a real
    /// <see cref="PropDecoy"/> (shooting it costs health) and it taunts regularly to attract the hunters.
    /// </summary>
    public class DecoyProp : MonoBehaviour
    {
        float _until;
        float _nextTaunt;
        BotTaunt _taunt;

        static PropCatalog _catalog;

        public static void Spawn(Vector3 position, int seed, float lifetime, float noiseRadius)
        {
            var catalog = FindCatalog();
            PropEntry entry = null;
            if (catalog != null && catalog.props.Count > 0)
            {
                // Same prop on every machine: chosen from the seed sent with the throw
                for (int i = 0; i < catalog.props.Count && entry == null; i++)
                {
                    var e = catalog.props[(Mathf.Abs(seed) + i) % catalog.props.Count];
                    if (e != null && e.prefab != null) entry = e;
                }
            }

            float yaw = Mathf.Abs(seed % 360);
            var root = new GameObject(entry != null ? "Decoy (" + entry.displayName + ")" : "Decoy");
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            if (entry != null)
            {
                var visual = Instantiate(entry.prefab, root.transform);
                visual.transform.localPosition = Vector3.zero;
                visual.transform.localRotation = Quaternion.identity;
                foreach (var rb in visual.GetComponentsInChildren<Rigidbody>(true)) DestroyImmediate(rb);
                foreach (var c in visual.GetComponentsInChildren<Collider>(true)) DestroyImmediate(c);
                foreach (var mb in visual.GetComponentsInChildren<MonoBehaviour>(true)) DestroyImmediate(mb);
                if (PropDisguise.TryGetLocalBounds(visual.transform, out Bounds b))
                    visual.transform.localPosition = Vector3.up * (-b.min.y * visual.transform.localScale.y);
            }
            else
            {
                var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
                DestroyImmediate(cube.GetComponent<Collider>());
                cube.transform.SetParent(root.transform, false);
                cube.transform.localScale = new Vector3(0.6f, 0.6f, 0.6f);
                cube.transform.localPosition = Vector3.up * 0.3f;
            }

            // Solid hitbox (the hunters' shots hit it), then flag it as a real object
            if (PropDisguise.TryGetLocalBounds(root.transform, out Bounds bounds))
            {
                var box = root.AddComponent<BoxCollider>();
                box.center = bounds.center;
                box.size = bounds.size;
            }
            root.AddComponent<PropDecoy>();

            var decoy = root.AddComponent<DecoyProp>();
            decoy._until = Time.time + lifetime;
            decoy._nextTaunt = Time.time + 1.5f;
            decoy._taunt = root.AddComponent<BotTaunt>();
            decoy._taunt.cooldown = 4f;
            decoy._taunt.noiseRadius = noiseRadius;

            FxLibrary.MorphPuff(position, 1.2f);
        }

        static PropCatalog FindCatalog()
        {
            if (_catalog != null) return _catalog;
            var game = PropHuntGameManager.Instance;
            if (game != null && game.playerHider != null && game.playerHider.Disguise != null)
                _catalog = game.playerHider.Disguise.catalog;
            if (_catalog == null)
                foreach (var d in FindObjectsByType<PropDisguise>(FindObjectsInactive.Include))
                    if (d.catalog != null) { _catalog = d.catalog; break; }
            return _catalog;
        }

        void Update()
        {
            var game = PropHuntGameManager.Instance;
            bool roundOver = game != null && (game.Phase == RoundPhase.Over || game.Phase == RoundPhase.ChoosingRole);
            if (Time.time >= _until || roundOver)
            {
                FxLibrary.MorphPuff(transform.position, 1f);
                Destroy(gameObject);
                return;
            }
            if (Time.time >= _nextTaunt && _taunt != null && _taunt.TryTaunt())
                _nextTaunt = Time.time + Random.Range(3.5f, 6f);
        }
    }
}
