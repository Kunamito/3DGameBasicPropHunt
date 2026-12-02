using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>Trigger collider in which the player swims. The surface is the top of the collider.</summary>
    [RequireComponent(typeof(Collider))]
    public class WaterVolume : MonoBehaviour
    {
        Collider _col;
        public float SurfaceY => (_col != null ? _col : _col = GetComponent<Collider>()).bounds.max.y;

        void Reset() => GetComponent<Collider>().isTrigger = true;
    }
}
