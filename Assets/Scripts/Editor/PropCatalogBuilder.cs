#if UNITY_EDITOR
using System.IO;
using PropHunt.Hunt;
using UnityEditor;
using UnityEngine;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Source of truth for the props a hider can become: every prefab in Assets/Prefabs
    /// (Player.prefab excluded). Célian can also edit Assets/PropHunt/PropCatalog.asset
    /// directly in the Inspector afterwards.
    /// </summary>
    public static class PropCatalogBuilder
    {
        public const string PrefabFolder = "Assets/Prefabs";
        public const string CatalogPath = "Assets/PropHunt/PropCatalog.asset";

        [MenuItem("PropHunt/Rebuild Prop Catalog From Prefabs")]
        public static void RebuildMenu()
        {
            RebuildFromPrefabs();
        }

        public static PropCatalog RebuildFromPrefabs()
        {
            PropCatalog catalog = AssetDatabase.LoadAssetAtPath<PropCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<PropCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }

            catalog.props.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:Prefab", new[] { PrefabFolder }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (Path.GetFileName(path) == "Player.prefab") continue;

                GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (prefab == null) continue;

                string display = Path.GetFileNameWithoutExtension(path).Replace("(Prb)", "").Trim();
                catalog.props.Add(new PropEntry { displayName = display, prefab = prefab });
            }

            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            Debug.Log("[PropHunt] Prop catalog rebuilt with " + catalog.props.Count +
                      " props from " + PrefabFolder);
            return catalog;
        }
    }
}
#endif
