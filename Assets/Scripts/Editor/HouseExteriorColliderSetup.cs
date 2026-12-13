#if UNITY_EDITOR
using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Makes every HouseExterior element in BetaTesttWithHouse a static solid obstacle:
    /// a MeshCollider is added to each visible mesh, no Rigidbody (so gravity never applies).
    /// Shrub and Grass elements are skipped on purpose. Safe to run several times.
    /// </summary>
    public static class HouseExteriorColliderSetup
    {
        const string ScenePath = "Assets/Scenes/BetaTesttWithHouse.unity";
        const string RootName = "HouseExterior";

        [MenuItem("PropHunt/Make HouseExterior Solid (BetaTesttWithHouse)")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PropHunt] Exit Play Mode before making HouseExterior solid.");
                return;
            }

            Scene scene = SceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
                scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            }

            GameObject root = scene.GetRootGameObjects().FirstOrDefault(g => g.name == RootName);
            if (root == null)
            {
                Debug.LogError("[PropHunt] No GameObject named '" + RootName + "' found in " + ScenePath);
                return;
            }

            int colliders = 0;
            foreach (MeshFilter filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                GameObject go = filter.gameObject;
                if (filter.sharedMesh == null || IsExcluded(go) || HasColliderAbove(go, root.transform)) continue;

                MeshCollider collider = go.AddComponent<MeshCollider>();
                collider.sharedMesh = filter.sharedMesh;
                collider.convex = false;
                colliders++;
            }

            int removedBodies = 0;
            foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
            {
                if (IsExcluded(body.gameObject)) continue;
                UnityEngine.Object.DestroyImmediate(body);
                removedBodies++;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            Debug.Log("[PropHunt] HouseExterior: added " + colliders + " static collider(s), removed " +
                      removedBodies + " Rigidbody/ies. Shrub and Grass were skipped.");
        }

        static bool IsExcluded(GameObject go)
        {
            Transform current = go.transform;
            while (current != null)
            {
                if (Contains(current.name, "Shrub") || Contains(current.name, "Grass")) return true;
                current = current.parent;
            }
            return false;
        }

        static bool HasColliderAbove(GameObject go, Transform root)
        {
            Transform current = go.transform;
            while (current != null)
            {
                if (current.GetComponent<Collider>() != null) return true;
                if (current == root) return false;
                current = current.parent;
            }
            return false;
        }

        static bool Contains(string name, string part)
        {
            return name.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
#endif
