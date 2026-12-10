using System;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>Common interface of the player hunter and the AI hunter, used by the game manager and the HUD.</summary>
    public interface IHunter
    {
        Transform transform { get; }
        float Health { get; }
        float MaxHealth { get; }
        bool IsAlive { get; }
        bool CanShoot { get; set; }
        event Action Died;
        void ResetHunter();
    }
}
