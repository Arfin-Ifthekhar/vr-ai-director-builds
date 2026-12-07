using System.Collections.Generic;
using KartGame.KartSystems;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Capstone.AutoDirector.Streaming;

namespace Capstone.AutoDirector.KartingSupport
{
    /// <summary>Tools > AutoDirector > Karting: one-click set-up of a Karting scene.</summary>
    public static class KartingEditorMenu
    {
        private const string Root = "Tools/AutoDirector/Karting/";
        private const string OpponentPrefab = "Assets/Karting/Prefabs/KartClassic/KartClassic_Player.prefab";
        private const string DesktopScene = "Assets/Karting/Scenes/MainScene.unity";
        private const string VrScene = "Assets/Karting/Scenes/OvalTrackScene.unity";

        [MenuItem(Root + "1. Open desktop test scene (MainScene)")]
        public static void OpenDesktop() => Open(DesktopScene);

        [MenuItem(Root + "2. Open VR scene (OvalTrackScene)")]
        public static void OpenVr() => Open(VrScene);

        private static void Open(string path)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "Scene not found:\n" + path, "OK");
                return;
            }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(path);
        }

        [MenuItem(Root + "3. Set up this scene (director + opponents + keyboard)")]
        public static void SetUpScene()
        {
            if (Object.FindFirstObjectByType<AutoDirectorController>() != null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "This scene already has an AutoDirector object.", "OK");
                return;
            }
            var karts = Object.FindObjectsByType<ArcadeKart>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            if (karts.Length == 0)
            {
                EditorUtility.DisplayDialog("AutoDirector", "No kart (ArcadeKart) in this scene. Open a track scene first (menu items 1 or 2).", "OK");
                return;
            }

            var go = new GameObject("AutoDirector");
            Undo.RegisterCreatedObjectUndo(go, "Set up AutoDirector for Karting");
            var rig = (CameraRig)Undo.AddComponent(go, typeof(CameraRig));
            var log = (TelemetryLogger)Undo.AddComponent(go, typeof(TelemetryLogger));
            log.gameName = "karting";
            var adapter = (KartingAdapter)Undo.AddComponent(go, typeof(KartingAdapter));
            Undo.AddComponent(go, typeof(MultiviewMonitor));
            var ctrl = (AutoDirectorController)Undo.AddComponent(go, typeof(AutoDirectorController));
            ctrl.adapterBehaviour = adapter;
            ctrl.rig = rig;
            ctrl.logger = log;

            var setup = (KartingRaceSetup)Undo.AddComponent(go, typeof(KartingRaceSetup));
            setup.opponentPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(OpponentPrefab);
            setup.waypoints = LoadWaypoints(EditorSceneManager.GetActiveScene().name);

            string msg = "Karting director added. Opponents: " + (setup.opponentPrefab != null ? setup.opponentCount.ToString() : "none (prefab missing)")
                       + ". Racing loop points: " + (setup.waypoints != null ? setup.waypoints.Length : 0)
                       + ". Select the AutoDirector object to see the loop as yellow gizmos in the Scene view.";
            Selection.activeGameObject = go;
            EditorSceneManager.MarkSceneDirty(go.scene);
            Debug.Log("[AutoDirector] " + msg);
        }

        [MenuItem(Root + "4. Add performance governor (headset)")]
        public static void AddGovernor()
        {
            var ctrl = Object.FindFirstObjectByType<AutoDirectorController>();
            if (ctrl == null) { EditorUtility.DisplayDialog("AutoDirector", "Set up the scene first.", "OK"); return; }
            if (ctrl.GetComponent<PerformanceGovernor>() != null) return;
            var gov = (PerformanceGovernor)Undo.AddComponent(ctrl.gameObject, typeof(PerformanceGovernor));
            gov.rig = ctrl.GetComponent<CameraRig>();
            gov.targetFps = 72f;
            EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
        }

        [MenuItem(Root + "5. Add web stream (browser page: AI director + 4 angles)")]
        public static void AddWebStream()
        {
            var ctrl = Object.FindFirstObjectByType<AutoDirectorController>();
            if (ctrl == null) { EditorUtility.DisplayDialog("AutoDirector", "Set up the scene first (menu 3).", "OK"); return; }
            if (ctrl.GetComponent<WebStreamer>() != null)
            {
                EditorUtility.DisplayDialog("AutoDirector", "The AutoDirector object already has a WebStreamer.", "OK");
                return;
            }
            var ws = (WebStreamer)Undo.AddComponent(ctrl.gameObject, typeof(WebStreamer));
            ws.rig = ctrl.GetComponent<CameraRig>();
            ws.director = ctrl;
            EditorSceneManager.MarkSceneDirty(ctrl.gameObject.scene);
            Selection.activeGameObject = ctrl.gameObject;
            Debug.Log("[AutoDirector] Web stream added. Press Play, then open the address printed in the Console (default http://localhost:8080/).");
        }

        /// <summary>The training tracks ship with 10 'Agent Checkpoint' objects around the same layout as the playable tracks.</summary>
        private static Vector3[] LoadWaypoints(string sceneName)
        {
            string track = sceneName.Contains("Country") ? "CountryTrack"
                         : sceneName.Contains("Mountain") ? "MountainTrack"
                         : sceneName.Contains("Winding") ? "WindingTrack"
                         : "OvalTrack";
            string path = "Assets/Karting/Prefabs/TrainingTracks/" + track + "_Training.prefab";
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab == null) { Debug.LogWarning("[AutoDirector] Training track prefab not found: " + path); return new Vector3[0]; }

            Transform group = null;
            foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                if (t.name == "Agent Checkpoints") { group = t; break; }
            if (group == null) { Debug.LogWarning("[AutoDirector] No 'Agent Checkpoints' in " + path); return new Vector3[0]; }

            var pts = new List<Vector3>();
            foreach (Transform c in group) pts.Add(c.position);
            return pts.ToArray();
        }
    }
}
