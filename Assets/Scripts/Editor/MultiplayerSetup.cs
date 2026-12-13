#if UNITY_EDITOR
using System.Collections.Generic;
using PropHunt.Hunt;
using PropHunt.Interaction;
using PropHunt.Net;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PropHunt.NetEditor
{
    /// <summary>
    /// One-click multiplayer setup (safe to run again):
    ///  - turns the scene's Player into a network prefab (Assets/Prefabs/Player.prefab); players are spawned at runtime
    ///  - makes doors / buttons / pickups of the game scene networked, adds spawn points
    ///  - creates the Boot scene (NetworkManager + MultiplayerManager) and a MainMenu scene
    ///  - puts Boot, MainMenu and the game scene in the Build Settings
    /// </summary>
    public static class MultiplayerSetup
    {
        const string BootPath = "Assets/Scenes/Boot.unity";
        const string MenuPath = "Assets/Scenes/MainMenu.unity";
        const string GamePath = "Assets/Scenes/BetaTest.unity";
        const string PlayerPrefabPath = "Assets/Prefabs/Player.prefab";
        const string DefaultPrefabListPath = "Assets/DefaultNetworkPrefabs.asset";
        const string OwnPrefabListPath = "Assets/Prefabs/PropHuntNetworkPrefabs.asset";

        [MenuItem("PropHunt/Setup Multiplayer")]
        public static void Run()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PropHunt] Exit Play Mode before running the multiplayer setup.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            EnsureFolder("Assets/Prefabs");
            GameObject playerPrefab = SetupGameScene();
            if (playerPrefab == null) return;

            CreateMenuScene();
            CreateBootScene(playerPrefab);
            UpdateBuildSettings();
            PlayerSettings.runInBackground = true;

            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(BootPath, OpenSceneMode.Single);
            Debug.Log("[PropHunt] Multiplayer setup done. Press Play from the Boot scene (or from BetaTest, it redirects to Boot).");
        }

        // ---------------------------------------------------------------- game scene + player prefab

        static GameObject SetupGameScene()
        {
            var scene = EditorSceneManager.OpenScene(GamePath, OpenSceneMode.Single);

            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            GameObject scenePlayer = GameObject.Find("Player");
            if (scenePlayer != null)
            {
                ConfigurePlayer(scenePlayer);
                prefab = PrefabUtility.SaveAsPrefabAsset(scenePlayer, PlayerPrefabPath);
            }
            else if (prefab == null)
            {
                Debug.LogError("[PropHunt] No 'Player' object in " + GamePath + " and no " + PlayerPrefabPath + ".");
                return null;
            }
            // Players are spawned at runtime, one per connected client.
            if (scenePlayer != null) Object.DestroyImmediate(scenePlayer);

            foreach (var it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Include))
            {
                var go = it.gameObject;
                if (!go.TryGetComponent<NetworkObject>(out _)) go.AddComponent<NetworkObject>();

                if (it is PhysicsPickup)
                {
                    // Host simulates the body, clients get a kinematic replica.
                    if (!go.TryGetComponent<NetworkTransform>(out var nt)) nt = go.AddComponent<NetworkTransform>();
                    nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                    nt.Interpolate = true;
                    nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                    if (!go.TryGetComponent<NetworkRigidbody>(out _)) go.AddComponent<NetworkRigidbody>();
                }
            }

            var gameManager = Object.FindAnyObjectByType<PropHuntGameManager>();
            if (gameManager != null)
            {
                var managerObject = gameManager.gameObject;
                if (!managerObject.TryGetComponent<NetworkObject>(out _)) managerObject.AddComponent<NetworkObject>();
                if (!managerObject.TryGetComponent<PropHuntNetGame>(out _)) managerObject.AddComponent<PropHuntNetGame>();
            }

            if (Object.FindObjectsByType<PlayerSpawnPoint>().Length == 0)
            {
                var root = new GameObject("SpawnPoints");
                const int count = 8;
                for (int i = 0; i < count; i++)
                {
                    float a = i * Mathf.PI * 2f / count;
                    var p = new GameObject("Spawn_" + i);
                    p.transform.SetParent(root.transform, false);
                    p.transform.position = new Vector3(Mathf.Sin(a) * 2f, 0.05f, Mathf.Cos(a) * 2f);
                    p.AddComponent<PlayerSpawnPoint>();
                }
            }

            AddBootstrapGuard();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
            return prefab;
        }

        static void ConfigurePlayer(GameObject p)
        {
            if (!p.TryGetComponent<NetworkObject>(out _)) p.AddComponent<NetworkObject>();

            // The player drives its own character (instant response), the host and other players follow its transform.
            if (!p.TryGetComponent<NetworkTransform>(out var nt)) nt = p.AddComponent<NetworkTransform>();
            nt.AuthorityMode = NetworkTransform.AuthorityModes.Owner;
            nt.Interpolate = true;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.SyncRotAngleX = false;
            nt.SyncRotAngleZ = false;

            if (!p.TryGetComponent<NetworkPlayer>(out _)) p.AddComponent<NetworkPlayer>();
        }

        static void AddBootstrapGuard()
        {
            if (Object.FindAnyObjectByType<RequireBootstrap>() == null)
                new GameObject("Require Bootstrap").AddComponent<RequireBootstrap>();
        }

        // ---------------------------------------------------------------- menu + boot scenes

        static void CreateMenuScene()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            if (Camera.main != null)
            {
                Camera.main.clearFlags = CameraClearFlags.SolidColor;
                Camera.main.backgroundColor = new Color(0.10f, 0.12f, 0.16f);
            }
            AddBootstrapGuard();
            EditorSceneManager.SaveScene(scene, MenuPath);
        }

        static void CreateBootScene(GameObject playerPrefab)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            var go = new GameObject("Network");
            var nm = go.AddComponent<NetworkManager>();
            var utp = go.AddComponent<UnityTransport>();
            if (nm.NetworkConfig == null) nm.NetworkConfig = new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = utp;
            nm.NetworkConfig.PlayerPrefab = null;          // players are spawned by MultiplayerManager once the game scene is loaded
            nm.NetworkConfig.EnableSceneManagement = true; // the host loads the game scene for everybody
            nm.NetworkConfig.ConnectionApproval = false;

            // Player prefab must be registered on every machine.
            NetworkPrefabsList list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(DefaultPrefabListPath);
            if (list == null) list = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(OwnPrefabListPath);
            if (list == null)
            {
                list = ScriptableObject.CreateInstance<NetworkPrefabsList>();
                AssetDatabase.CreateAsset(list, OwnPrefabListPath);
            }
            if (!list.Contains(playerPrefab)) list.Add(new NetworkPrefab { Prefab = playerPrefab });
            EditorUtility.SetDirty(list);

            var lists = nm.NetworkConfig.Prefabs.NetworkPrefabsLists;
            if (lists == null) nm.NetworkConfig.Prefabs.NetworkPrefabsLists = lists = new List<NetworkPrefabsList>();
            if (!lists.Contains(list)) lists.Add(list);

            var manager = go.AddComponent<MultiplayerManager>();
            var so = new SerializedObject(manager);
            so.FindProperty("menuScene").stringValue = "MainMenu";
            so.FindProperty("gameScene").stringValue = "BetaTest";
            so.FindProperty("playerPrefab").objectReferenceValue = playerPrefab.GetComponent<NetworkObject>();
            so.ApplyModifiedPropertiesWithoutUndo();

            EditorSceneManager.SaveScene(scene, BootPath);
        }

        // ---------------------------------------------------------------- build settings

        static void UpdateBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == BootPath || s.path == MenuPath || s.path == GamePath);
            scenes.Insert(0, new EditorBuildSettingsScene(GamePath, true));
            scenes.Insert(0, new EditorBuildSettingsScene(MenuPath, true));
            scenes.Insert(0, new EditorBuildSettingsScene(BootPath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int i = path.LastIndexOf('/');
            AssetDatabase.CreateFolder(path.Substring(0, i), path.Substring(i + 1));
        }
    }
}
#endif
