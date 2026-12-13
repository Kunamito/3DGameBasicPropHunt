#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Keeps imported asset packs compatible with this URP project. Materials authored for the
    /// built-in pipeline or HDRP render magenta under URP, so they are converted on import.
    /// Also available manually: "PropHunt > Convert Selected Materials to URP" and
    /// "PropHunt > Convert ALL Project Materials to URP".
    /// </summary>
    public sealed class UrpMaterialAutoConverter : AssetPostprocessor
    {
        const string UrpLit = "Universal Render Pipeline/Lit";
        const string UrpUnlit = "Universal Render Pipeline/Unlit";

        void OnPostprocessMaterial(Material material)
        {
            if (!assetPath.StartsWith("Assets/", StringComparison.Ordinal)) return;
            Convert(material);
        }

        [MenuItem("PropHunt/Convert Selected Materials to URP")]
        static void ConvertSelected()
        {
            int done = 0;
            foreach (UnityEngine.Object obj in Selection.objects)
            {
                if (obj is Material mat && Convert(mat)) done++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[PropHunt] Converted " + done + " selected material(s) to URP.");
        }

        [MenuItem("PropHunt/Convert ALL Project Materials to URP")]
        static void ConvertAll()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PropHunt] Exit Play Mode before converting materials.");
                return;
            }

            int done = 0;
            foreach (string guid in AssetDatabase.FindAssets("t:Material"))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.StartsWith("Assets/", StringComparison.Ordinal)) continue;
                Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat != null && Convert(mat)) done++;
            }
            AssetDatabase.SaveAssets();
            Debug.Log("[PropHunt] Converted " + done + " material(s) to URP.");
        }

        static bool Convert(Material mat)
        {
            if (mat == null) return false;
            string oldShader = mat.shader == null ? string.Empty : mat.shader.name;
            if (!NeedsConversion(oldShader)) return false;

            bool unlit = oldShader == "HDRP/Unlit" || oldShader.StartsWith("Unlit/", StringComparison.Ordinal);
            Shader target = Shader.Find(unlit ? UrpUnlit : UrpLit);
            if (target == null)
            {
                Debug.LogWarning("[PropHunt] URP shader not found; skipped " + mat.name);
                return false;
            }

            Texture baseTex = GetTexture(mat, "_BaseColorMap", "_MainTex");
            Color baseColor = GetColor(mat, new Color(1, 1, 1, 1), "_BaseColor", "_Color");
            Texture normalTex = GetTexture(mat, "_NormalMap", "_BumpMap");
            float bumpScale = GetFloat(mat, 1f, "_NormalScale", "_BumpScale");
            Texture occTex = GetTexture(mat, "_MaskMap", "_OcclusionMap");
            Texture emissionTex = GetTexture(mat, "_EmissiveColorMap", "_EmissionMap");
            Color emission = GetColor(mat, Color.black, "_EmissiveColor", "_EmissionColor");
            float metallic = GetFloat(mat, 0f, "_Metallic");
            float smoothness = GetFloat(mat, 0.5f, "_Smoothness", "_Glossiness");
            float cutoff = GetFloat(mat, 0.5f, "_AlphaCutoff", "_Cutoff");
            float cull = GetFloat(mat, 2f, "_CullMode", "_Cull");

            bool alphaClip = GetFloat(mat, 0f, "_AlphaCutoffEnable", "_AlphaClip") > 0.5f;
            bool transparent = !alphaClip && GetFloat(mat, 0f, "_SurfaceType", "_Surface") > 0.5f;

            mat.shader = target;

            mat.SetTexture("_BaseMap", baseTex);
            mat.SetColor("_BaseColor", baseColor);
            if (!unlit)
            {
                mat.SetTexture("_BumpMap", normalTex);
                mat.SetFloat("_BumpScale", bumpScale);
                mat.SetTexture("_OcclusionMap", occTex);
                mat.SetFloat("_OcclusionStrength", occTex == null ? 0f : 1f);
                mat.SetTexture("_EmissionMap", emissionTex);
                mat.SetColor("_EmissionColor", emission);
                mat.SetFloat("_Metallic", metallic);
                mat.SetFloat("_Smoothness", smoothness);
            }
            mat.SetFloat("_Cull", cull);
            mat.SetFloat("_Cutoff", cutoff);

            SetKeyword(mat, "_NORMALMAP", !unlit && normalTex != null);
            SetKeyword(mat, "_OCCLUSIONMAP", !unlit && occTex != null);
            SetKeyword(mat, "_EMISSION", !unlit && emission.maxColorComponent > 0.001f);

            if (alphaClip)
            {
                SetSurface(mat, false, true);
                SetKeyword(mat, "_ALPHATEST_ON", true);
                mat.renderQueue = 2450;
            }
            else if (transparent)
            {
                SetSurface(mat, true, false);
                SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", true);
                mat.renderQueue = 3000;
            }
            else
            {
                SetSurface(mat, false, false);
                mat.renderQueue = -1;
            }

            EditorUtility.SetDirty(mat);
            Debug.Log("[PropHunt] Converted '" + mat.name + "' from " +
                      (string.IsNullOrEmpty(oldShader) ? "missing shader" : oldShader) + " to " + target.name);
            return true;
        }

        static bool NeedsConversion(string shaderName)
        {
            if (string.IsNullOrEmpty(shaderName)) return true;
            if (shaderName.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal)) return false;
            if (shaderName.StartsWith("HDRP/", StringComparison.Ordinal)) return true;
            if (shaderName.StartsWith("Legacy Shaders/", StringComparison.Ordinal)) return true;
            if (shaderName == "Standard" || shaderName == "Standard (Specular setup)") return true;
            if (shaderName.StartsWith("Unlit/", StringComparison.Ordinal)) return true;
            return false;
        }

        static void SetSurface(Material mat, bool transparent, bool alphaClip)
        {
            mat.SetFloat("_Surface", transparent ? 1f : 0f);
            mat.SetFloat("_Blend", transparent ? 1f : 0f);
            mat.SetFloat("_AlphaClip", alphaClip ? 1f : 0f);
            mat.SetFloat("_ZWrite", transparent ? 0f : 1f);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", transparent ? (float)BlendMode.OneMinusSrcAlpha : (float)BlendMode.Zero);
            SetKeyword(mat, "_SURFACE_TYPE_TRANSPARENT", transparent);
            SetKeyword(mat, "_ALPHATEST_ON", alphaClip);
        }

        static void SetKeyword(Material mat, string keyword, bool on)
        {
            if (on) mat.EnableKeyword(keyword);
            else mat.DisableKeyword(keyword);
        }

        static Texture GetTexture(Material mat, params string[] names)
        {
            foreach (string name in names)
            {
                if (mat.shader != null && !mat.HasProperty(name)) continue;
                Texture tex = mat.GetTexture(name);
                if (tex != null) return tex;
            }
            return null;
        }

        static Color GetColor(Material mat, Color fallback, params string[] names)
        {
            foreach (string name in names)
            {
                if (mat.shader != null && !mat.HasProperty(name)) continue;
                return mat.GetColor(name);
            }
            return fallback;
        }

        static float GetFloat(Material mat, float fallback, params string[] names)
        {
            foreach (string name in names)
            {
                if (mat.shader != null && !mat.HasProperty(name)) continue;
                return mat.GetFloat(name);
            }
            return fallback;
        }
    }
}
#endif
