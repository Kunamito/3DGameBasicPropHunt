using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Net
{
    /// <summary>
    /// Put on the Player placed in the game scene: it is used when the scene is played directly (offline test).
    /// When the scene is loaded by a network game (host, client or solo from the menu), the players are
    /// spawned from the network prefab instead, so this one removes itself before anything binds to it.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class OfflineOnly : MonoBehaviour
    {
        void Awake()
        {
            var nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return;
            gameObject.SetActive(false);
            Destroy(gameObject);
        }
    }
}
