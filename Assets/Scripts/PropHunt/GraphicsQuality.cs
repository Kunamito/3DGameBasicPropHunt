using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Sits next to the global post-processing Volume. High: every effect, full shadow distance and render scale.
    /// Low: post-processing off, shorter shadows, lower render scale. The choice is saved in PlayerPrefs.
    /// The URP asset values are restored when this object is destroyed, so the project asset is not left modified.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Volume))]
    public class GraphicsQuality : MonoBehaviour
    {
        const string PrefKey = "PropHunt.GraphicsHigh";

        [Tooltip("Shadow distance used in Low quality (metres)")]
        public float lowShadowDistance = 20f;
        [Tooltip("URP render scale used in Low quality")]
        [Range(0.5f, 1f)] public float lowRenderScale = 0.75f;

        public static GraphicsQuality Instance { get; private set; }
        public static bool IsHigh => PlayerPrefs.GetInt(PrefKey, 1) == 1;

        Volume _volume;
        UniversalRenderPipelineAsset _urp;
        float _highShadowDistance, _highRenderScale;

        void Awake()
        {
            Instance = this;
            _volume = GetComponent<Volume>();
            _urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            if (_urp != null)
            {
                _highShadowDistance = _urp.shadowDistance;
                _highRenderScale = _urp.renderScale;
            }
        }

        void Start()
        {
            Apply();
            // Cameras can be spawned later (player prefab): make sure they all render post-processing.
            InvokeRepeating(nameof(EnableCameraPostProcessing), 0f, 2f);
        }

        void OnDestroy()
        {
            if (_urp != null)
            {
                _urp.shadowDistance = _highShadowDistance;
                _urp.renderScale = _highRenderScale;
            }
            if (Instance == this) Instance = null;
        }

        public static void Toggle()
        {
            PlayerPrefs.SetInt(PrefKey, IsHigh ? 0 : 1);
            PlayerPrefs.Save();
            if (Instance != null) Instance.Apply();
        }

        void Apply()
        {
            bool high = IsHigh;
            _volume.weight = high ? 1f : 0f;
            if (_urp == null) return;
            _urp.shadowDistance = high ? _highShadowDistance : Mathf.Min(_highShadowDistance, lowShadowDistance);
            _urp.renderScale = high ? _highRenderScale : lowRenderScale;
        }

        void EnableCameraPostProcessing()
        {
            foreach (var cam in Camera.allCameras)
            {
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null && !data.renderPostProcessing) data.renderPostProcessing = true;
            }
        }
    }
}
