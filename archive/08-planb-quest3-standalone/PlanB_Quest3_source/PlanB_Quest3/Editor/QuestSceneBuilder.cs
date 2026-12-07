using System.Collections.Generic;
using System.IO;
using KartGame.KartSystems;
using PlanB.Quest3;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Valve.VR.InteractionSystem;
using Capstone.AutoDirector;
using Capstone.AutoDirector.Streaming;
using Capstone.AutoDirector.KartingSupport;

/// <summary>
/// Plan B (stand-alone Quest 3). Builds a NEW scene from the game's OvalTrackScene: the SteamVR player is removed,
/// a small OpenXR rig and a Quest steering wheel script are added, and the AutoDirector + web stream are set up.
/// Nothing in the original scene or in the original project is changed: this only exists in the Plan B copy.
/// </summary>
public static class QuestSceneBuilder
{
    public const string SourceScene = "Assets/Karting/Scenes/OvalTrackScene.unity";
    public const string QuestScene = "Assets/PlanB_Quest3/Scenes/OvalTrack_Quest.unity";
    private const string Root = "Tools/Plan B (Quest 3)/";

    [MenuItem(Root + "1. Build Quest scene (from OvalTrackScene)")]
    public static void Build()
    {
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(SourceScene) == null)
        { Debug.LogError("[PlanB] Source scene not found: " + SourceScene); return; }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        Directory.CreateDirectory("Assets/PlanB_Quest3/Scenes");
        if (AssetDatabase.LoadAssetAtPath<SceneAsset>(QuestScene) != null) AssetDatabase.DeleteAsset(QuestScene);
        if (!AssetDatabase.CopyAsset(SourceScene, QuestScene)) { Debug.LogError("[PlanB] Could not copy the scene."); return; }
        var scene = EditorSceneManager.OpenScene(QuestScene, OpenSceneMode.Single);

        // ---- find the pieces -------------------------------------------------------------------------------
        var steamPlayer = Object.FindObjectOfType<Player>(true);
        var wheelOld = Object.FindObjectOfType<SteeringWheel>(true);
        var kart = Object.FindObjectOfType<ArcadeKart>(true);
        if (kart == null || wheelOld == null) { Debug.LogError("[PlanB] Kart or steering wheel not found in the scene."); return; }

        // The kart is an instance of a prefab: unpack it so we can remove the SteamVR-only components.
        var prefabRoot = PrefabUtility.GetOutermostPrefabInstanceRoot(kart.gameObject);
        if (prefabRoot != null)
            PrefabUtility.UnpackPrefabInstance(prefabRoot, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);

        // The VR kart variant has no WheelColliders, so its wheel-animation component would throw every frame.
        foreach (var ka in kart.GetComponentsInChildren<KartAnimation>(true))
        {
            var so = new SerializedObject(ka);
            bool broken = false;
            foreach (var n in new[] { "frontLeftWheel", "frontRightWheel", "rearLeftWheel", "rearRightWheel" })
            {
                var p = so.FindProperty(n + ".wheelCollider");
                if (p != null && p.objectReferenceValue == null) broken = true;
            }
            if (broken) Object.DestroyImmediate(ka);
        }

        // ---- remove the SteamVR player (head, hands, SteamVR input) --------------------------------------
        if (steamPlayer != null) Object.DestroyImmediate(steamPlayer.gameObject);
        foreach (var cam in Object.FindObjectsOfType<Camera>(true))
            if (cam.GetComponentInParent<ArcadeKart>() == null && cam.name.ToLower().Contains("vr")) Object.DestroyImmediate(cam.gameObject);

        // ---- the Quest rig (child of the kart) ---------------------------------------------------------------
        var kartT = kart.transform;
        var wheelT = wheelOld.transform;
        var kb = wheelOld.wheelController != null ? wheelOld.wheelController : kart.GetComponentInChildren<KeyboardInput>(true);

        var rigGo = new GameObject("QuestRig");
        rigGo.transform.SetParent(kartT, false);
        var rig = rigGo.AddComponent<QuestRig>();

        var headGo = new GameObject("Head");
        headGo.transform.SetParent(rigGo.transform, false);
        var camera = headGo.AddComponent<Camera>();
        camera.nearClipPlane = 0.05f; camera.farClipPlane = 600f; camera.clearFlags = CameraClearFlags.Skybox;
        headGo.tag = "MainCamera";
        headGo.AddComponent<AudioListener>();
        rig.head = headGo.transform;

        var hand = EnsureHandMaterial();
        rig.leftHand = MakeHand("LeftHand", rigGo.transform, hand);
        rig.rightHand = MakeHand("RightHand", rigGo.transform, hand);

        // seat = a little behind and above the wheel, in the kart's own space
        rig.seatLocal = kartT.InverseTransformPoint(wheelT.position) + new Vector3(0f, 0.30f, -0.50f);

        // ---- steering: replace the SteamVR wheel + interactable ---------------------------------------------
        var steamInteractable = wheelT.GetComponent<Interactable>();
        Object.DestroyImmediate(wheelOld);
        if (steamInteractable != null) Object.DestroyImmediate(steamInteractable);
        var qs = wheelT.gameObject.AddComponent<QuestSteeringWheel>();
        qs.wheelController = kb; qs.rig = rig; qs.wheel = wheelT;

        // ---- performance: drop the post-process volume (mobile GPU) -------------------------------------------
        foreach (var go in scene.GetRootGameObjects())
            foreach (var t in go.GetComponentsInChildren<Transform>(true))
                if (t.name == "PostProcessVolume") t.gameObject.SetActive(false);

        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);

        // ---- AutoDirector + web stream (the existing menu items; same code the desktop tests used) ---------------
        KartingEditorMenu.SetUpScene();
        KartingEditorMenu.AddGovernor();
        KartingEditorMenu.AddWebStream();
        TuneForQuest(rig, kartT);

        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        EditorSceneManager.SaveScene(SceneManager.GetActiveScene());
        Debug.Log("[PlanB] Quest scene ready: " + QuestScene + ". Next: Tools > Plan B (Quest 3) > 2. Configure Android + OpenXR.");
    }

    private static Transform MakeHand(string name, Transform parent, Material mat)
    {
        var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        s.name = name;
        Object.DestroyImmediate(s.GetComponent<Collider>());
        s.transform.SetParent(parent, false);
        s.transform.localScale = Vector3.one * 0.07f;
        s.GetComponent<MeshRenderer>().sharedMaterial = mat;
        return s.transform;
    }

    private static Material EnsureHandMaterial()
    {
        const string path = "Assets/PlanB_Quest3/Materials/Hand.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;
        Directory.CreateDirectory("Assets/PlanB_Quest3/Materials");
        var shader = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Color");
        m = new Material(shader);
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(1f, 0.78f, 0.2f));
        if (m.HasProperty("_Color")) m.SetColor("_Color", new Color(1f, 0.78f, 0.2f));
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    /// <summary>Light settings that suit a headset's mobile chip. All of these can be raised again in the Inspector.</summary>
    private static void TuneForQuest(QuestRig rig, Transform kartT)
    {
        var ctrl = Object.FindObjectOfType<AutoDirectorController>();
        if (ctrl == null) { Debug.LogWarning("[PlanB] AutoDirector object not found; skip tuning."); return; }
        var go = ctrl.gameObject;

        var cam = go.GetComponent<CameraRig>();
        if (cam != null)
        {
            cam.programWidth = 1920; cam.programHeight = 1080; cam.programHz = 24f;
            cam.previewWidth = 320; cam.previewHeight = 180; cam.previewHz = 8f;
            cam.renderPreviews = false;                    // the web stream turns the previews on only while someone watches
        }
        var mv = go.GetComponent<MultiviewMonitor>();
        if (mv != null) mv.visible = false;                // on-screen (IMGUI) windows are not shown inside a headset
        var gov = go.GetComponent<PerformanceGovernor>();
        if (gov != null) gov.targetFps = 72f;              // Quest 3 default refresh in apps; change to 90 if you set 90 Hz

        if (go.GetComponent<QuestKartFixes>() == null) go.AddComponent<QuestKartFixes>();

        var ad = go.GetComponent<KartingAdapter>();
        if (ad != null) { ad.head = rig.head; ad.leftHand = rig.leftHand; ad.rightHand = rig.rightHand; }

        var setup = go.GetComponent<KartingRaceSetup>();
        if (setup != null)
        {
            var so = new SerializedObject(setup);
            var p = so.FindProperty("addKeyboardDriverToPlayer");
            if (p != null) { p.boolValue = false; so.ApplyModifiedPropertiesWithoutUndo(); }
        }

        var ws = go.GetComponent<WebStreamer>();
        if (ws != null)
        {
            ws.forceRunInBackground = true;
            ws.programWidth = 1920; ws.programHeight = 1080; ws.programFps = 24f; ws.useNativeJpeg = true;
            var board = new GameObject("AddressBoard").AddComponent<QuestAddressBoard>();
            board.transform.SetParent(rig.transform, false);
            board.streamer = ws; board.head = rig.head;
        }
        EditorUtility.SetDirty(go);
    }
}
