#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using PropHunt.Input;
using PropHunt.Interaction;
using PropHunt.Player;
using PropHunt.Ui;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace PropHunt.EditorTools
{
    /// <summary>
    /// Menu "PropHunt > Build Beta Test Scene": generates a greybox scene to test every
    /// movement / interaction feature, with the player already set up.
    /// </summary>
    public static class BetaSceneBuilder
    {
        const string ScenePath = "Assets/Scenes/BetaTest.unity";
        const string MatFolder = "Assets/Beta/Materials";

        static readonly Dictionary<string, Material> Mats = new();

        [MenuItem("PropHunt/Build Beta Test Scene")]
        public static void Build()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            Mats.Clear();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            // ---------------- Level greybox
            var level = new GameObject("Level").transform;
            Box("Ground", level, new Vector3(0, -0.5f, 0), new Vector3(80, 1, 80), Mat("Ground", new Color(0.35f, 0.38f, 0.4f)));

            // Ramp + platforms (jump / double jump)
            var ramp = Box("Ramp", level, new Vector3(-8, 1f, 6), new Vector3(3, 0.3f, 7), Mat("Ramp", new Color(0.55f, 0.5f, 0.4f)));
            ramp.transform.rotation = Quaternion.Euler(-17f, 0, 0);
            Box("Platform_1", level, new Vector3(-8, 1.9f, 11), new Vector3(3, 0.3f, 3), Mat("Platform", new Color(0.3f, 0.6f, 0.9f)));
            Box("Platform_2 (jump)", level, new Vector3(-8, 2.9f, 15.5f), new Vector3(2.5f, 0.3f, 2.5f), Mat("Platform", default));
            Box("Platform_3 (double jump)", level, new Vector3(-8, 5.2f, 20f), new Vector3(2.5f, 0.3f, 2.5f), Mat("Platform", default));
            Box("Platform_4 (dash gap)", level, new Vector3(-8, 5.2f, 28f), new Vector3(3f, 0.3f, 3f), Mat("Platform", default));

            // Low tunnel (crouch / slide)
            var tunnel = new GameObject("Tunnel (crouch / slide)").transform;
            tunnel.SetParent(level);
            Box("Tunnel_Roof", tunnel, new Vector3(0, 1.35f, 16), new Vector3(3, 0.3f, 8), Mat("Wall", new Color(0.6f, 0.6f, 0.62f)));
            Box("Tunnel_L", tunnel, new Vector3(-1.65f, 0.6f, 16), new Vector3(0.3f, 1.2f, 8), Mat("Wall", default));
            Box("Tunnel_R", tunnel, new Vector3(1.65f, 0.6f, 16), new Vector3(0.3f, 1.2f, 8), Mat("Wall", default));

            // Climbing wall
            var wall = Box("Climb Wall", level, new Vector3(8, 3f, 10), new Vector3(5, 6, 1), Mat("Climb", new Color(0.85f, 0.45f, 0.2f)));
            wall.AddComponent<Climbable>();
            Box("Climb Wall Top", level, new Vector3(8, 5.85f, 12.5f), new Vector3(5, 0.3f, 4), Mat("Platform", default));

            // Pool (swim)
            var pool = new GameObject("Pool (swim)").transform;
            pool.SetParent(level);
            pool.position = new Vector3(16, 0, -8);
            Material poolMat = Mat("Pool", new Color(0.8f, 0.8f, 0.75f));
            Box("Pool_N", pool, new Vector3(0, 1.25f, 5), new Vector3(10.6f, 2.5f, 0.6f), poolMat);
            Box("Pool_S", pool, new Vector3(0, 1.25f, -5), new Vector3(10.6f, 2.5f, 0.6f), poolMat);
            Box("Pool_E", pool, new Vector3(5, 1.25f, 0), new Vector3(0.6f, 2.5f, 9.4f), poolMat);
            Box("Pool_W", pool, new Vector3(-5, 1.25f, 0), new Vector3(0.6f, 2.5f, 9.4f), poolMat);
            var poolRamp = Box("Pool_Stairs", pool, new Vector3(-8, 1.1f, 0), new Vector3(5, 0.3f, 2.5f), Mat("Ramp", default));
            poolRamp.transform.localRotation = Quaternion.Euler(0, 0, 28f);
            var water = Box("Water", pool, new Vector3(0, 1.1f, 0), new Vector3(9.4f, 2.2f, 9.4f), WaterMat());
            water.GetComponent<BoxCollider>().isTrigger = true;
            water.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            water.AddComponent<WaterVolume>();

            // Pickups (raycast / proximity + physics)
            var props = new GameObject("Pickups").transform;
            props.SetParent(level);
            for (int i = 0; i < 4; i++)
            {
                var p = Box("Crate_" + i, props, new Vector3(-3 + i * 1.5f, 0.3f, -4), Vector3.one * 0.6f, Mat("Crate", new Color(0.6f, 0.4f, 0.2f)));
                p.AddComponent<Rigidbody>().mass = 2f;
                p.AddComponent<PhysicsPickup>();
            }
            var ball = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            ball.name = "Ball";
            ball.transform.SetParent(props);
            ball.transform.position = new Vector3(3.5f, 0.4f, -4);
            ball.transform.localScale = Vector3.one * 0.7f;
            ball.GetComponent<Renderer>().sharedMaterial = Mat("Ball", new Color(0.9f, 0.2f, 0.3f));
            ball.AddComponent<Rigidbody>().mass = 1f;
            ball.AddComponent<PhysicsPickup>();

            // Door house (interact) + locked gate opened by a button
            var frameMat = Mat("Wall", default);
            var doorMat = Mat("Door", new Color(0.45f, 0.3f, 0.2f));
            Box("DoorWall_L", level, new Vector3(-4.5f, 1.5f, -12), new Vector3(7, 3, 0.4f), frameMat);
            Box("DoorWall_R", level, new Vector3(4.5f, 1.5f, -12), new Vector3(7, 3, 0.4f), frameMat);
            Box("DoorWall_Top", level, new Vector3(0, 2.75f, -12), new Vector3(2, 0.5f, 0.4f), frameMat);
            CreateDoor("Door (E to open)", level, new Vector3(-1f, 0, -12), doorMat, false);

            Box("GateWall_L", level, new Vector3(-4.5f, 1.5f, -20), new Vector3(7, 3, 0.4f), frameMat);
            Box("GateWall_R", level, new Vector3(4.5f, 1.5f, -20), new Vector3(7, 3, 0.4f), frameMat);
            Box("GateWall_Top", level, new Vector3(0, 2.75f, -20), new Vector3(2, 0.5f, 0.4f), frameMat);
            Door gate = CreateDoor("Locked Gate", level, new Vector3(-1f, 0, -20), Mat("Gate", new Color(0.5f, 0.1f, 0.1f)), true);

            var buttonRoot = Box("Button Pedestal", level, new Vector3(3, 0.5f, -15), new Vector3(0.6f, 1f, 0.6f), frameMat);
            var cap = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            cap.name = "Cap";
            Object.DestroyImmediate(cap.GetComponent<Collider>());
            cap.transform.SetParent(buttonRoot.transform, false);
            cap.transform.localPosition = new Vector3(0, 0.5f, 0);
            cap.transform.localScale = new Vector3(0.6f, 0.08f, 0.6f);
            cap.GetComponent<Renderer>().sharedMaterial = Mat("Button", new Color(0.9f, 0.1f, 0.1f));
            var button = buttonRoot.AddComponent<PressButton>();
            button.buttonCap = cap.transform;
            UnityEventTools.AddPersistentListener(button.onPressed, gate.Toggle);

            // Trigger zone
            var zone = Box("Trigger Zone", level, new Vector3(0, 1f, -26), new Vector3(6, 2, 4), ZoneMat());
            zone.GetComponent<BoxCollider>().isTrigger = true;
            zone.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
            var zrb = zone.AddComponent<Rigidbody>();
            zrb.isKinematic = true;
            zone.AddComponent<TriggerZone>().enterMessage = "Secret zone reached (TriggerZone)";

            // ---------------- Player
            var player = new GameObject("Player");
            player.transform.position = new Vector3(0, 0.05f, 0);
            var cc = player.AddComponent<CharacterController>();
            cc.height = 1.8f; cc.radius = 0.35f; cc.center = new Vector3(0, 0.9f, 0);
            cc.slopeLimit = 50f; cc.stepOffset = 0.35f; cc.skinWidth = 0.04f;

            var visual = new GameObject("Visual").transform;
            visual.SetParent(player.transform, false);
            visual.localPosition = new Vector3(0, 0.9f, 0);
            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            Object.DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(visual, false);
            body.transform.localScale = new Vector3(0.7f, 0.9f, 0.7f);
            body.GetComponent<Renderer>().sharedMaterial = Mat("Player", new Color(0.2f, 0.75f, 0.4f));
            var nose = GameObject.CreatePrimitive(PrimitiveType.Cube);
            nose.name = "Nose";
            Object.DestroyImmediate(nose.GetComponent<Collider>());
            nose.transform.SetParent(visual, false);
            nose.transform.localPosition = new Vector3(0, 0.45f, 0.35f);
            nose.transform.localScale = new Vector3(0.3f, 0.15f, 0.2f);
            nose.GetComponent<Renderer>().sharedMaterial = Mat("Nose", Color.black);

            var hold = new GameObject("HoldPoint").transform;
            hold.SetParent(player.transform, false);
            hold.localPosition = new Vector3(0, 1.3f, 1.3f);

            var inputReader = player.AddComponent<PlayerInputReader>();
            var controller = player.AddComponent<PlayerController>();
            var interactor = player.AddComponent<PlayerInteractor>();
            var hud = player.AddComponent<PlayerDebugHUD>();

            // ---------------- Camera
            var cam = Camera.main != null ? Camera.main.gameObject : new GameObject("Main Camera", typeof(Camera));
            cam.tag = "MainCamera";
            cam.transform.position = new Vector3(0, 2.5f, -4.5f);
            var rig = cam.AddComponent<ThirdPersonCamera>();
            rig.target = player.transform;
            rig.input = inputReader;

            controller.input = inputReader;
            controller.cameraTransform = cam.transform;
            controller.visual = visual;
            interactor.input = inputReader;
            interactor.cameraTransform = cam.transform;
            interactor.holdPoint = hold;
            hud.controller = controller;
            hud.interactor = interactor;
            hud.input = inputReader;
            hud.cameraRig = rig;

            // ---------------- Save
            Directory.CreateDirectory("Assets/Scenes");
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildSettings(ScenePath);
            AssetDatabase.SaveAssets();
            Selection.activeGameObject = player;
            Debug.Log("[PropHunt] Beta scene created at " + ScenePath + " - press Play!");
        }

        // ---------------------------------------------------------------- helpers

        static GameObject Box(string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static Door CreateDoor(string name, Transform parent, Vector3 hingePos, Material mat, bool locked)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = hingePos;
            Box("Panel", pivot, new Vector3(1f, 1.25f, 0), new Vector3(2f, 2.5f, 0.15f), mat);
            var door = pivot.gameObject.AddComponent<Door>();
            door.locked = locked;
            return door;
        }

        /// <summary>Gets or creates a URP Lit material asset. Passing default color reuses an existing one.</summary>
        static Material Mat(string name, Color color)
        {
            if (Mats.TryGetValue(name, out var cached)) return cached;
            EnsureFolder();
            string path = $"{MatFolder}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(LitShader());
                AssetDatabase.CreateAsset(mat, path);
            }
            if (color != default)
            {
                mat.SetColor("_BaseColor", color);
                mat.color = color;
                EditorUtility.SetDirty(mat);
            }
            Mats[name] = mat;
            return mat;
        }

        static Material WaterMat()
        {
            var m = Mat("Water", new Color(0.15f, 0.45f, 0.85f, 0.45f));
            MakeTransparent(m);
            return m;
        }

        static Material ZoneMat()
        {
            var m = Mat("Zone", new Color(0.2f, 0.9f, 0.3f, 0.2f));
            MakeTransparent(m);
            return m;
        }

        static void MakeTransparent(Material m)
        {
            m.SetFloat("_Surface", 1f);
            m.SetFloat("_Blend", 0f);
            m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)RenderQueue.Transparent;
            EditorUtility.SetDirty(m);
        }

        static Shader LitShader()
        {
            var s = Shader.Find("Universal Render Pipeline/Lit");
            return s != null ? s : Shader.Find("Standard");
        }

        static void EnsureFolder()
        {
            if (!AssetDatabase.IsValidFolder("Assets/Beta")) AssetDatabase.CreateFolder("Assets", "Beta");
            if (!AssetDatabase.IsValidFolder(MatFolder)) AssetDatabase.CreateFolder("Assets/Beta", "Materials");
        }

        static void AddToBuildSettings(string path)
        {
            var scenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
            if (scenes.Exists(s => s.path == path)) return;
            scenes.Insert(0, new EditorBuildSettingsScene(path, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
#endif
