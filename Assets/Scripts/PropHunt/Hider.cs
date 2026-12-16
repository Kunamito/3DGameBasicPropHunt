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
        public float LastDamageTime { get; private set; } = float.NegativeInfinity;
        public bool IsExposed => Time.time < _exposedUntil;
        public bool IsAlive => Health > 0f;
        public PropDisguise Disguise { get; private set; }

        float _exposedUntil;

        public void Poke()
        {
            Expose(5f);
            Poked?.Invoke(this);
        }

        public void Expose(float seconds) => _exposedUntil = Mathf.Max(_exposedUntil, Time.time + seconds);

        public event Action<Hider> Poked;
        public event Action<Hider, float> Damaged;
        public event Action<Hider> Eliminated;
        /// <summary>Any hider eliminated (used by the round statistics).</summary>
        public static event Action<Hider> AnyEliminated;
        /// <summary>Name of the last hunter that damaged this hider.</summary>
        public string LastAttacker { get; private set; }

        void Awake()
        {
            Disguise = GetComponent<PropDisguise>();
            Health = maxHealth;
        }

        public void ResetHider()
        {
            Health = maxHealth;
            LastDamageTime = float.NegativeInfinity;
            _exposedUntil = 0f;
            LastAttacker = null;
        }

        public void ApplyNetworkHealth(float value)
        {
            float previous = Health;
            Health = Mathf.Clamp(value, 0f, maxHealth);
            if (Health >= previous) return;
            LastDamageTime = Time.time;
            Expose(8f);
            Damaged?.Invoke(this, previous - Health);
            if (Health <= 0f && previous > 0f)
            {
                Eliminated?.Invoke(this);
                AnyEliminated?.Invoke(this);
            }
        }

        public void TakeDamage(float amount, string attacker = null)
        {
            if (!IsAlive || amount <= 0f) return;
            if (!string.IsNullOrEmpty(attacker)) LastAttacker = attacker;
            Health = Mathf.Max(0f, Health - amount);
            LastDamageTime = Time.time;
            Expose(8f);
            Damaged?.Invoke(this, amount);
            if (!IsAlive)
            {
                Eliminated?.Invoke(this);
                AnyEliminated?.Invoke(this);
            }
        }
    }
}
