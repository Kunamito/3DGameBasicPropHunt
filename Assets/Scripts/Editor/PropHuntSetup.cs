#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using PropHunt.Hunt;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using PropHunt.Ui;
using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;
using Random = UnityEngine.Random;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Menu "PropHunt > Setup Prop Hunt In Open Scene": adds the Prop Hunt game mode to the scene
    /// that is currently open (e.g. BetaTest) without rebuilding it:
    ///  - generates the prop prefabs + the PropCatalog asset (Assets/PropHunt)
    ///  - turns the existing Player into the hunter (HunterController + PropHuntHUD)
    ///  - scatters real props (decoys) in the level and spawns AI hiders
    ///  - adds the game manager and a NavMeshSurface baked at runtime
    /// Running it again replaces the previous "PropHunt" object.
    /// </summary>
    public static class PropHuntSetup
    {
        const string Root = "Assets/PropHunt";
        const string PropFolder = Root + "/Props";
        const string MatFolder = Root + "/Materials";
        const string CatalogPath = Root + "/PropCatalog.asset";

        const int DecoyCount = 30;
        const int BotCount = 4;
        const float ScatterRadius = 30f;

        static readonly Dictionary<string, Material> Mats = new();

        [MenuItem("PropHunt/Setup Prop Hunt In Open Scene")]
        public static void Setup()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            if (player == null)
            {
                EditorUtility.DisplayDialog("Prop Hunt",
                    "Aucun Player (PlayerController) dans la scène ouverte.\nOuvre BetaTest ou lance d'abord PropHunt > Build Beta Test Scene.", "OK");
                return;
            }

            Mats.Clear();
            PropCatalog catalog = CreatePropsAndCatalog();

            var old = GameObject.Find("PropHunt");
            if (old != null) Undo.DestroyObjectImmediate(old);

            Vector3 center = new Vector3(player.transform.position.x, 0f, player.transform.position.z);
            var root = new GameObject("PropHunt");
            root.transform.position = center;
            Undo.RegisterCreatedObjectUndo(root, "Setup Prop Hunt");

            // ---------------- Navigation (baked at runtime by the game manager)
            var surface = root.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.useGeometry = NavMeshCollectGeometry.PhysicsColliders;
            IgnoreForNavMesh(player.gameObject);
            foreach (var zone in Object.FindObjectsByType<TriggerZone>()) IgnoreForNavMesh(zone.gameObject);
            foreach (var water in Object.FindObjectsByType<WaterVolume>())
            {
                var m = GetOrAdd<NavMeshModifier>(water.gameObject);
                m.overrideArea = true;
                m.area = 1; // Not Walkable: the AI does not hide under water
            }

            // ---------------- The existing player can be the hunter...
            var hunter = GetOrAdd<HunterController>(player.gameObject);
            hunter.input = player.GetComponent<PlayerInputReader>();
            hunter.interactor = player.GetComponent<PlayerInteractor>();
            hunter.cameraTransform = player.cameraTransform;
            // ...or a hider (the game manager enables the right components after the role menu)
            var playerHider = GetOrAdd<Hider>(player.gameObject);
            var playerDisguise = GetOrAdd<PropDisguise>(player.gameObject);
            playerDisguise.catalog = catalog;
            playerDisguise.humanVisual = player.visual;
            playerDisguise.bodyCollider = player.GetComponent<CharacterController>();
            playerDisguise.enabled = false;
            var hud = GetOrAdd<PropHuntHUD>(player.gameObject);

            // ---------------- Decoys (real props)
            var decoyRoot = new GameObject("Decoy Props").transform;
            decoyRoot.SetParent(root.transform, false);
            ScatterDecoys(catalog, decoyRoot, center, player.transform.position);

            // ---------------- AI hiders
            var botRoot = new GameObject("Hiders").transform;
            botRoot.SetParent(root.transform, false);
            var hiders = new List<Hider>();
            Color[] colors = { new(0.25f, 0.5f, 0.95f), new(0.95f, 0.6f, 0.15f), new(0.75f, 0.3f, 0.9f), new(0.95f, 0.85f, 0.2f) };
            for (int i = 0; i < BotCount; i++)
            {
                float angle = i * Mathf.PI * 2f / BotCount;
                Vector3 pos = player.transform.position + new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 2.5f;
                hiders.Add(CreateBot(i, botRoot, pos, catalog, Mat("Hider_" + i, colors[i % colors.Length])));
            }

            // ---------------- AI hunter (only active when the player is a hider)
            Vector3 back = player.transform.position - player.transform.forward * 3f;
            var hunterBot = CreateHunterBot(root.transform, back, player.transform.rotation);

            // ---------------- Game manager
            var game = root.AddComponent<PropHuntGameManager>();
            game.playerInput = player.GetComponent<PlayerInputReader>();
            game.playerMovement = player;
            game.playerInteractor = player.GetComponent<PlayerInteractor>();
            game.playerHunter = hunter;
            game.playerHider = playerHider;
            game.cameraRig = Object.FindAnyObjectByType<ThirdPersonCamera>();
            game.hunterBot = hunterBot;
            game.navSurface = surface;
            game.hiders = hiders;
            hud.game = game;

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
            Selection.activeGameObject = root;
            Debug.Log("[PropHunt] Prop Hunt ajouté à la scène. Sauvegarde la scène (Ctrl+S) puis Play !");
        }

        // ---------------------------------------------------------------- props + catalog

        static PropCatalog CreatePropsAndCatalog()
        {
            EnsureFolders();
            var entries = new List<PropEntry>
            {
                Prop("Caisse", "Crate", go =>
                    Part(go, PrimitiveType.Cube, new Vector3(0, 0.4f, 0), new Vector3(0.8f, 0.8f, 0.8f), Mat("Prop_Wood", new Color(0.6f, 0.4f, 0.2f)))),
                Prop("Tonneau", "Barrel", go =>
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 0.45f, 0), new Vector3(0.6f, 0.45f, 0.6f), Mat("Prop_Barrel", new Color(0.65f, 0.15f, 0.12f)))),
                Prop("Ballon", "BigBall", go =>
                    Part(go, PrimitiveType.Sphere, new Vector3(0, 0.35f, 0), Vector3.one * 0.7f, Mat("Prop_Ball", new Color(0.2f, 0.5f, 0.95f)))),
                Prop("Chaise", "Chair", go =>
                {
                    var m = Mat("Prop_Chair", new Color(0.45f, 0.3f, 0.18f));
                    Part(go, PrimitiveType.Cube, new Vector3(0, 0.45f, 0), new Vector3(0.5f, 0.08f, 0.5f), m);
                    Part(go, PrimitiveType.Cube, new Vector3(0, 0.74f, -0.22f), new Vector3(0.5f, 0.5f, 0.06f), m);
                    for (int x = -1; x <= 1; x += 2)
                    for (int z = -1; z <= 1; z += 2)
                        Part(go, PrimitiveType.Cube, new Vector3(x * 0.21f, 0.21f, z * 0.21f), new Vector3(0.06f, 0.42f, 0.06f), m);
                }),
                Prop("Table", "Table", go =>
                {
                    var m = Mat("Prop_Table", new Color(0.55f, 0.42f, 0.3f));
                    Part(go, PrimitiveType.Cube, new Vector3(0, 0.72f, 0), new Vector3(1.2f, 0.08f, 0.8f), m);
                    for (int x = -1; x <= 1; x += 2)
                    for (int z = -1; z <= 1; z += 2)
                        Part(go, PrimitiveType.Cube, new Vector3(x * 0.52f, 0.34f, z * 0.32f), new Vector3(0.08f, 0.68f, 0.08f), m);
                }),
                Prop("Plante", "Plant", go =>
                {
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 0.2f, 0), new Vector3(0.4f, 0.2f, 0.4f), Mat("Prop_Pot", new Color(0.7f, 0.35f, 0.2f)));
                    Part(go, PrimitiveType.Sphere, new Vector3(0, 0.72f, 0), Vector3.one * 0.7f, Mat("Prop_Leaves", new Color(0.2f, 0.6f, 0.25f)));
                }),
                Prop("Lampadaire", "Lamp", go =>
                {
                    var metal = Mat("Prop_Metal", new Color(0.25f, 0.25f, 0.28f));
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 0.03f, 0), new Vector3(0.35f, 0.03f, 0.35f), metal);
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 0.65f, 0), new Vector3(0.06f, 0.6f, 0.06f), metal);
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 1.32f, 0), new Vector3(0.45f, 0.12f, 0.45f), Mat("Prop_Shade", new Color(0.95f, 0.9f, 0.7f)));
                }),
                Prop("Poubelle", "Bin", go =>
                    Part(go, PrimitiveType.Cylinder, new Vector3(0, 0.5f, 0), new Vector3(0.5f, 0.5f, 0.5f), Mat("Prop_Bin", new Color(0.3f, 0.45f, 0.3f)))),
                Prop("Carton", "Cardboard", go =>
                    Part(go, PrimitiveType.Cube, new Vector3(0, 0.25f, 0), new Vector3(0.7f, 0.5f, 0.5f), Mat("Prop_Cardboard", new Color(0.78f, 0.62f, 0.4f)))),
            };

            var catalog = AssetDatabase.LoadAssetAtPath<PropCatalog>(CatalogPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<PropCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogPath);
            }
            catalog.props = entries;
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return catalog;
        }

        /// <summary>Builds a prop (pivot at its base) and saves it as a prefab.</summary>
        static PropEntry Prop(string displayName, string fileName, Action<GameObject> build)
        {
            var go = new GameObject(fileName);
            build(go);
            var prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{PropFolder}/{fileName}.prefab");
            Object.DestroyImmediate(go);
            return new PropEntry { displayName = displayName, prefab = prefab };
        }

        static void Part(GameObject parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material mat)
        {
            var p = GameObject.CreatePrimitive(type);
            p.name = type.ToString();
            p.transform.SetParent(parent.transform, false);
            p.transform.localPosition = pos;
            p.transform.localScale = scale;
            p.GetComponent<Renderer>().sharedMaterial = mat;
        }

        // ---------------------------------------------------------------- scene content

        static void ScatterDecoys(PropCatalog catalog, Transform parent, Vector3 center, Vector3 playerPos)
        {
            Physics.SyncTransforms();
            var state = Random.state;
            Random.InitState(1234);

            int placed = 0;
            for (int attempt = 0; attempt < DecoyCount * 20 && placed < DecoyCount; attempt++)
            {
                Vector2 r = Random.insideUnitCircle * ScatterRadius;
                Vector3 top = center + new Vector3(r.x, 40f, r.y);
                if (!Physics.Raycast(top, Vector3.down, out RaycastHit hit, 80f, ~0, QueryTriggerInteraction.Collide)) continue;
                if (hit.collider.isTrigger || hit.normal.y < 0.9f) continue;          // water, zones, slopes
                if (Vector3.Distance(hit.point, playerPos) < 4f) continue;            // keep the spawn clear
                if (Physics.CheckSphere(hit.point + Vector3.up * 0.7f, 0.55f, ~0, QueryTriggerInteraction.Ignore)) continue; // no room

                var entry = catalog.props[Random.Range(0, catalog.props.Count)];
                var decoy = (GameObject)PrefabUtility.InstantiatePrefab(entry.prefab, parent);
                decoy.transform.SetPositionAndRotation(hit.point, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
                decoy.AddComponent<PropDecoy>();
                Physics.SyncTransforms();
                placed++;
            }

            Random.state = state;
            if (placed < DecoyCount) Debug.Log($"[PropHunt] {placed}/{DecoyCount} props décor placés (pas assez de place).");
        }

        static Hider CreateBot(int index, Transform parent, Vector3 pos, PropCatalog catalog, Material mat)
        {
            var bot = CreateCharacter($"Hider Bot {index + 1}", parent, pos, mat, out Transform visual, out CapsuleCollider col);
            var hider = bot.AddComponent<Hider>();
            var disguise = bot.AddComponent<PropDisguise>();
            disguise.catalog = catalog;
            disguise.humanVisual = visual;
            disguise.bodyCollider = col;
            bot.AddComponent<HiderBot>();
            return hider;
        }

        static HunterBot CreateHunterBot(Transform parent, Vector3 pos, Quaternion rot)
        {
            var bot = CreateCharacter("Hunter Bot", parent, pos, Mat("Hunter", new Color(0.85f, 0.15f, 0.15f)), out Transform visual, out _);
            bot.transform.rotation = rot;
            // Little "gun" so the hunter is easy to recognise
            var gun = GameObject.CreatePrimitive(PrimitiveType.Cube);
            gun.name = "Gun";
            Object.DestroyImmediate(gun.GetComponent<Collider>());
            gun.transform.SetParent(visual, false);
            gun.transform.localPosition = new Vector3(0.38f, 0.05f, 0.35f);
            gun.transform.localScale = new Vector3(0.12f, 0.12f, 0.6f);
            gun.GetComponent<Renderer>().sharedMaterial = Mat("Prop_Metal", new Color(0.25f, 0.25f, 0.28f));
            var hunter = bot.AddComponent<HunterBot>();
            bot.SetActive(false); // enabled by the game manager when the player chooses to hide
            return hunter;
        }

        /// <summary>Capsule character with a NavMeshAgent (disabled until the NavMesh is baked at runtime).</summary>
        static GameObject CreateCharacter(string name, Transform parent, Vector3 pos, Material mat, out Transform visual, out CapsuleCollider col)
        {
            var bot = new GameObject(name);
            bot.transform.SetParent(parent, false);
            bot.transform.position = pos;

            visual = new GameObject("Visual").transform;
            visual.SetParent(bot.transform, false);
            visual.localPosition = new Vector3(0, 0.9f, 0);
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(visual, false);
            body.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            body.GetComponent<Renderer>().sharedMaterial = mat;
            var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
            nose.name = "Nose";
            Object.DestroyImmediate(nose.GetComponent<Collider>());
            nose.transform.SetParent(visual, false);
            nose.transform.localPosition = new Vector3(0, 0.45f, 0.35f);
            nose.transform.localScale = new Vector3(0.3f, 0.15f, 0.2f);
            nose.GetComponent<Renderer>().sharedMaterial = Mat("Nose", Color.black);

            col = bot.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0, 0.9f, 0);
            col.height = 1.8f;
            col.radius = 0.35f;

            var agent = bot.AddComponent<NavMeshAgent>();
            agent.radius = 0.35f;
            agent.height = 1.8f;
            agent.speed = 4.5f;
            agent.acceleration = 20f;
            agent.angularSpeed = 540f;
            agent.stoppingDistance = 0.2f;
            agent.enabled = false; // enabled by the bot once the NavMesh is baked

            IgnoreForNavMesh(bot);
            return bot;
        }

        // ---------------------------------------------------------------- helpers

        static void IgnoreForNavMesh(GameObject go) => GetOrAdd<NavMeshModifier>(go).ignoreFromBuild = true;

        static T GetOrAdd<T>(GameObject go) where T : Component
        {
            var c = go.GetComponent<T>();
            return c != null ? c : Undo.AddComponent<T>(go);
        }

        static Material Mat(string name, Color color)
        {
            if (Mats.TryGetValue(name, out var cached)) return cached;
            string path = $"{MatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                mat = new Material(shader != null ? shader : Shader.Find("Standard"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.color = color;
            EditorUtility.SetDirty(mat);
            Mats[name] = mat;
            return mat;
        }

        static void EnsureFolders()
        {
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets", "PropHunt");
            if (!AssetDatabase.IsValidFolder(PropFolder)) AssetDatabase.CreateFolder(Root, "Props");
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder(Root, "Materials");
        }
    }
}
#endif
