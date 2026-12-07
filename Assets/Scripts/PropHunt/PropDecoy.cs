using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Marks a real (decoy) prop of the level. Hiders like to hide next to them,
    /// and the hunter loses health when shooting one.
    /// </summary>
    public class PropDecoy : MonoBehaviour
    {
        public static readonly List<PropDecoy> All = new();

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);
    }
}
