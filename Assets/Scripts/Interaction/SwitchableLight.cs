using PropHunt.Net;
using Unity.Netcode;
using UnityEngine;

namespace PropHunt.Interaction
{
    /// <summary>
    /// Light you can turn on / off with E. Same pattern as Door: the host owns the on/off
    /// state (replicated, late joiners get it), offline works without a network session.
    /// Switching off disables the Point Light AND cancels the emissive glow of the fixture.
    /// </summary>
    public class SwitchableLight : Interactable
    {
        [Header("Light")]
        public Light lightSource;
        [Tooltip("Brightness of this light when it is on.")]
        [Range(0f, 100f)] public float brightness = 8f;
        public Color onColor = new Color(1f, 0.82f, 0.55f, 1f);
        public bool startOn = true;

        readonly NetworkVariable<bool> _netOn = new NetworkVariable<bool>(false);
        static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        Renderer[] _lightRenderers;
        MaterialPropertyBlock _lightBlock;
        Color _emissionOn = Color.black;

        bool _localOn;
        bool _applied;

        bool IsOn => IsSpawned ? _netOn.Value : _localOn;

        public override string Prompt => IsOn ? "Turn off light" : "Turn on light";
        public override bool CanInteract(PlayerInteractor interactor) => true;

        protected override void Awake()
        {
            base.Awake();
            if (lightSource == null) lightSource = GetComponentInChildren<Light>(true);
            _localOn = startOn;
            _netOn.OnValueChanged += OnNetworkState;

            _lightBlock = new MaterialPropertyBlock();
            _lightRenderers = GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in _lightRenderers)
            {
                Material mat = renderer.sharedMaterial;
                if (mat != null && mat.HasProperty(EmissionColorId))
                {
                    _emissionOn = mat.GetColor(EmissionColorId);
                    break;
                }
            }
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (IsServer) _netOn.Value = startOn;
        }

        void OnDestroy()
        {
            _netOn.OnValueChanged -= OnNetworkState;
        }

        void OnNetworkState(bool previous, bool current)
        {
            Apply();
        }

        public override void SetHighlighted(bool on)
        {
            base.SetHighlighted(on);
            if (!on) ApplyEmission();
        }

        public override void Interact(PlayerInteractor interactor)
        {
            if (IsSpawned) ToggleOnServerRpc();
            else
            {
                _localOn = !_localOn;
                Apply();
            }
        }

        /// <summary>Turns the light on/off from code or an event (host decides when networked).</summary>
        public void Toggle()
        {
            if (IsSpawned)
            {
                if (IsServer) _netOn.Value = !_netOn.Value;
            }
            else
            {
                _localOn = !_localOn;
                Apply();
            }
        }

        [Rpc(SendTo.Server)]
        void ToggleOnServerRpc(RpcParams rpcParams = default)
        {
            if (!SenderInRange(rpcParams)) return;
            _netOn.Value = !_netOn.Value;
        }

        void Update()
        {
            if (_applied != IsOn) Apply();
        }

        void Apply()
        {
            _applied = IsOn;
            if (lightSource != null)
            {
                lightSource.enabled = _applied;
                lightSource.intensity = _applied ? brightness : 0f;
                lightSource.color = onColor;
            }
            ApplyEmission();
        }

        void ApplyEmission()
        {
            if (_lightRenderers == null || _lightBlock == null) return;
            Color emission = IsOn ? _emissionOn : Color.black;
            foreach (Renderer renderer in _lightRenderers)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(_lightBlock);
                _lightBlock.SetColor(EmissionColorId, emission);
                renderer.SetPropertyBlock(_lightBlock);
            }
        }
    }
}
