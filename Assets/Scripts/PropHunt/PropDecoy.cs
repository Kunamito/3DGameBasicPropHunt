using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace PropHunt.Hunt
{
    /// <summary>
    /// Marks a real (decoy) prop of the level. Hiders like to hide next to them,
    /// and the hunter loses health when shooting one.
    /// </summary>
    public class PropDecoy : MonoBehaviour
    {
        public static readonly List<PropDecoy> All = new();

        PropSignature _signature;
        bool _signatureTried;
        bool _hasSignature;

        void Awake() => AddObstacle();

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public bool TryGetSignature(out PropSignature signature)
        {
            if (!_signatureTried)
            {
                _signatureTried = true;
                _hasSignature = PropSignature.TryCompute(transform, out _signature);
            }
            signature = _signature;
            return _hasSignature;
        }

        public float Radius => TryGetSignature(out PropSignature signature) ? signature.Radius : 0.5f;

        void AddObstacle()
        {
            if (GetComponent<NavMeshObstacle>() != null) return;
            if (!PropDisguise.TryGetLocalBounds(transform, out Bounds bounds)) return;

            Vector3 scale = transform.lossyScale;
            float marginX = scale.x > 0.01f ? 0.3f / scale.x : 0f;
            float marginZ = scale.z > 0.01f ? 0.3f / scale.z : 0f;

            var obstacle = gameObject.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = bounds.center;
            obstacle.size = new Vector3(bounds.size.x + marginX, bounds.size.y, bounds.size.z + marginZ);
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
        }
    }
}
