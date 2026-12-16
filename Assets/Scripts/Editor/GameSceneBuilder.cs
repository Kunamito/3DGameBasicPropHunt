#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using PropHunt.Core;
using PropHunt.Grenades;
using PropHunt.Hunt;
using PropHunt.Interaction;
using PropHunt.Net;
using PropHunt.World;
using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace PropHunt.NetEditor
{
    /// <summary>
    /// "PropHunt > Build Game Scene" (safe to run again):
    ///  1. Merges the house / terrain scene (BetaTesttWithHouse: terrain, house, day-night, post FX + the old level and
    ///     the gameplay setup) into Assets/Scenes/Game.unity, without the duplicated GameManager / HUD.
    ///  2. Generates the assets of the new features: grenade definitions (ScriptableObjects), base grenade prefab
    ///     + one prefab variant per grenade type, TV prefab, particle material.
    ///  3. Makes the scene network ready (interactables, game manager, spawn points), keeps the scene Player for
    ///     direct offline tests (it removes itself in a network game) and places the TV.
    ///  4. Boot scene loads "Game", build settings updated.
    /// </summary>
    public static class GameSceneBuilder
    {
        const string SourceScene = "Assets/Scenes/BetaTesttWithHouse.unity";
        const string GameScene = "Assets/Scenes/Game.unity";
        const string GameSceneName = "Game";
        const string BootScene = "Assets/Scenes/Boot.unity";
        const string MenuScene = "Assets/Scenes/MainMenu.unity";

        const string PrefabFolder = "Assets/PropHunt/Prefabs";
        const string GrenadePrefabFolder = "Assets/PropHunt/Prefabs/Grenades";
        const string MaterialFolder = "Assets/PropHunt/Materials";
        const string ResourcesFolder = "Assets/Resources/PropHunt";
        const string GrenadeDataFolder = "Assets/Resources/PropHunt/Grenades";
        const string TvPrefabPath = "Assets/PropHunt/Prefabs/SecurityTV.prefab";

        [MenuItem("PropHunt/Build Game Scene (House + Gameplay)")]
        public static void Build()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
            {
                Debug.LogError("[PropHunt] Exit Play Mode first.");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null)
            {
                Debug.LogError("[PropHunt] Source scene not found: " + SourceScene);
                return;
            }
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(GameScene) != null &&
                !EditorUtility.DisplayDialog("Build Game Scene",
                    GameScene + " already exists. Rebuild it from " + SourceScene + "? (changes made in Game.unity are lost)",
                    "Rebuild", "Cancel"))
                return;

            BuildAssets();

            AssetDatabase.DeleteAsset(GameScene);
            if (!AssetDatabase.CopyAsset(SourceScene, GameScene))
            {
                Debug.LogError("[PropHunt] Could not copy " + SourceScene);
                return;
            }

            var scene = EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
            RemoveDuplicates();
            RemoveOldTestLevel();
            var player = FindScenePlayer();
            if (player != null && player.GetComponent<OfflineOnly>() == null) player.AddComponent<OfflineOnly>();
            MakeNetworkReady(player);
            PlaceTv(player);
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);

            PointBootToGame();
            UpdateBuildSettings();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(GameScene, OpenSceneMode.Single);
            Debug.Log("[PropHunt] Game scene built: " + GameScene + ". Press Play here (offline with bots) or from Boot (menu / online).");
        }

        [MenuItem("PropHunt/Generate Grenade + TV Assets")]
        public static void BuildAssets()
        {
            EnsureFolder(PrefabFolder);
            EnsureFolder(GrenadePrefabFolder);
            EnsureFolder(MaterialFolder);
            EnsureFolder(ResourcesFolder);
            EnsureFolder(GrenadeDataFolder);

            // Particle material in Resources: the URP particle shader is then included in builds
            string fxPath = ResourcesFolder + "/FxParticle.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(fxPath) == null)
                AssetDatabase.CreateAsset(FxLibrary.CreateParticleMaterial(), fxPath);

            // Outline material made from the Shader Graph (skill 39)
            const string outlineGraph = ResourcesFolder + "/Shaders/SG_Outline.shadergraph";
            const string outlineMat = ResourcesFolder + "/Shaders/M_Outline.mat";
            var outlineShader = AssetDatabase.LoadAssetAtPath<Shader>(outlineGraph);
            if (outlineShader != null && AssetDatabase.LoadAssetAtPath<Material>(outlineMat) == null)
                AssetDatabase.CreateAsset(new Material(outlineShader), outlineMat);

            BuildGrenades();
            BuildTvPrefab();
            GameAudioSetup.CreateMixer();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        // ------------------------------------------------------------------ grenades: base prefab + variants (skill 1)

        static void BuildGrenades()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var baseMat = SaveMaterial(MaterialFolder + "/Grenade_Body.mat", lit, new Color(0.25f, 0.27f, 0.3f), Color.black);
            var metal = SaveMaterial(MaterialFolder + "/Grenade_Metal.mat", lit, new Color(0.7f, 0.7f, 0.72f), Color.black);

            // Base prefab: body + cap + pin, with the projectile script
            string basePath = GrenadePrefabFolder + "/Grenade_Base.prefab";
            var root = new GameObject("Grenade_Base");
            var body = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            body.name = "Body";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            body.transform.localScale = new Vector3(0.18f, 0.22f, 0.18f);
            body.GetComponent<Renderer>().sharedMaterial = baseMat;
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "Cap";
            Object.DestroyImmediate(cap.GetComponent<Collider>());
            cap.transform.SetParent(root.transform, false);
            cap.transform.localPosition = new Vector3(0f, 0.12f, 0f);
            cap.transform.localScale = new Vector3(0.07f, 0.025f, 0.07f);
            cap.GetComponent<Renderer>().sharedMaterial = metal;
            var pin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            pin.name = "Pin";
            Object.DestroyImmediate(pin.GetComponent<Collider>());
            pin.transform.SetParent(root.transform, false);
            pin.transform.localPosition = new Vector3(0.05f, 0.12f, 0f);
            pin.transform.localScale = new Vector3(0.06f, 0.012f, 0.012f);
            pin.GetComponent<Renderer>().sharedMaterial = metal;
            root.AddComponent<GrenadeProjectile>();
            var basePrefab = PrefabUtility.SaveAsPrefabAsset(root, basePath);
            Object.DestroyImmediate(root);

            foreach (var def in GrenadeDefinition.Defaults())
            {
                // Variant: same structure, own colour (emissive so it is visible in the dark) and type
                var mat = SaveMaterial(MaterialFolder + "/Grenade_" + def.type + ".mat", lit, def.color, def.color * 0.6f);
                var instance = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab);
                instance.name = "Grenade_" + def.type;
                instance.transform.Find("Body").GetComponent<Renderer>().sharedMaterial = mat;
                instance.GetComponent<GrenadeProjectile>().type = def.type;
                if (def.type == GrenadeType.Smoke) instance.transform.Find("Body").localScale = new Vector3(0.16f, 0.28f, 0.16f);
                if (def.type == GrenadeType.Decoy) instance.transform.Find("Body").localScale = new Vector3(0.2f, 0.2f, 0.2f);
                var variant = PrefabUtility.SaveAsPrefabAsset(instance, GrenadePrefabFolder + "/Grenade_" + def.type + ".prefab");
                Object.DestroyImmediate(instance);

                // Data asset pointing to the variant (keeps tuned values when it already exists)
                string dataPath = GrenadeDataFolder + "/Grenade_" + def.type + ".asset";
                var existing = AssetDatabase.LoadAssetAtPath<GrenadeDefinition>(dataPath);
                if (existing == null)
                {
                    def.prefab = variant;
                    AssetDatabase.CreateAsset(def, dataPath);
                }
                else
                {
                    existing.prefab = variant;
                    EditorUtility.SetDirty(existing);
                    Object.DestroyImmediate(def);
                }
            }
        }

        static Material SaveMaterial(string path, Shader shader, Color color, Color emission)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool create = mat == null;
            if (create) mat = new Material(shader);
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", 0.55f);
            if (emission.maxColorComponent > 0.01f)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            if (create) AssetDatabase.CreateAsset(mat, path);
            else EditorUtility.SetDirty(mat);
            return mat;
        }

        // ------------------------------------------------------------------ TV prefab (skill 24)

        static void BuildTvPrefab()
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            var frameMat = SaveMaterial(MaterialFolder + "/TV_Frame.mat", lit, new Color(0.08f, 0.08f, 0.09f), Color.black);
            string screenPath = MaterialFolder + "/TV_Screen.mat";
            var screenMat = AssetDatabase.LoadAssetAtPath<Material>(screenPath);
            if (screenMat == null)
            {
                screenMat = SecurityTv.CreateScreenMaterial(lit);
                AssetDatabase.CreateAsset(screenMat, screenPath);
            }

            var root = new GameObject("SecurityTV");
            SecurityTv.BuildVisuals(root, frameMat, screenMat, out Renderer screen, out TextMesh label);
            var tv = root.AddComponent<SecurityTv>();
            tv.screen = screen;
            tv.label = label;
            PrefabUtility.SaveAsPrefabAsset(root, TvPrefabPath);
            Object.DestroyImmediate(root);
        }

        // ------------------------------------------------------------------ scene merge

        static void RemoveDuplicates()
        {
            // The house scene got a second PropHuntGameManager and a second HUD: keep the original setup ones
            var managers = Object.FindObjectsByType<PropHuntGameManager>(FindObjectsInactive.Include);
            if (managers.Length > 1)
            {
                // The original one owns the bots (PropHunt object, bots as children)
                PropHuntGameManager keep = managers[0];
                int best = -1;
                foreach (var m in managers)
                {
                    int score = (m.hunterBot != null && m.hunterBot.transform.IsChildOf(m.transform) ? 4 : 0)
                                + (m.transform.childCount > 0 ? 2 : 0) + (m.navSurface != null ? 1 : 0);
                    if (score > best) { best = score; keep = m; }
                }
                foreach (var m in managers)
                {
                    if (m == keep) continue;
                    Debug.Log("[PropHunt] Removing duplicated game manager on '" + m.name + "'");
                    if (m.transform.childCount == 0 && m.transform.parent == null) Object.DestroyImmediate(m.gameObject);
                    else Object.DestroyImmediate(m);
                }
            }

            var player = FindScenePlayer();
            if (player != null && player.GetComponent<PropHunt.Ui.PropHuntHUD>() != null)
            {
                foreach (var hud in Object.FindObjectsByType<PropHunt.Ui.PropHuntHUD>(FindObjectsInactive.Include))
                {
                    if (hud.gameObject == player) continue;
                    Debug.Log("[PropHunt] Removing duplicated HUD '" + hud.name + "'");
                    var go = hud.gameObject;
                    var parent = go.transform.parent;
                    Object.DestroyImmediate(go);
                    // Empty "HUD" container left behind
                    if (parent != null && parent.parent == null && parent.childCount == 0 && parent.GetComponents<Component>().Length == 1)
                        Object.DestroyImmediate(parent.gameObject);
                }
            }
        }

        // ------------------------------------------------------------------ old test level

        const string OldPropFolder = "Assets/PropHunt/Props/";

        [MenuItem("PropHunt/Remove Old Test Level (open scene)")]
        public static void RemoveOldTestLevelMenu()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            var scene = EditorSceneManager.GetActiveScene();
            RemoveOldTestLevel();
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene);
        }

        /// <summary>
        /// Removes what comes from the first test scene: the "Level" course (ramps, platforms, tunnel, pool,
        /// climb wall, test doors) and the primitive props (plants, barrels, balls...) of Assets/PropHunt/Props.
        /// The physics pickups (crates + ball) are kept and moved next to the player spawn.
        /// </summary>
        static void RemoveOldTestLevel()
        {
            var scene = EditorSceneManager.GetActiveScene();
            var player = FindScenePlayer();
            Transform pickups = null;
            int removed = 0;

            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.name != "Level") continue;
                pickups = root.transform.Find("Pickups");
                if (pickups != null)
                {
                    pickups.SetParent(null, true);
                    pickups.name = "Pickups";
                }
                Object.DestroyImmediate(root);
                removed++;
            }

            var oldProps = new List<GameObject>();
            foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                var go = t.gameObject;
                if (!PrefabUtility.IsAnyPrefabInstanceRoot(go)) continue;
                var source = PrefabUtility.GetCorrespondingObjectFromOriginalSource(go);
                string path = source != null ? AssetDatabase.GetAssetPath(source) : null;
                if (path != null && path.StartsWith(OldPropFolder)) oldProps.Add(go);
            }
            foreach (var go in oldProps)
                if (go != null) Object.DestroyImmediate(go);
            removed += oldProps.Count;

            Physics.SyncTransforms();
            if (pickups != null && player != null)
            {
                // In a row, 3 m to the right of the spawn, on the ground
                Vector3 right = player.transform.right, fwd = player.transform.forward;
                int i = 0;
                foreach (Transform p in pickups)
                {
                    Vector3 pos = player.transform.position + right * 3f + fwd * (i * 1.2f - 2f);
                    if (Physics.Raycast(pos + Vector3.up * 20f, Vector3.down, out RaycastHit hit, 60f, ~0, QueryTriggerInteraction.Ignore))
                        pos = hit.point + Vector3.up * 0.6f;
                    p.position = pos;
                    i++;
                }
            }
            Debug.Log($"[PropHunt] Old test level removed ({removed} objects: Level + {oldProps.Count} primitive props).");
        }

        static GameObject FindScenePlayer()
        {
            var controller = Object.FindAnyObjectByType<PropHunt.Player.PlayerController>(FindObjectsInactive.Include);
            return controller != null ? controller.gameObject : null;
        }

        static void MakeNetworkReady(GameObject player)
        {
            foreach (var it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Include))
            {
                var go = it.gameObject;
                if (!go.TryGetComponent<NetworkObject>(out _)) go.AddComponent<NetworkObject>();
                if (it is PhysicsPickup)
                {
                    if (!go.TryGetComponent<NetworkTransform>(out var nt)) nt = go.AddComponent<NetworkTransform>();
                    nt.AuthorityMode = NetworkTransform.AuthorityModes.Server;
                    nt.Interpolate = true;
                    nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
                    if (!go.TryGetComponent<NetworkRigidbody>(out _)) go.AddComponent<NetworkRigidbody>();
                }
            }

            var gameManager = Object.FindAnyObjectByType<PropHuntGameManager>(FindObjectsInactive.Include);
            if (gameManager != null)
            {
                var managerObject = gameManager.gameObject;
                if (!managerObject.TryGetComponent<NetworkObject>(out _)) managerObject.AddComponent<NetworkObject>();
                if (!managerObject.TryGetComponent<PropHuntNetGame>(out _)) managerObject.AddComponent<PropHuntNetGame>();
            }

            if (Object.FindObjectsByType<PlayerSpawnPoint>(FindObjectsInactive.Include).Length == 0)
            {
                Vector3 center = player != null ? player.transform.position : Vector3.zero;
                var root = new GameObject("SpawnPoints");
                const int count = 8;
                for (int i = 0; i < count; i++)
                {
                    float a = i * Mathf.PI * 2f / count;
                    var p = new GameObject("Spawn_" + i);
                    p.transform.SetParent(root.transform, false);
                    p.transform.position = center + new Vector3(Mathf.Sin(a) * 2f, 0.05f, Mathf.Cos(a) * 2f);
                    if (player != null) p.transform.rotation = player.transform.rotation;
                    p.AddComponent<PlayerSpawnPoint>();
                }
            }
        }

        static void PlaceTv(GameObject player)
        {
            foreach (var existing in Object.FindObjectsByType<SecurityTv>(FindObjectsInactive.Include))
                Object.DestroyImmediate(existing.gameObject);

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(TvPrefabPath);
            if (prefab == null) return;
            var tv = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            tv.name = "Security TV";

            Physics.SyncTransforms();
            // In front of the player spawn, facing it, against the first wall if there is one
            Vector3 origin = player != null ? player.transform.position : Vector3.zero;
            Vector3 forward = player != null ? Vector3.ProjectOnPlane(player.transform.forward, Vector3.up).normalized : Vector3.forward;
            if (forward.sqrMagnitude < 0.1f) forward = Vector3.forward;
            Vector3 eye = origin + Vector3.up * 1.6f;
            float dist = 6f;
            if (Physics.Raycast(eye, forward, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                dist = Mathf.Max(2f, hit.distance - 0.3f);
            Vector3 pos = eye + forward * dist + Vector3.up * 0.4f;
            tv.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(-forward, Vector3.up));

            // Stand down to the ground
            float ground = origin.y;
            if (Physics.Raycast(pos + forward * 0.2f, Vector3.down, out RaycastHit down, 10f, ~0, QueryTriggerInteraction.Ignore))
                ground = down.point.y;
            float bottom = pos.y - 0.5f;
            if (bottom - ground > 0.05f)
            {
                var stand = GameObject.CreatePrimitive(PrimitiveType.Cube);
                stand.name = "Stand";
                stand.transform.SetParent(tv.transform, false);
                stand.transform.localScale = new Vector3(0.12f, bottom - ground, 0.12f);
                stand.transform.position = new Vector3(pos.x, (bottom + ground) * 0.5f, pos.z) + tv.transform.forward * -0.05f;
                var frame = tv.transform.Find("Frame");
                if (frame != null) stand.GetComponent<Renderer>().sharedMaterial = frame.GetComponent<Renderer>().sharedMaterial;
            }
            Debug.Log("[PropHunt] TV placed at " + pos + " (move it freely in the scene).", tv);
        }

        // ------------------------------------------------------------------ boot + build settings

        static void PointBootToGame()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(BootScene) == null) return;
            var boot = EditorSceneManager.OpenScene(BootScene, OpenSceneMode.Single);
            var manager = Object.FindAnyObjectByType<MultiplayerManager>(FindObjectsInactive.Include);
            if (manager != null)
            {
                var so = new SerializedObject(manager);
                so.FindProperty("gameScene").stringValue = GameSceneName;
                so.ApplyModifiedPropertiesWithoutUndo();
                EditorSceneManager.MarkSceneDirty(boot);
                EditorSceneManager.SaveScene(boot);
            }
        }

        static void UpdateBuildSettings()
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            scenes.RemoveAll(s => s.path == BootScene || s.path == MenuScene || s.path == GameScene);
            int index = 0;
            if (File.Exists(BootScene)) scenes.Insert(index++, new EditorBuildSettingsScene(BootScene, true));
            if (File.Exists(MenuScene)) scenes.Insert(index++, new EditorBuildSettingsScene(MenuScene, true));
            scenes.Insert(index, new EditorBuildSettingsScene(GameScene, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int i = path.LastIndexOf('/');
            string parent = path.Substring(0, i);
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(i + 1));
        }
    }
}
#endif
