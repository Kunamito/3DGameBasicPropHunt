using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    [Serializable]
    public class AIDifficultyPreset
    {
        public string label = "Normal";

        [Header("Hunters: senses")]
        public float viewRangeMultiplier = 1f;
        public float viewAngleMultiplier = 1f;
        public float hearingMultiplier = 1f;
        public float reactionTime = 0.35f;
        public float suspicionBonus = 0f;
        public float anomalyWeight = 0.45f;

        [Header("Hunters: weapon")]
        public float aimTime = 0.7f;
        public float hitChanceMultiplier = 1f;
        public float fireCooldownMultiplier = 1f;
        public float chaseSpeedMultiplier = 1f;

        [Header("Hunters: memory")]
        public float searchMemorySeconds = 70f;
        public float recheckSeconds = 30f;

        [Header("Props")]
        public float panicDistanceMultiplier = 1f;
        public float fleeSpeedMultiplier = 1f;
        public float noiseReactionMultiplier = 1f;
        public float decoyTauntMultiplier = 1f;
    }

    public static class AIDifficulty
    {
        const string PrefKey = "PropHunt.AIDifficulty";

        static AIDifficultyTable _table;
        static int _index = -1;

        public static event Action Changed;

        public static AIDifficultyTable Table
        {
            get
            {
                if (_table == null) _table = AIDifficultyTable.LoadOrCreate();
                return _table;
            }
        }

        public static int Count => Table.presets.Count;

        public static int Index
        {
            get
            {
                if (_index < 0) _index = Mathf.Clamp(PlayerPrefs.GetInt(PrefKey, Table.defaultIndex), 0, Count - 1);
                return _index;
            }
            set
            {
                int clamped = Mathf.Clamp(value, 0, Count - 1);
                if (clamped == _index) return;
                _index = clamped;
                PlayerPrefs.SetInt(PrefKey, clamped);
                Changed?.Invoke();
            }
        }

        public static AIDifficultyPreset Current => Table.Get(Index);

        public static void Reload()
        {
            _table = null;
            _index = -1;
        }
    }
}
