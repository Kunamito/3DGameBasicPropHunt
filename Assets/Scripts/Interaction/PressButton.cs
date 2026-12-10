using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Button that fires a UnityEvent (wire anything in the inspector).
    /// Online: the press is a request, the host runs the event (so the gate opens once, for everybody)
    /// and tells every player to play the press feedback.
    /// </summary>
    public class PressButton : Interactable
    {
        public UnityEvent onPressed = new UnityEvent();
        public Transform buttonCap;
        float _pressAnim;

        public override void Interact(PlayerInteractor interactor)
        {
            if (IsSpawned) PressRpc();
            else
            {
                onPressed.Invoke();
                PlayFeedback();
            }
        }

        [Rpc(SendTo.Server)]
        void PressRpc(RpcParams rpcParams = default)
        {
            if (!SenderInRange(rpcParams)) return;
            onPressed.Invoke();   // runs on the host only: state changes are made by the authority
            FeedbackRpc();
        }

        [Rpc(SendTo.Everyone)]
        void FeedbackRpc()
        {
            PlayFeedback();
        }

        void PlayFeedback()
        {
            _pressAnim = 1f;
            Ui.PlayerDebugHUD.ShowMessage("Button pressed!");
        }

        void Update()
        {
            if (buttonCap == null) return;
            _pressAnim = Mathf.MoveTowards(_pressAnim, 0f, Time.deltaTime * 4f);
            buttonCap.localPosition = new Vector3(0f, 0.5f - _pressAnim * 0.3f, 0f);
        }
    }
}
