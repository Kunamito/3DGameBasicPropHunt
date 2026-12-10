using PropHunt.Player;
using UnityEngine;
using UnityEngine.Events;

namespace PropHunt.Interaction
{
    /// <summary>Trigger volume reacting when the player enters / leaves it.</summary>
    [RequireComponent(typeof(Collider))]
    public class TriggerZone : MonoBehaviour
    {
        public string enterMessage = "Entered zone";
        public UnityEvent onEnter = new UnityEvent();
        public UnityEvent onExit = new UnityEvent();

        void Reset() => GetComponent<Collider>().isTrigger = true;

        // Remote players' controllers are disabled (they are driven by the network), so only our own avatar counts here.
        static bool IsLocalPlayer(Collider other)
        {
            var pc = other.GetComponentInParent<PlayerController>();
            return pc != null && pc.enabled;
        }

        void OnTriggerEnter(Collider other)
        {
            if (!IsLocalPlayer(other)) return;
            if (!string.IsNullOrEmpty(enterMessage)) Ui.PlayerDebugHUD.ShowMessage(enterMessage);
            onEnter.Invoke();
        }

        void OnTriggerExit(Collider other)
        {
            if (!IsLocalPlayer(other)) return;
            onExit.Invoke();
        }
    }
}
