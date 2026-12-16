using System;
using System.Linq;
using System.Reflection;
using PropHunt.Sound;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using Object = UnityEngine.Object;

namespace PropHunt.NetEditor
{
    /// <summary>
    /// Creates Assets/Resources/PropHunt/GameMixer.mixer: Master > Music / SFX / UI, with the volume of
    /// each group exposed (MasterVolume, MusicVolume, SfxVolume, UiVolume) for GameAudio.
    /// Unity has no public API to build a mixer, so the editor's internal AudioMixerController is used
    /// through reflection (same calls as the "+" buttons of the Audio Mixer window).
    /// </summary>
    public static class GameAudioSetup
    {
        const string Path = "Assets/Resources/PropHunt/GameMixer.mixer";
        const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        [MenuItem("PropHunt/Create Audio Mixer")]
        public static void CreateMixerMenu()
        {
            if (AssetDatabase.LoadAssetAtPath<AudioMixer>(Path) != null && !EditorUtility.DisplayDialog("Audio Mixer",
                    "GameMixer already exists. Rebuild it?", "Rebuild", "Cancel")) return;
            AssetDatabase.DeleteAsset(Path);
            CreateMixer();
            Selection.activeObject = AssetDatabase.LoadAssetAtPath<AudioMixer>(Path);
        }

        public static void CreateMixer()
        {
            var existing = AssetDatabase.LoadAssetAtPath<AudioMixer>(Path);
            if (existing != null && existing.FindMatchingGroups("Master/SFX").Length > 0) return;
            AssetDatabase.DeleteAsset(Path); // missing or incomplete
            try
            {
                Build();
                Debug.Log($"[PropHunt] Audio mixer created: {Path} (Master > Music / SFX / UI).");
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[PropHunt] Could not create the audio mixer automatically ({e.GetBaseException()}). " +
                                 "The game still plays its sounds, without mixer groups.");
            }
        }

        static void Build()
        {
            var editorAsm = typeof(Editor).Assembly;
            var controllerType = editorAsm.GetType("UnityEditor.Audio.AudioMixerController", true);
            var groupType = editorAsm.GetType("UnityEditor.Audio.AudioMixerGroupController", true);
            var exposedType = editorAsm.GetType("UnityEditor.Audio.ExposedAudioParameter", true);

            System.IO.Directory.CreateDirectory("Assets/Resources/PropHunt");
            var controller = (Object)controllerType.GetMethod("CreateMixerControllerAtPath", Any)!.Invoke(null, new object[] { Path });
            var master = controllerType.GetProperty("masterGroup", Any)!.GetValue(controller);
            var createGroup = controllerType.GetMethod("CreateNewGroup", Any, null, new[] { typeof(string), typeof(bool) }, null)!;
            var childrenProp = groupType.GetProperty("children", Any)!;
            var volumeGuid = groupType.GetMethod("GetGUIDForVolume", Any)!;

            var children = Array.CreateInstance(groupType, 3);
            string[] names = { "Music", "SFX", "UI" };
            var groups = new object[names.Length];
            for (int i = 0; i < names.Length; i++)
            {
                groups[i] = createGroup.Invoke(controller, new object[] { names[i], false });
                children.SetValue(groups[i], i);
            }
            childrenProp.SetValue(master, children);

            // Exposed parameters: the volume ("Attenuation") of each group
            string[] paramNames = { GameAudio.MasterParam, GameAudio.MusicParam, GameAudio.SfxParam, GameAudio.UiParam };
            object[] owners = { master, groups[0], groups[1], groups[2] };
            var exposed = Array.CreateInstance(exposedType, paramNames.Length);
            for (int i = 0; i < paramNames.Length; i++)
            {
                object p = Activator.CreateInstance(exposedType);
                exposedType.GetField("guid", Any)!.SetValue(p, volumeGuid.Invoke(owners[i], null));
                exposedType.GetField("name", Any)!.SetValue(p, paramNames[i]);
                exposed.SetValue(p, i);
            }
            controllerType.GetProperty("exposedParameters", Any)!.SetValue(controller, exposed);
            controllerType.GetMethod("OnChangedExposedParameter", Any)?.Invoke(controller, null);

            // Show the new groups in the mixer window's default view
            var addToView = controllerType.GetMethod("AddGroupToCurrentView", Any);
            if (addToView != null)
            {
                try { foreach (var g in groups) addToView.Invoke(controller, new[] { g }); }
                catch (Exception) { /* no group view yet: groups still exist, only the window layout differs */ }
            }

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(Path);

            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(Path);
            if (mixer == null || mixer.FindMatchingGroups("Master/SFX").Length == 0)
                throw new Exception("mixer groups not found after creation");
        }
    }
}
