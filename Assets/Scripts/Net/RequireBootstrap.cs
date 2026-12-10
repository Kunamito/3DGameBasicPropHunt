using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.Net
{
    /// <summary>
    /// Put in a game scene. If the scene is played directly (no NetworkManager yet),
    /// it goes through the Boot scene first so the player can host or join.
    /// </summary>
    public class RequireBootstrap : MonoBehaviour
    {
        public string bootScene = "Boot";

        void Awake()
        {
            if (NetworkManager.Singleton == null) SceneManager.LoadScene(bootScene);
        }
    }
}
