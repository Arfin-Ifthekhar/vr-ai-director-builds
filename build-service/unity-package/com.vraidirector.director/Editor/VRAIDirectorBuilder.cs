using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
#if VRAID_XR_MANAGEMENT
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine.XR.Management;
#endif

namespace VRAIDirector.Editor
{
    /// <summary>
    /// Entry point the build service calls in batch mode:
    /// Unity -batchmode -executeMethod VRAIDirector.Editor.Builder.Build -customBuildPath &lt;exe&gt; -vraidGameId &lt;id&gt;
    /// It writes the director profile, makes sure the project can start VR on Windows, and builds a
    /// Windows 64-bit Mono player. Any failure exits non-zero with a reason the service reports back.
    /// </summary>
    public static class Builder
    {
        private const string ProfilePath = "Assets/StreamingAssets/vraidirector-profile.json";

        [Serializable]
        private sealed class Profile
        {
            public string AdapterId;
            public string HeadPath = "";
            public bool UseActiveStereoCamera = true;
            public string HeadCameraNameContains = "";
            public string EventAdapterType = "";
            public string[] SubjectPaths = new string[0];
            public int OcclusionMask = -1;
            public float FocusHeight = 0.1f;
            public float CollisionRadius = 0.35f;
        }

        public static void Build()
        {
            try
            {
                var output = Argument("-customBuildPath");
                var gameId = Argument("-vraidGameId");
                if (string.IsNullOrEmpty(output)) throw new ArgumentException("Missing -customBuildPath.");
                if (string.IsNullOrEmpty(gameId) || !System.Text.RegularExpressions.Regex.IsMatch(gameId, "^[a-z0-9][a-z0-9-]{0,79}$"))
                    throw new ArgumentException("Missing or invalid -vraidGameId.");
                if (!output.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) output = Path.Combine(output, gameId + ".exe");

                WriteProfile(gameId);
                PlayerSettings.SetScriptingBackend(NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
                EnsureWindowsXrLoader();

                var scenes = EditorBuildSettings.scenes.Where(s => s.enabled && File.Exists(s.path)).Select(s => s.path).ToArray();
                if (scenes.Length == 0) throw new InvalidOperationException("The project has no enabled scenes in Build Settings.");
                Log($"Building {scenes.Length} scene(s) for Windows 64-bit (Mono) to {output}");
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(output)));
                var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = output,
                    target = BuildTarget.StandaloneWindows64,
                    targetGroup = BuildTargetGroup.Standalone,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException($"Unity build {report.summary.result} with {report.summary.totalErrors} error(s).");
                Log($"Build succeeded: {report.summary.totalSize / (1024 * 1024)} MiB");
                EditorApplication.Exit(0);
            }
            catch (Exception ex)
            {
                Debug.LogError("[VR AI Director build] FAILED: " + ex.Message);
                EditorApplication.Exit(1);
            }
        }

        private static void WriteProfile(string gameId)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            // Automatic rig detection: the runtime picks the head camera of Meta, XR Interaction Toolkit or SteamVR rigs.
            File.WriteAllText(ProfilePath, JsonUtility.ToJson(new Profile { AdapterId = gameId }, true));
            AssetDatabase.ImportAsset(ProfilePath);
            // Nothing in the game references the director, so keep it if managed code stripping is enabled.
            Directory.CreateDirectory("Assets/VRAIDirector");
            File.WriteAllText("Assets/VRAIDirector/link.xml", "<linker>\n  <assembly fullname=\"VRAIDirector.Runtime\" preserve=\"all\" />\n</linker>\n");
            AssetDatabase.ImportAsset("Assets/VRAIDirector/link.xml");
            Log("Wrote director profile for " + gameId);
        }

        private static void EnsureWindowsXrLoader()
        {
#if VRAID_XR_MANAGEMENT
            var perTarget = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            var windowsLoaders = perTarget != null && perTarget.Manager != null ? perTarget.Manager.activeLoaders : null;
            if (windowsLoaders != null && windowsLoaders.Count > 0)
            {
                Log("Windows VR loaders: " + string.Join(", ", windowsLoaders.Select(l => l.GetType().Name)));
                return;
            }
            // Quest-only projects often enable VR for Android only. Reuse the Android loaders for Windows.
            var android = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
            var androidLoaders = android != null && android.Manager != null ? android.Manager.activeLoaders : null;
            if (perTarget == null || perTarget.Manager == null || androidLoaders == null || androidLoaders.Count == 0)
                throw new InvalidOperationException("The project has no VR loader for Windows and none to copy from Android. Enable a PC VR loader (OpenXR or Oculus) in XR Plug-in Management.");
            foreach (var loader in androidLoaders)
                if (!XRPackageMetadataStore.AssignLoader(perTarget.Manager, loader.GetType().FullName, BuildTargetGroup.Standalone))
                    throw new InvalidOperationException("Could not enable VR loader " + loader.GetType().Name + " for Windows.");
            perTarget.InitManagerOnStart = true;
            AssetDatabase.SaveAssets();
            Log("Copied Android VR loaders to Windows: " + string.Join(", ", androidLoaders.Select(l => l.GetType().Name)));
#else
            Log("XR Plug-in Management is not installed; the project's own VR setup is used as is.");
#endif
        }

        private static string Argument(string name)
        {
            var args = Environment.GetCommandLineArgs();
            for (var i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.Ordinal)) return args[i + 1];
            return null;
        }

        private static void Log(string message) => Debug.Log("[VR AI Director build] " + message);
    }
}
