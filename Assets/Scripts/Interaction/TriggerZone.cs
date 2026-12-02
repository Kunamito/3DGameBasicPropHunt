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

        void OnTriggerEnter(Collider other)
        {
            if (other.GetComponentInParent<PlayerController>() == null) return;
            if (!string.IsNullOrEmpty(enterMessage)) Ui.PlayerDebugHUD.ShowMessage(enterMessage);
            onEnter.Invoke();
        }

        void OnTriggerExit(Collider other)
        {
            if (other.GetComponentInParent<PlayerController>() == null) return;
            onExit.Invoke();
        }
    }
}
