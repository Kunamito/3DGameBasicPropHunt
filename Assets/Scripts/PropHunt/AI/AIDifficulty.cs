using System;
using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
    [Serializable]
    public class AIDifficultyPreset
    {
        public string label = "Normal";

        [Header("Chasseurs : sens")]
        public float viewRangeMultiplier = 1f;
        public float viewAngleMultiplier = 1f;
        public float hearingMultiplier = 1f;
        public float reactionTime = 0.35f;
        public float suspicionBonus = 0f;
        public float anomalyWeight = 0.45f;

        [Header("Chasseurs : arme")]
        public float aimTime = 0.7f;
        public float hitChanceMultiplier = 1f;
        public float fireCooldownMultiplier = 1f;
        public float chaseSpeedMultiplier = 1f;

        [Header("Chasseurs : mémoire")]
        public float searchMemorySeconds = 70f;
        public float recheckSeconds = 30f;

        [Header("Props")]
        public float panicDistanceMultiplier = 1f;
        public float fleeSpeedMultiplier = 1f;
        public float noiseReactionMultiplier = 1f;
        public float decoyTauntMultiplier = 1f;
    }

    [CreateAssetMenu(menuName = "PropHunt/AI Difficulty Table", fileName = "AIDifficultyTable")]
    public class AIDifficultyTable : ScriptableObject
    {
        public const string ResourcePath = "PropHunt/AIDifficultyTable";
        public const string AssetPath = "Assets/Resources/PropHunt/AIDifficultyTable.asset";

        public List<AIDifficultyPreset> presets = new List<AIDifficultyPreset>();
        public int defaultIndex = 1;

        public AIDifficultyPreset Get(int index)
        {
            if (presets == null || presets.Count == 0) presets = CreateDefaultPresets();
            return presets[Mathf.Clamp(index, 0, presets.Count - 1)];
        }

        void Reset() => presets = CreateDefaultPresets();

        public static List<AIDifficultyPreset> CreateDefaultPresets()
        {
            return new List<AIDifficultyPreset>
            {
                new AIDifficultyPreset
                {
                    label = "Facile",
                    viewRangeMultiplier = 0.75f,
                    viewAngleMultiplier = 0.85f,
                    hearingMultiplier = 0.7f,
                    reactionTime = 0.7f,
                    suspicionBonus = -0.1f,
                    anomalyWeight = 0.3f,
                    aimTime = 1.1f,
                    hitChanceMultiplier = 0.7f,
                    fireCooldownMultiplier = 1.3f,
                    chaseSpeedMultiplier = 0.9f,
                    searchMemorySeconds = 40f,
                    recheckSeconds = 45f,
                    panicDistanceMultiplier = 0.8f,
                    fleeSpeedMultiplier = 0.9f,
                    noiseReactionMultiplier = 0.8f,
                    decoyTauntMultiplier = 0.6f
                },
                new AIDifficultyPreset { label = "Normal" },
                new AIDifficultyPreset
                {
                    label = "Difficile",
                    viewRangeMultiplier = 1.2f,
                    viewAngleMultiplier = 1.1f,
                    hearingMultiplier = 1.25f,
                    reactionTime = 0.2f,
                    suspicionBonus = 0.1f,
                    anomalyWeight = 0.7f,
                    aimTime = 0.4f,
                    hitChanceMultiplier = 1.15f,
                    fireCooldownMultiplier = 0.85f,
                    chaseSpeedMultiplier = 1.1f,
                    searchMemorySeconds = 100f,
                    recheckSeconds = 18f,
                    panicDistanceMultiplier = 1.3f,
                    fleeSpeedMultiplier = 1.1f,
                    noiseReactionMultiplier = 1.3f,
                    decoyTauntMultiplier = 1.4f
                }
            };
        }

        public static AIDifficultyTable LoadOrCreate()
        {
            var table = Resources.Load<AIDifficultyTable>(ResourcePath);
            if (table == null) table = CreateInstance<AIDifficultyTable>();
            if (table.presets == null || table.presets.Count == 0) table.presets = CreateDefaultPresets();
            return table;
        }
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
