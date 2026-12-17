using PropHunt.Sound;
using UnityEngine;
using UnityEngine.Rendering;

namespace PropHunt.Core
{
    /// <summary>
    /// Builds the gameplay particle effects in code (no asset needed) and plays them through <see cref="SimplePool"/>:
    ///  - MorphPuff : small smoke cloud when a hider changes object (skill 35)
    ///  - SmokeCloud: big lasting cloud of the smoke grenade (skill 17)
    ///  - FlashBurst: blinding light + sparks of the flashbang
    /// The particle material is loaded from Resources/PropHunt/FxParticle when it exists (so the shader is in builds),
    /// otherwise created from the URP particle shader.
    /// </summary>
    public static class FxLibrary
    {
        public const string ParticleMaterialPath = "PropHunt/FxParticle";

        static Material _particleMat;
        static Material _lineMat;
        static Texture2D _softDot;
        static AudioClip _puffClip, _bangClip, _hissClip, _bounceClip, _shotClip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _particleMat = _lineMat = null;
            _softDot = null;
            _puffClip = _bangClip = _hissClip = _bounceClip = null;
        }

        // ------------------------------------------------------------------ public effects

        /// <summary>Quick puff of smoke (hider transformation, decoy appearing).</summary>
        public static void MorphPuff(Vector3 position, float size = 1f)
        {
            var go = SimplePool.Get("MorphPuff", BuildMorphPuff, position, Quaternion.identity);
            go.transform.localScale = Vector3.one * Mathf.Clamp(size, 0.5f, 2.5f);
            go.GetComponent<ParticleSystem>().Play(true);
            PlayClip(go, PuffClip, 0.55f, Random.Range(0.9f, 1.15f));
            SimplePool.Release(go, 1.6f);
        }

        /// <summary>Thick smoke cloud lasting <paramref name="duration"/> seconds (smoke grenade).</summary>
        public static GameObject SmokeCloud(Vector3 position, float duration)
        {
            var go = SimplePool.Get("SmokeCloud", BuildSmokeCloud, position, Quaternion.identity);
            var ps = go.GetComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.duration = Mathf.Max(1f, duration - 3f);
            ps.Play(true);
            PlayClip(go, HissClip, 0.7f, 1f);
            SimplePool.Release(go, duration + 4.5f); // let the last particles fade out
            return go;
        }

        /// <summary>Flashbang detonation: very bright light that fades + sparks.</summary>
        public static void FlashBurst(Vector3 position)
        {
            var go = SimplePool.Get("FlashBurst", BuildFlashBurst, position, Quaternion.identity);
            go.GetComponent<ParticleSystem>().Play(true);
            go.GetComponent<FadingLight>().Fire();
            PlayClip(go, BangClip, 1f, Random.Range(0.95f, 1.05f));
            SimplePool.Release(go, 1.5f);
        }

        public static void Bounce(Vector3 position)
        {
            var go = SimplePool.Get("BounceSound", () =>
            {
                var g = new GameObject("BounceSound");
                AddSource(g, 20f);
                return g;
            }, position, Quaternion.identity);
            PlayClip(go, BounceClip, 0.4f, Random.Range(0.9f, 1.2f));
            SimplePool.Release(go, 0.5f);
        }

        // ------------------------------------------------------------------ shared assets

        public static Material ParticleMaterial
        {
            get
            {
                if (_particleMat != null) return _particleMat;
                var asset = Resources.Load<Material>(ParticleMaterialPath);
                _particleMat = asset != null ? new Material(asset) : CreateParticleMaterial();
                _particleMat.mainTexture = SoftDot;
                if (_particleMat.HasProperty("_BaseMap")) _particleMat.SetTexture("_BaseMap", SoftDot);
                return _particleMat;
            }
        }

        /// <summary>Unlit vertex-coloured material for line renderers (trajectory preview).</summary>
        public static Material LineMaterial
        {
            get
            {
                if (_lineMat == null) _lineMat = new Material(Shader.Find("Sprites/Default"));
                return _lineMat;
            }
        }

        /// <summary>Also used by the editor setup to save the material asset.</summary>
        public static Material CreateParticleMaterial()
        {
            var shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (shader == null) return new Material(Shader.Find("Sprites/Default"));

            var mat = new Material(shader) { name = "FxParticle" };
            // Transparent, alpha blended, no depth write
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            mat.SetFloat("_ZWrite", 0f);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }

        public static Texture2D SoftDot
        {
            get
            {
                if (_softDot != null) return _softDot;
                const int size = 64;
                _softDot = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "SoftDot", wrapMode = TextureWrapMode.Clamp };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2f - 1f, dy = (y + 0.5f) / size * 2f - 1f;
                    float a = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * a * 255f));
                }
                _softDot.SetPixels32(px);
                _softDot.Apply();
                return _softDot;
            }
        }

        // ------------------------------------------------------------------ builders

        static ParticleSystem NewSystem(string name, out GameObject go)
        {
            go = new GameObject(name);
            go.SetActive(false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = ParticleMaterial;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return ps;
        }

        static GameObject BuildMorphPuff()
        {
            var ps = NewSystem("MorphPuff", out var go);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.3f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 0.9f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(1.2f, 2.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.5f, 1.1f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.95f, 0.95f, 0.95f, 0.85f), new Color(0.75f, 0.75f, 0.8f, 0.85f));
            main.gravityModifier = -0.05f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 60;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 28) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.45f;
            shape.position = Vector3.up * 0.6f;

            var drag = ps.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag = 3f;

            FadeOut(ps, 1.8f);
            return go;
        }

        static GameObject BuildSmokeCloud()
        {
            var ps = NewSystem("SmokeCloud", out var go);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 10f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 4.5f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.9f);
            main.startSize = new ParticleSystem.MinMaxCurve(2.4f, 4f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.78f, 0.8f, 0.82f, 0.9f), new Color(0.6f, 0.62f, 0.66f, 0.9f));
            main.gravityModifier = -0.01f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 220;

            var emission = ps.emission;
            emission.rateOverTime = 30f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 35) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Hemisphere;
            shape.radius = 2.6f;
            shape.rotation = new Vector3(-90f, 0f, 0f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);

            FadeOut(ps, 1.4f);
            return go;
        }

        static GameObject BuildFlashBurst()
        {
            var ps = NewSystem("FlashBurst", out var go);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(4f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.25f);
            main.startColor = new ParticleSystem.MinMaxGradient(Color.white, new Color(1f, 0.95f, 0.7f));
            main.gravityModifier = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 80;

            var emission = ps.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 60) });

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.1f;

            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 14f;
            light.color = new Color(1f, 0.97f, 0.9f);
            light.intensity = 0f;
            light.shadows = LightShadows.None;
            go.AddComponent<FadingLight>();

            AddSource(go, 60f);
            return go;
        }

        static void FadeOut(ParticleSystem ps, float growth)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, growth));
        }

        // ------------------------------------------------------------------ audio (procedural, no asset)

        static AudioSource AddSource(GameObject go, float maxDistance)
        {
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 1f;
            src.rolloffMode = AudioRolloffMode.Linear;
            src.minDistance = 2f;
            src.maxDistance = maxDistance;
            GameAudio.Route(src, AudioChannel.Sfx);
            return src;
        }

        static void PlayClip(GameObject go, AudioClip clip, float volume, float pitch)
        {
            var src = go.GetComponent<AudioSource>();
            if (src == null) src = AddSource(go, 35f);
            src.pitch = pitch;
            src.PlayOneShot(clip, volume);
        }

        /// <summary>3D gunshot played from <paramref name="emitter"/> (hunters, player and bots).</summary>
        public static void Gunshot(GameObject emitter)
        {
            var src = emitter.GetComponent<AudioSource>();
            if (src == null) src = AddSource(emitter, 45f);
            src.pitch = Random.Range(0.92f, 1.08f);
            src.PlayOneShot(ShotClip, 0.6f);
        }

        static AudioClip ShotClip => _shotClip ??= Noise("Shot", 0.32f, 0.002f, 0.35f);
        static AudioClip PuffClip => _puffClip ??= Noise("Puff", 0.35f, 0.25f, 0.9f);
        static AudioClip BangClip => _bangClip ??= Noise("Bang", 0.9f, 0.02f, 0.2f);
        static AudioClip HissClip => _hissClip ??= Noise("Hiss", 2.5f, 0.15f, 0.97f);
        static AudioClip BounceClip => _bounceClip ??= Noise("Clink", 0.08f, 0.005f, 0.5f);

        /// <summary>Filtered noise burst. <paramref name="smooth"/> close to 1 = muffled, close to 0 = sharp.</summary>
        static AudioClip Noise(string name, float duration, float attack, float smooth)
        {
            const int rate = 22050;
            int count = Mathf.Max(1, (int)(duration * rate));
            var data = new float[count];
            var rng = new System.Random(name.GetHashCode());
            float v = 0f;
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)rate;
                float env = Mathf.Min(1f, t / Mathf.Max(0.001f, attack)) * Mathf.Pow(1f - t / duration, 2f);
                v = Mathf.Lerp((float)(rng.NextDouble() * 2.0 - 1.0), v, smooth);
                data[i] = v * env * (1f / Mathf.Max(0.15f, 1f - smooth));
            }
            float peak = 0.001f;
            foreach (float s in data) peak = Mathf.Max(peak, Mathf.Abs(s));
            for (int i = 0; i < count; i++) data[i] = data[i] / peak * 0.8f;
            var clip = AudioClip.Create(name, count, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }

    /// <summary>Light that flashes to full intensity and fades out (flashbang).</summary>
    public class FadingLight : MonoBehaviour
    {
        public float peak = 60f;
        public float fadeTime = 0.6f;
        Light _light;
        float _start = -10f;

        void Awake() => _light = GetComponent<Light>();

        public void Fire()
        {
            _start = Time.time;
            if (_light != null) _light.intensity = peak;
        }

        void Update()
        {
            if (_light == null) return;
            float k = Mathf.Clamp01((Time.time - _start) / fadeTime);
            _light.intensity = peak * (1f - k) * (1f - k);
        }
    }
}
