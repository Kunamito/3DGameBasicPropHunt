using UnityEngine;
using UnityEngine.Events;

namespace PropHunt.Interaction
{
    /// <summary>Button that fires a UnityEvent (wire anything in the inspector).</summary>
    public class PressButton : Interactable
    {
        public UnityEvent onPressed = new UnityEvent();
        public Transform buttonCap;
        float _pressAnim;

        public override void Interact(PlayerInteractor interactor)
        {
            onPressed.Invoke();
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
