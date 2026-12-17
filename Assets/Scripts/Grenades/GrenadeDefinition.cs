using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Grenades
{
    public enum GrenadeType : byte { Decoy = 0, Flash = 1, Smoke = 2 }

    /// <summary>
    /// Data of one kind of grenade (data-driven, skill 50). The editor menu "PropHunt > Build Game Scene"
    /// creates one asset per type in Resources/PropHunt/Grenades, each pointing to a prefab variant
    /// of the base grenade prefab (skill 1). Without the assets, <see cref="Defaults"/> are used.
    /// </summary>
    [CreateAssetMenu(menuName = "PropHunt/Grenade Definition", fileName = "Grenade")]
    public class GrenadeDefinition : ScriptableObject
    {
        public const string ResourceFolder = "PropHunt/Grenades";

        public GrenadeType type;
        public string displayName = "Grenade";
        [TextArea] public string description;
        public Color color = Color.white;
        [Tooltip("Prefab variant of the base grenade (visual of the projectile). Optional.")]
        public GameObject prefab;

        [Header("Inventory")]
        public int startCount = 2;

        [Header("Throw")]
        public float throwSpeed = 14f;
        [Range(0f, 1f)] public float bounciness = 0.35f;
        [Tooltip("Seconds before going off (decoys open as soon as they stop rolling)")]
        public float fuseTime = 1.8f;

        [Header("Effect")]
        public float radius = 10f;
        public float duration = 12f;

        static Dictionary<GrenadeType, GrenadeDefinition> _cache;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => _cache = null;

        public static GrenadeDefinition Get(GrenadeType type)
        {
            if (_cache == null)
            {
                _cache = new Dictionary<GrenadeType, GrenadeDefinition>();
                foreach (var def in Resources.LoadAll<GrenadeDefinition>(ResourceFolder))
                    if (def != null && !_cache.ContainsKey(def.type)) _cache[def.type] = def;
                foreach (var def in Defaults())
                    if (!_cache.ContainsKey(def.type)) _cache[def.type] = def;
            }
            return _cache[type];
        }

        public static readonly GrenadeType[] AllTypes = { GrenadeType.Decoy, GrenadeType.Flash, GrenadeType.Smoke };

        /// <summary>Default values, also used by the editor to create the assets.</summary>
        public static List<GrenadeDefinition> Defaults()
        {
            var list = new List<GrenadeDefinition>();

            var decoy = CreateInstance<GrenadeDefinition>();
            decoy.name = "Grenade_Decoy";
            decoy.type = GrenadeType.Decoy;
            decoy.displayName = "Decoy";
            decoy.description = "Turns into a fake object where it lands and taunts. Hunters lose health if they shoot it.";
            decoy.color = new Color(0.35f, 0.85f, 0.4f);
            decoy.throwSpeed = 12f;
            decoy.bounciness = 0.25f;
            decoy.fuseTime = 3f;
            decoy.radius = 36f;  // taunt noise radius
            decoy.duration = 20f;
            list.Add(decoy);

            var flash = CreateInstance<GrenadeDefinition>();
            flash.name = "Grenade_Flash";
            flash.type = GrenadeType.Flash;
            flash.displayName = "Flashbang";
            flash.description = "Blinds everyone looking at it (players and AI hunters).";
            flash.color = new Color(0.95f, 0.9f, 0.35f);
            flash.throwSpeed = 15f;
            flash.bounciness = 0.4f;
            flash.fuseTime = 1.5f;
            flash.radius = 14f;
            flash.duration = 3.5f;  // max blind time
            list.Add(flash);

            var smoke = CreateInstance<GrenadeDefinition>();
            smoke.name = "Grenade_Smoke";
            smoke.type = GrenadeType.Smoke;
            smoke.displayName = "Smoke";
            smoke.description = "Big smoke cloud that hides you from players and blocks the AI's sight.";
            smoke.color = new Color(0.65f, 0.7f, 0.78f);
            smoke.throwSpeed = 13f;
            smoke.bounciness = 0.3f;
            smoke.fuseTime = 1.8f;
            smoke.radius = 4.5f;
            smoke.duration = 14f;
            list.Add(smoke);

            return list;
        }
    }
}
