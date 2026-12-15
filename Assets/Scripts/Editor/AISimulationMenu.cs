#if UNITY_EDITOR
using System.IO;
using PropHunt.Hunt;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PropHunt.AIEditor
{
    [InitializeOnLoad]
    public static class AISimulationMenu
    {
        const string SceneKey = "PropHunt.AISim.PreviousScene";
        const string ActiveKey = "PropHunt.AISim.Active";

        static AISimulationMenu()
        {
            EditorApplication.playModeStateChanged += OnPlayMode;
            EditorApplication.delayCall += EnsureTable;
        }

        [MenuItem("PropHunt/AI/Run Simulation")]
        static void Run() => Launch(false);

        [MenuItem("PropHunt/AI/Run Demo")]
        static void RunDemo() => Launch(true);

        static void Launch(bool demo)
        {
            if (EditorApplication.isPlaying || EditorApplication.isPlayingOrWillChangePlaymode)
            {
                EditorUtility.DisplayDialog("AI Simulation", "Exit Play Mode first.", "OK");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            SessionState.SetString(SceneKey, SceneManager.GetActiveScene().path);
            SessionState.SetBool(ActiveKey, true);

            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var runner = new GameObject("AI Simulation").AddComponent<AISimulationRunner>();
            if (demo) runner.ConfigureDemo();
            EditorApplication.isPlaying = true;
        }

        [MenuItem("PropHunt/AI/Open Last Simulation Report")]
        static void OpenReport()
        {
            string path = AISimulationRunner.ReportPath;
            if (!File.Exists(path))
            {
                EditorUtility.DisplayDialog("AI Simulation", "No report yet. Run PropHunt > AI > Run Simulation.", "OK");
                return;
            }
            EditorUtility.OpenWithDefaultApp(path);
        }

        [MenuItem("PropHunt/AI/Select Difficulty Table")]
        static void SelectTable()
        {
            EnsureTable();
            var table = AssetDatabase.LoadAssetAtPath<AIDifficultyTable>(AIDifficultyTable.AssetPath);
            if (table == null) return;
            Selection.activeObject = table;
            EditorGUIUtility.PingObject(table);
        }

        static void OnPlayMode(PlayModeStateChange state)
        {
            if (state != PlayModeStateChange.EnteredEditMode) return;
            if (!SessionState.GetBool(ActiveKey, false)) return;

            SessionState.SetBool(ActiveKey, false);
            string previous = SessionState.GetString(SceneKey, "");
            if (!string.IsNullOrEmpty(previous) && File.Exists(previous))
                EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }

        static void EnsureTable()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            if (AssetDatabase.LoadAssetAtPath<AIDifficultyTable>(AIDifficultyTable.AssetPath) != null) return;

            Directory.CreateDirectory(Path.GetDirectoryName(AIDifficultyTable.AssetPath));
            var table = ScriptableObject.CreateInstance<AIDifficultyTable>();
            table.presets = AIDifficultyTable.CreateDefaultPresets();
            AssetDatabase.CreateAsset(table, AIDifficultyTable.AssetPath);
            AssetDatabase.SaveAssets();
            AIDifficulty.Reload();
        }
    }
}
#endif
