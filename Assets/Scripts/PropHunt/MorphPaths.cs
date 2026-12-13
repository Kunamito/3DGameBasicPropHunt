using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.Hunt
{
    public static class MorphPaths
    {
        public const int MaxLength = 100;

        public static string GetPath(Transform target)
        {
            if (target == null) return null;
            var indices = new List<int>();
            for (var t = target; t != null; t = t.parent) indices.Add(t.GetSiblingIndex());
            indices.Reverse();
            string path = target.gameObject.scene.name + "|" + string.Join("/", indices);
            return path.Length <= MaxLength ? path : null;
        }

        public static Transform Resolve(string path)
        {
            if (string.IsNullOrEmpty(path)) return null;
            int bar = path.IndexOf('|');
            if (bar <= 0) return null;

            Scene scene = SceneManager.GetSceneByName(path.Substring(0, bar));
            if (!scene.IsValid() || !scene.isLoaded) return null;

            string[] parts = path.Substring(bar + 1).Split('/');
            Transform current = null;
            for (int i = 0; i < parts.Length; i++)
            {
                if (!int.TryParse(parts[i], out int index)) return null;
                if (i == 0)
                {
                    foreach (var root in scene.GetRootGameObjects())
                    {
                        if (root.transform.GetSiblingIndex() != index) continue;
                        current = root.transform;
                        break;
                    }
                }
                else if (current != null && index >= 0 && index < current.childCount)
                {
                    current = current.GetChild(index);
                }
                else
                {
                    return null;
                }
                if (current == null) return null;
            }
            return current;
        }
    }
}
