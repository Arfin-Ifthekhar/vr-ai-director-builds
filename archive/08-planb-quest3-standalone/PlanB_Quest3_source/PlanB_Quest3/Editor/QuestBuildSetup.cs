using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;

/// <summary>
/// Plan B (stand-alone Quest 3): Android player settings, OpenXR with Meta Quest support, a lighter render pipeline
/// asset, and a one-click APK build. Only changes the Plan B copy of the project.
/// </summary>
public static class QuestBuildSetup
{
    private const string Root = "Tools/Plan B (Quest 3)/";
    public const string AppId = "com.capstone.karting.quest3";
    public const string ApkPath = "Builds/Karting_AutoDirector_Quest3.apk";

    [MenuItem(Root + "0. Switch platform to Android")]
    public static void SwitchToAndroid()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Debug.LogError("[PlanB] Android Build Support is not installed for this Unity version (Unity Hub > Installs > Manage modules).");
            return;
        }
        EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
        Debug.Log("[PlanB] Switching platform to Android (the project re-imports; this takes a while).");
    }

    [MenuItem(Root + "2. Configure Android + OpenXR for Quest 3")]
    public static void Configure()
    {
        var nbt = NamedBuildTarget.Android;
        PlayerSettings.SetApplicationIdentifier(nbt, AppId);
        PlayerSettings.productName = "Karting AutoDirector (Quest)";
        PlayerSettings.SetScriptingBackend(nbt, ScriptingImplementation.IL2CPP);
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
        PlayerSettings.Android.targetSdkVersion = AndroidSdkVersions.AndroidApiLevelAuto;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.Android.forceInternetPermission = true;             // the web server needs network access
        PlayerSettings.SetManagedStrippingLevel(nbt, ManagedStrippingLevel.Low);
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;
        PlayerSettings.Android.androidIsGame = true;
        PlayerSettings.gpuSkinning = true;
        PlayerSettings.SplashScreen.show = false;
        EditorUserBuildSettings.androidBuildSystem = AndroidBuildSystem.Gradle;
        EditorUserBuildSettings.buildAppBundle = false;
        EditorUserBuildSettings.development = true;                         // development build: logs available through adb logcat

        ConfigureXr();
        ConfigureRenderPipeline();

        // the build contains only the Quest scene
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(QuestSceneBuilder.QuestScene, true) };
        AssetDatabase.SaveAssets();
        Debug.Log("[PlanB] Android + OpenXR configured. Next: Tools > Plan B (Quest 3) > 3. Build APK.");
    }

    private static void ConfigureXr()
    {
        var general = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
        if (general == null) { Debug.LogError("[PlanB] XR settings for Android not found."); return; }
        general.InitManagerOnStart = true;
        var manager = general.AssignedSettings;
        if (manager == null)
        {
            Debug.LogError("[PlanB] No XR Manager for Android. Open Project Settings > XR Plug-in Management > Android tab once, then run this again.");
            return;
        }
        bool ok = XRPackageMetadataStore.AssignLoader(manager, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Android);
        Debug.Log("[PlanB] OpenXR loader assigned for Android: " + ok);

        EnableFeature("com.unity.openxr.feature.metaquest");                // Meta Quest Support
        EnableFeature("com.unity.openxr.feature.input.oculustouch");        // Touch controller profile
        EnableFeature("com.unity.openxr.feature.input.metaquestplus");      // Touch Plus (Quest 3 controllers)

        // tell the Meta Quest feature that Quest 3 is a target device (field names differ between versions, so look them up)
        var f = UnityEditor.XR.OpenXR.Features.FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Android, "com.unity.openxr.feature.metaquest");
        if (f != null)
        {
            foreach (var m in f.GetType().GetMembers(BindingFlags.Public | BindingFlags.Instance))
            {
                if (m.Name.IndexOf("Quest3", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (m is FieldInfo fi && fi.FieldType == typeof(bool)) { fi.SetValue(f, true); Debug.Log("[PlanB] Meta Quest feature: " + m.Name + " = true"); }
                else if (m is PropertyInfo pi && pi.PropertyType == typeof(bool) && pi.CanWrite) { pi.SetValue(f, true); Debug.Log("[PlanB] Meta Quest feature: " + m.Name + " = true"); }
            }
            EditorUtility.SetDirty(f);
        }
        var oxr = UnityEngine.XR.OpenXR.OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Android);
        if (oxr != null)
        {
            oxr.renderMode = UnityEngine.XR.OpenXR.OpenXRSettings.RenderMode.SinglePassInstanced;
            oxr.depthSubmissionMode = UnityEngine.XR.OpenXR.OpenXRSettings.DepthSubmissionMode.None;
            EditorUtility.SetDirty(oxr);
        }
        EditorUtility.SetDirty(general);
    }

    private static void EnableFeature(string id)
    {
        var feat = UnityEditor.XR.OpenXR.Features.FeatureHelpers.GetFeatureWithIdForBuildTarget(BuildTargetGroup.Android, id);
        if (feat == null) { Debug.LogWarning("[PlanB] OpenXR feature not found: " + id); return; }
        feat.enabled = true;
        EditorUtility.SetDirty(feat);
        Debug.Log("[PlanB] OpenXR feature on: " + feat.GetType().Name);
    }

    /// <summary>A copy of the game's lightest URP asset with 4x MSAA, no HDR, short shadow distance, for the headset.</summary>
    private static void ConfigureRenderPipeline()
    {
        const string src = "Assets/Settings/URP-Performant.asset";
        const string dst = "Assets/PlanB_Quest3/Settings/URP-Quest.asset";
        Directory.CreateDirectory("Assets/PlanB_Quest3/Settings");
        if (AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(dst) == null) AssetDatabase.CopyAsset(src, dst);
        var asset = AssetDatabase.LoadAssetAtPath<RenderPipelineAsset>(dst);
        if (asset == null) { Debug.LogWarning("[PlanB] Could not create the Quest render pipeline asset."); return; }
        var so = new SerializedObject(asset);
        SetInt(so, "m_MSAA", 4); SetBool(so, "m_SupportsHDR", false); SetFloat(so, "m_ShadowDistance", 25f);
        SetInt(so, "m_MainLightShadowmapResolution", 1024); SetFloat(so, "m_RenderScale", 1f);
        so.ApplyModifiedPropertiesWithoutUndo();
        QualitySettings.renderPipeline = asset;
        GraphicsSettings.defaultRenderPipeline = asset;
        EditorUtility.SetDirty(asset);
    }

    private static void SetInt(SerializedObject so, string n, int v) { var p = so.FindProperty(n); if (p != null) p.intValue = v; }
    private static void SetBool(SerializedObject so, string n, bool v) { var p = so.FindProperty(n); if (p != null) p.boolValue = v; }
    private static void SetFloat(SerializedObject so, string n, float v) { var p = so.FindProperty(n); if (p != null) p.floatValue = v; }

    [MenuItem(Root + "3. Build APK (Quest 3)")]
    public static void BuildApk()
    {
        Directory.CreateDirectory("Builds");
        var opts = new BuildPlayerOptions
        {
            scenes = new[] { QuestSceneBuilder.QuestScene },
            locationPathName = ApkPath,
            target = BuildTarget.Android,
            options = BuildOptions.Development
        };
        var report = BuildPipeline.BuildPlayer(opts);
        Debug.Log("[PlanB] Build result: " + report.summary.result + ", size " + (report.summary.totalSize / (1024 * 1024)) + " MB, errors " + report.summary.totalErrors + ", output " + report.summary.outputPath);
    }
}
