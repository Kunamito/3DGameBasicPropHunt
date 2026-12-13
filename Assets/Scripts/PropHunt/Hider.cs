using System;
using UnityEngine;

namespace PropHunt.Hunt
{
    /// <summary>Health of a hider (prop). The hunter's shots go through <see cref="TakeDamage"/>.</summary>
    [DisallowMultipleComponent]
    public class Hider : MonoBehaviour
    {
        public float maxHealth = 100f;

        public float Health { get; private set; }
        public bool IsAlive => Health > 0f;
        public PropDisguise Disguise { get; private set; }

        public event Action<Hider, float> Damaged;
        public event Action<Hider> Eliminated;

        void Awake()
        {
            Disguise = GetComponent<PropDisguise>();
            Health = maxHealth;
        }

        public void ResetHider() => Health = maxHealth;

        public void ApplyNetworkHealth(float value)
        {
            float previous = Health;
            Health = Mathf.Clamp(value, 0f, maxHealth);
            if (Health >= previous) return;
            Damaged?.Invoke(this, previous - Health);
            if (Health <= 0f && previous > 0f) Eliminated?.Invoke(this);
        }

        public void TakeDamage(float amount)
        {
            if (!IsAlive || amount <= 0f) return;
            Health = Mathf.Max(0f, Health - amount);
            Damaged?.Invoke(this, amount);
            if (!IsAlive) Eliminated?.Invoke(this);
        }
    }
}
