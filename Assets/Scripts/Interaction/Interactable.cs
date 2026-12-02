using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Base class for everything the player can interact with (feature 14).
    /// Needs a collider on this object or a child so the raycast / proximity check can find it.
    /// </summary>
    public abstract class Interactable : MonoBehaviour
    {
        [SerializeField] string prompt = "Interact";
        public Color highlightColor = new Color(1f, 0.85f, 0.2f);

        Renderer[] _renderers;
        MaterialPropertyBlock _block;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

        public virtual string Prompt => prompt;
        public virtual bool CanInteract(PlayerInteractor interactor) => true;
        public abstract void Interact(PlayerInteractor interactor);

        protected virtual void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>();
            _block = new MaterialPropertyBlock();
        }

        public void SetHighlighted(bool on)
        {
            if (_renderers == null) return;
            foreach (var r in _renderers)
            {
                if (r == null) continue;
                if (on)
                {
                    r.GetPropertyBlock(_block);
                    _block.SetColor(BaseColorId, highlightColor);
                    _block.SetColor(EmissionId, highlightColor * 0.4f);
                    r.SetPropertyBlock(_block);
                }
                else r.SetPropertyBlock(null);
            }
        }
    }
}
