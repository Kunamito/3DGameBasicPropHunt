using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Core
{
    /// <summary>
    /// Skill 4 - object pooling and lifecycle.
    /// Very small keyed pool: objects are created once by a factory, then reused (activated / deactivated)
    /// instead of being instantiated and destroyed every time. Used by grenades and particle effects.
    ///   var go = SimplePool.Get("SmokePuff", BuildPuff);   // reuse or create
    ///   SimplePool.Release(go, 2f);                          // back to the pool after 2 s
    /// </summary>
    public static class SimplePool
    {
        static readonly Dictionary<string, Stack<GameObject>> Free = new();
        static Transform _root;

        public static int CreatedCount { get; private set; }
        public static int ReusedCount { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Free.Clear();
            _root = null;
            CreatedCount = ReusedCount = 0;
        }

        static Transform Root
        {
            get
            {
                if (_root == null) _root = new GameObject("[Pool]").transform;
                return _root;
            }
        }

        /// <summary>Takes an inactive object of this key from the pool (or builds a new one) and activates it.</summary>
        public static GameObject Get(string key, Func<GameObject> factory, Vector3 position, Quaternion rotation)
        {
            GameObject go = null;
            if (Free.TryGetValue(key, out var stack))
                while (stack.Count > 0 && go == null) go = stack.Pop(); // skip objects destroyed with their scene

            if (go == null)
            {
                go = factory();
                var tag = go.GetComponent<PooledObject>();
                if (tag == null) tag = go.AddComponent<PooledObject>();
                tag.Key = key;
                CreatedCount++;
            }
            else ReusedCount++;

            go.transform.SetParent(Root, false);
            go.transform.SetPositionAndRotation(position, rotation);
            go.SetActive(true);
            go.GetComponent<PooledObject>().OnTakenFromPool();
            return go;
        }

        /// <summary>Gives the object back to its pool, now or after <paramref name="delay"/> seconds.</summary>
        public static void Release(GameObject go, float delay = 0f)
        {
            if (go == null) return;
            var tag = go.GetComponent<PooledObject>();
            if (tag == null)
            {
                UnityEngine.Object.Destroy(go, delay);
                return;
            }
            if (delay > 0f)
            {
                tag.ReleaseAfter(delay);
                return;
            }
            ReleaseNow(tag);
        }

        internal static void ReleaseNow(PooledObject tag)
        {
            if (tag == null || !tag.gameObject.activeSelf) return;
            tag.gameObject.SetActive(false);
            if (!Free.TryGetValue(tag.Key, out var stack)) Free[tag.Key] = stack = new Stack<GameObject>();
            stack.Push(tag.gameObject);
        }
    }

    /// <summary>Added on every pooled object: remembers its key and handles delayed release.</summary>
    public class PooledObject : MonoBehaviour
    {
        public string Key { get; set; }
        float _releaseAt = -1f;

        public event Action TakenFromPool;

        internal void OnTakenFromPool()
        {
            _releaseAt = -1f;
            TakenFromPool?.Invoke();
        }

        internal void ReleaseAfter(float delay) => _releaseAt = Time.time + delay;

        void Update()
        {
            if (_releaseAt >= 0f && Time.time >= _releaseAt) SimplePool.ReleaseNow(this);
        }
    }
}
