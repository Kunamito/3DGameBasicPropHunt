using PropHunt.Player;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>Trigger collider in which the player swims. The surface is the top of the collider.</summary>
    [RequireComponent(typeof(Collider))]
    public class WaterVolume : MonoBehaviour
    {
        Collider _col;
        public float SurfaceY => (_col != null ? _col : _col = GetComponent<Collider>()).bounds.max.y;

        [Header("Splash")]
        public bool splashEnabled = true;
        [Tooltip("URP particle material. Auto-loaded from Resources/WaterSplash when empty.")]
        public Material splashMaterial;
        [Tooltip("Minimum delay between two splashes (also avoids duplicates with the player trigger).")]
        public float splashCooldown = 0.35f;
        [Range(4, 80)] public int droplets = 24;
        public float dropletSpeed = 2.5f;
        public float dropletSize = 0.12f;
        public float dropletLifetime = 0.6f;
        public Color dropletColor = new Color(0.75f, 0.9f, 1f, 0.85f);

        static float _lastSplashTime = float.NegativeInfinity;

        void Reset() => GetComponent<Collider>().isTrigger = true;

        void Awake()
        {
            if (splashMaterial == null)
                splashMaterial = Resources.Load<Material>("WaterSplash");
        }

        void OnTriggerEnter(Collider other)
        {
            if (!splashEnabled || other.GetComponentInParent<PlayerController>() == null) return;
            PlaySplash(other.transform.position);
        }

        /// <summary>Spawns a short burst of droplets at the water surface, under the given position.</summary>
        public void PlaySplash(Vector3 sourcePosition)
        {
            if (!splashEnabled || Time.time - _lastSplashTime < splashCooldown) return;
            _lastSplashTime = Time.time;

            GameObject burst = new GameObject("WaterSplash");
            burst.transform.position = new Vector3(sourcePosition.x, SurfaceY + 0.05f, sourcePosition.z);

            ParticleSystem ps = burst.AddComponent<ParticleSystem>();
            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            if (splashMaterial != null) renderer.sharedMaterial = splashMaterial;
            var main = ps.main;
            main.duration = 0.1f;
            main.loop = false;
            main.playOnAwake = false;
            main.startLifetime = dropletLifetime;
            main.startSpeed = dropletSpeed;
            main.startSize = dropletSize;
            main.startColor = dropletColor;
            main.gravityModifier = 1.5f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)droplets) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = 0.35f;
            shape.rotation = new Vector3(90f, 0f, 0f);

            var sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f,
                AnimationCurve.Linear(0f, 1f, 1f, 0.15f));

            ps.Play();
            Destroy(burst, dropletLifetime + 0.5f);
        }
    }
}
