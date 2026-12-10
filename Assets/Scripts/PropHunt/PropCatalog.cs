using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    [Serializable]
    public class PropEntry
    {
        public string displayName = "Prop";
        [Tooltip("Prefab used as the disguise. Its pivot should be at its base (on the ground).")]
        public GameObject prefab;
    }

    /// <summary>
    /// List of objects a hider can turn into. Create one with
    /// Assets > Create > PropHunt > Prop Catalog, or let "PropHunt > Setup Prop Hunt" generate it.
    /// </summary>
    [CreateAssetMenu(menuName = "PropHunt/Prop Catalog", fileName = "PropCatalog")]
    public class PropCatalog : ScriptableObject
    {
        public List<PropEntry> props = new();

        /// <summary>Random valid entry, avoiding <paramref name="exclude"/> when there is a choice.</summary>
        public PropEntry GetRandom(PropEntry exclude = null)
        {
            var valid = props.FindAll(p => p != null && p.prefab != null);
            if (valid.Count == 0) return null;
            if (valid.Count > 1 && exclude != null) valid.Remove(exclude);
            return valid[UnityEngine.Random.Range(0, valid.Count)];
        }
    }
}
