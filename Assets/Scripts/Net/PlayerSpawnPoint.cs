using UnityEngine;

namespace PropHunt.Net
{
    /// <summary>Marks a place where a joining player can appear. The host picks one per player slot.</summary>
    public class PlayerSpawnPoint : MonoBehaviour
    {
        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.2f, 0.9f, 0.4f, 0.8f);
            Vector3 c = transform.position + Vector3.up * 0.9f;
            Gizmos.DrawWireSphere(c, 0.35f);
            Gizmos.DrawRay(c, transform.forward);
        }
    }
}
