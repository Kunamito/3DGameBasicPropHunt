using System.Collections.Generic;
using UnityEngine;

namespace PropHunt.Hunt
{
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
                    label = "Easy",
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
                    label = "Hard",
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
}
