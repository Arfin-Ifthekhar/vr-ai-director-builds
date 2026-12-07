using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Capstone.AutoDirector.Demo;
using Capstone.AutoDirector.Streaming;

namespace Capstone.AutoDirector.EditorTools
{
    /// <summary>
    /// Tools > AutoDirector menu: one click to put a ready-wired director into the open scene.
    /// </summary>
    public static class AutoDirectorMenu
    {
        private const string Root = "Tools/AutoDirector/";

        [MenuItem(Root + "Add Director To Scene (Demo, no headset)")]
        public static void AddDemo()
        {
            if (AlreadyThere()) return;
            var go = new GameObject("AutoDirectorDemo");
            Undo.RegisterCreatedObjectUndo(go, "Add AutoDirector demo");
            Undo.AddComponent(go, typeof(DemoBootstrap));
            Finish(go, "Demo added. Press Play. (The demo builds its own arena, player and NPCs at runtime.)");
        }

        [MenuItem(Root + "Add Director To Scene (NorthStar)")]
        public static void AddNorthStar() => AddForAdapter("NorthStarAdapter", "Samples~/NorthStarAdapter/NorthStarAdapter.cs");

        [MenuItem(Root + "Add Director To Scene (Karting VR)")]
        public static void AddKarting() => AddForAdapter("KartingAdapter", "the whole Samples~/Karting folder (it has its own .asmdef; or use the Tools > AutoDirector > Karting menu once imported)");

        [MenuItem(Root + "Add Performance Governor (headset)")]
        public static void AddGovernor()
        {
            var ctrl = UnityEngine.Object.FindFirstObjectByType<AutoDirectorController>();
            if (ctrl == null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "Add a director to the scene first.", "OK");
                return;
            }
            if (ctrl.GetComponent<PerformanceGovernor>() != null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "A PerformanceGovernor is already on the director object.", "OK");
                return;
            }
            var gov = (PerformanceGovernor)Undo.AddComponent(ctrl.gameObject, typeof(PerformanceGovernor));
            gov.rig = ctrl.GetComponent<CameraRig>();
            EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
            Selection.activeGameObject = ctrl.gameObject;
        }

        [MenuItem(Root + "Add Web Stream (browser page)")]
        public static void AddWebStream()
        {
            var ctrl = UnityEngine.Object.FindFirstObjectByType<AutoDirectorController>();
            if (ctrl == null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "Add a director to the scene first.", "OK");
                return;
            }
            if (ctrl.GetComponent<WebStreamer>() != null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "The director object already has a WebStreamer.", "OK");
                return;
            }
            var ws = (WebStreamer)Undo.AddComponent(ctrl.gameObject, typeof(WebStreamer));
            ws.rig = ctrl.GetComponent<CameraRig>();
            ws.director = ctrl;
            EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
            Selection.activeGameObject = ctrl.gameObject;
            Debug.Log("[AutoDirector] Web stream added. Press Play, then open the address printed in the Console (default http://localhost:8080/).");
        }

        [MenuItem(Root + "Open Log Folder")]
        public static void OpenLogFolder()
        {
            string dir = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "AutoDirectorLogs");
            Directory.CreateDirectory(dir);
            EditorUtility.RevealInFinder(dir);
            Debug.Log("[AutoDirector] Logs are in: " + dir);
        }

        private static void AddForAdapter(string adapterTypeName, string sampleHint)
        {
            if (AlreadyThere()) return;
            Type adapterType = FindType(adapterTypeName);
            if (adapterType == null)
            {
                EditorUtility.DisplayDialog("AutoDirector",
                    "The type '" + adapterTypeName + "' was not found in this project.\n\n" +
                    "Copy " + sampleHint + " from the package's Samples~ folder into the game's Assets folder, " +
                    "wait for the compile to finish, then run this menu item again.", "OK");
                return;
            }

            var go = new GameObject("AutoDirector");
            Undo.RegisterCreatedObjectUndo(go, "Add AutoDirector");
            var rig = (CameraRig)Undo.AddComponent(go, typeof(CameraRig));
            var log = (TelemetryLogger)Undo.AddComponent(go, typeof(TelemetryLogger));
            log.gameName = adapterTypeName.Replace("Adapter", "").ToLowerInvariant();
            Undo.AddComponent(go, typeof(ProgramOutput));
            var adapter = (MonoBehaviour)Undo.AddComponent(go, adapterType);
            Undo.AddComponent(go, typeof(MultiviewMonitor));
            var ctrl = (AutoDirectorController)Undo.AddComponent(go, typeof(AutoDirectorController));
            ctrl.adapterBehaviour = adapter;
            ctrl.rig = rig;
            ctrl.logger = log;
            Finish(go, "Director added with " + adapterTypeName + ". Press Play (Quest Link or the Meta XR Simulator for VR games).");
        }

        private static bool AlreadyThere()
        {
            if (UnityEngine.Object.FindFirstObjectByType<AutoDirectorController>() == null
                && UnityEngine.Object.FindFirstObjectByType<DemoBootstrap>() == null) return false;
            EditorUtility.DisplayDialog("AutoDirector", "This scene already has an AutoDirector object.", "OK");
            return true;
        }

        private static void Finish(GameObject go, string message)
        {
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(go.scene);
            Debug.Log("[AutoDirector] " + message);
        }

        private static Type FindType(string name)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try { types = asm.GetTypes(); }
                catch (System.Reflection.ReflectionTypeLoadException ex) { types = ex.Types; }
                catch { continue; }
                foreach (var t in types)
                    if (t != null && t.Name == name && typeof(MonoBehaviour).IsAssignableFrom(t)) return t;
            }
            return null;
        }
    }
}
