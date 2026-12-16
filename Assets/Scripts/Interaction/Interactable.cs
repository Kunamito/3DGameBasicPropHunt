using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Base class for everything the player can interact with (feature 14).
    /// Needs a collider on this object or a child so the raycast / proximity check can find it.
    /// </summary>
    public abstract class Interactable : NetworkBehaviour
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

        /// <summary>
        /// Host-side check for requests coming from a client: the sender must be a spawned player standing close enough.
        /// Interactions are requests, the host validates and decides (one writer per value).
        /// </summary>
        protected bool SenderInRange(RpcParams rpcParams, float range = 8f)
            => NetworkPlayer.IsNear(rpcParams.Receive.SenderClientId, transform.position, range);

        protected virtual void Awake()
        {
            _renderers = GetComponentsInChildren<Renderer>();
            _block = new MaterialPropertyBlock();
        }

        public virtual void SetHighlighted(bool on)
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
