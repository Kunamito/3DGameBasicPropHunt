using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace PropHunt.World
{
    /// <summary>
    /// 2min30 day/night cycle that starts at night (timeOfDay 0 = midnight, 0.25 sunrise,
    /// 0.5 noon, 0.75 sunset). Drives the sun, ambient light, fog and skybox exposure and
    /// notifies switchable lights when the phase changes.
    /// </summary>
    public class DayNightCycle : MonoBehaviour
    {
        public static DayNightCycle Instance { get; private set; }

        [Header("Timing")]
        [Min(1f)] public float cycleDuration = 150f;
        public bool startAtNight = true;
        [Range(0f, 1f)] public float timeOfDay = 0f;
        public bool autoRun = true;

        [Header("References")]
        public Light sun;

        [Header("Environment")]
        public bool controlAmbient = true;
        public bool controlFog = true;
        public bool controlSkybox = true;

        [Header("Look")]
        public Color dayAmbient = new Color(0.55f, 0.62f, 0.72f);
        public Color nightAmbient = new Color(0.05f, 0.07f, 0.13f);
        public Color dayFog = new Color(0.65f, 0.75f, 0.9f);
        public Color nightFog = new Color(0.03f, 0.04f, 0.08f);
        public Color noonSun = new Color(1f, 0.95f, 0.85f);
        public Color sunsetSun = new Color(1f, 0.55f, 0.3f);
        public float sunIntensity = 1.2f;
        public float sunYaw = -30f;

        public bool IsNight { get; private set; }
        public float Daylight { get; private set; }
        public event Action<bool> NightChanged;

        void Awake()
        {
            Instance = this;
            if (startAtNight) timeOfDay = 0f;
            if (sun == null) sun = RenderSettings.sun;
            Apply();
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void Update()
        {
            if (!autoRun) return;
            timeOfDay = (timeOfDay + Time.deltaTime / Mathf.Max(1f, cycleDuration)) % 1f;
            Apply();
        }

        void Apply()
        {
            float elevation = Mathf.Sin((timeOfDay - 0.25f) * Mathf.PI * 2f);
            Daylight = Mathf.Clamp01(elevation);

            bool night = Daylight <= 0.01f;
            if (night != IsNight)
            {
                IsNight = night;
                NightChanged?.Invoke(IsNight);
            }

            if (sun != null)
            {
                sun.transform.rotation = Quaternion.Euler(timeOfDay * 360f - 90f, sunYaw, 0f);
                sun.intensity = Mathf.Lerp(0f, sunIntensity, Daylight);
                sun.color = Color.Lerp(sunsetSun, noonSun, Daylight);
                sun.enabled = Daylight > 0f;
            }

            if (controlAmbient)
            {
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = Color.Lerp(nightAmbient, dayAmbient, Daylight);
            }

            if (controlFog && RenderSettings.fog)
                RenderSettings.fogColor = Color.Lerp(nightFog, dayFog, Daylight);

            if (controlSkybox && RenderSettings.skybox != null && RenderSettings.skybox.HasProperty("_Exposure"))
                RenderSettings.skybox.SetFloat("_Exposure", Mathf.Lerp(0.15f, 1f, Daylight));
        }
    }
}
