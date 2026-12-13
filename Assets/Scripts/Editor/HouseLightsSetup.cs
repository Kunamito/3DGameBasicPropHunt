#if UNITY_EDITOR
using System;
using System.Linq;
using PropHunt.Interaction;
using PropHunt.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Two explicit operations for BetaTesttWithHouse:
    /// 1) remove every light source (the sun / DayNightCycle is kept),
    /// 2) put one switchable 360 point light on top of every light / lamp / lantern object.
    /// </summary>
    public static class HouseLightsSetup
    {
        const string ScenePath = "Assets/Scenes/BetaTesttWithHouse.unity";
        static readonly string[] RootNames = { "HouseExterior", "HouseInterior" };

        [MenuItem("PropHunt/Lights - Remove All Light Sources (keep Day/Night)")]
        public static void RemoveAll()
        {
            if (!PrepareScene(out Scene scene)) return;

            var toDelete = new System.Collections.Generic.List<GameObject>();
            foreach (GameObject root in GetRoots(scene))
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    Light light = t.GetComponent<Light>();
                    if (IsLightSource(t) || (light != null && light.type != LightType.Directional))
                        toDelete.Add(t.gameObject);
                }
            }

            foreach (GameObject go in toDelete.Distinct())
                if (go != null) UnityEngine.Object.DestroyImmediate(go);

            foreach (GameObject root in GetRoots(scene))
                foreach (SwitchableLight switchable in root.GetComponentsInChildren<SwitchableLight>(true))
                    if (switchable != null) UnityEngine.Object.DestroyImmediate(switchable);

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[PropHunt] Removed " + toDelete.Distinct().Count() + " light source(s). Day/Night cycle kept.");
        }

        [MenuItem("PropHunt/Lights - Add All Lights On Top")]
        public static void AddAll()
        {
            if (!PrepareScene(out Scene scene)) return;

            var targets = new System.Collections.Generic.List<Transform>();
            foreach (GameObject root in GetRoots(scene))
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                {
                    if (!IsLightName(t.name)) continue;
                    if (t.GetComponent<SwitchableLight>() != null) continue;
                    if (t.GetComponentsInChildren<Light>(true).Length > 0) continue;
                    targets.Add(t);
                }
            }

            foreach (Transform target in targets.ToArray())
                if (HasNamedAncestor(target, targets)) targets.Remove(target);

            foreach (Transform target in targets) AddLight(target);

            if (scene.GetRootGameObjects().All(g => g.GetComponent<DayNightCycle>() == null))
            {
                GameObject cycleObject = new GameObject("DayNightCycle");
                SceneManager.MoveGameObjectToScene(cycleObject, scene);
                DayNightCycle cycle = cycleObject.AddComponent<DayNightCycle>();
                cycle.sun = RenderSettings.sun;
                cycle.startAtNight = true;
                cycle.cycleDuration = 150f;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[PropHunt] Added " + targets.Count + " switchable light(s) on top of the fixtures.");
        }

        static bool PrepareScene(out Scene scene)
        {
            scene = SceneManager.GetActiveScene();
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PropHunt] Exit Play Mode before editing lights.");
                return false;
            }
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return false;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }
            return true;
        }

        static System.Collections.Generic.IEnumerable<GameObject> GetRoots(Scene scene)
        {
            foreach (string name in RootNames)
            {
                GameObject root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == name);
                if (root != null) yield return root;
            }
        }

        static bool HasNamedAncestor(Transform target, System.Collections.Generic.List<Transform> targets)
        {
            Transform parent = target.parent;
            while (parent != null)
            {
                if (targets.Contains(parent)) return true;
                parent = parent.parent;
            }
            return false;
        }

        static bool IsLightName(string name)
        {
            if (name.IndexOf("lightsource", StringComparison.OrdinalIgnoreCase) >= 0) return false;
            return name.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("lamp", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("lantern", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static bool IsLightSource(Transform t)
        {
            return t.name.IndexOf("lightsource", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static void AddLight(Transform target)
        {
            Bounds bounds = new Bounds(target.position, Vector3.zero);
            foreach (Renderer renderer in target.GetComponentsInChildren<Renderer>())
                bounds.Encapsulate(renderer.bounds);

            Vector3 top = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
            Vector3 localTop = target.InverseTransformPoint(top);
            if (localTop.y < 0.05f) localTop.y = 0.05f;

            GameObject source = new GameObject("LightSource");
            source.transform.SetParent(target, false);
            source.transform.localPosition = localTop;
            source.transform.localRotation = Quaternion.identity;

            Light light = source.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 8f;
            light.intensity = 8f;
            light.color = new Color(1f, 0.82f, 0.55f, 1f);
            light.shadows = LightShadows.None;
            light.enabled = true;

            SwitchableLight switchable = target.gameObject.AddComponent<SwitchableLight>();
            switchable.lightSource = light;
            switchable.brightness = light.intensity;
            switchable.onColor = light.color;
            switchable.startOn = true;

            if (target.GetComponentInChildren<Collider>() == null)
            {
                BoxCollider collider = target.gameObject.AddComponent<BoxCollider>();
                Vector3 size = target.InverseTransformVector(bounds.size);
                collider.size = new Vector3(Mathf.Max(0.2f, Mathf.Abs(size.x)),
                                            Mathf.Max(0.2f, Mathf.Abs(size.y)),
                                            Mathf.Max(0.2f, Mathf.Abs(size.z)));
                collider.center = target.InverseTransformPoint(bounds.center);
            }
        }
    }
}
#endif
