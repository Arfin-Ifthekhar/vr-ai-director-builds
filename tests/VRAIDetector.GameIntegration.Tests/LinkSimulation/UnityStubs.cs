#if AUTODIRECTOR_LINK
// A minimal stand-in for the parts of Unity and the AutoDirector package that VRAIDirectorLink.cs uses, so the real link
// file can run in a test against the app's real pipe client. Behaviour follows Unity where the link depends on it:
// AddComponent calls Awake, scene loads raise SceneManager.sceneLoaded, and JsonUtility reads and writes public fields
// by their declared names. JsonUtility here is deliberately strict (a null number is an error) so that a message the
// real JsonUtility might not accept fails the test instead of passing silently.
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace UnityEngine
{
    public class Object
    {
        public static void DontDestroyOnLoad(Object target) { }
        public static T? FindFirstObjectByType<T>() where T : Object => SimulatedWorld.Objects.OfType<T>().FirstOrDefault();
        public static T[] FindObjectsByType<T>(FindObjectsSortMode mode) where T : Object => SimulatedWorld.Objects.OfType<T>().ToArray();
        public static bool operator ==(Object? a, Object? b) => ReferenceEquals(a, b);
        public static bool operator !=(Object? a, Object? b) => !ReferenceEquals(a, b);
        public override bool Equals(object? obj) => ReferenceEquals(this, obj);
        public override int GetHashCode() => base.GetHashCode();
    }
    public enum FindObjectsSortMode { None }
    public class Component : Object { public GameObject gameObject = null!; }
    public class Behaviour : Component
    {
        public bool enabled { get; set; } = true;
        public bool isActiveAndEnabled => enabled;
    }
    public class MonoBehaviour : Behaviour { }
    public sealed class GameObject(string name) : Object
    {
        public string name = name;
        public T AddComponent<T>() where T : Component, new()
        {
            var component = new T { gameObject = this };
            SimulatedWorld.Objects.Add(component);
            typeof(T).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)?.Invoke(component, null);
            return component;
        }
    }
    public sealed class RenderTexture : Object { }
    public static class Application
    {
        public static bool runInBackground;
        public static string productName = "Simulated AutoDirector Game";
    }
    public static class Time
    {
        public static float unscaledDeltaTime = 1f / 60f;
        public static float unscaledTime;
    }
    public static class Mathf
    {
        public static float Lerp(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0f, 1f);
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Min(float a, float b) => Math.Min(a, b);
        public static float Clamp(float value, float min, float max) => Math.Clamp(value, min, max);
    }
    public static class Debug
    {
        public static readonly List<string> Warnings = [];
        public static void LogWarning(object message) { lock (Warnings) Warnings.Add(message?.ToString() ?? ""); }
    }
    public static class JsonUtility
    {
        private static readonly JsonSerializerOptions Options = new() { IncludeFields = true, PropertyNamingPolicy = null, NumberHandling = JsonNumberHandling.Strict };
        public static string ToJson(object value) => JsonSerializer.Serialize(value, value.GetType(), Options);
        public static T FromJson<T>(string json) => JsonSerializer.Deserialize<T>(json, Options)!;
    }
    public enum RuntimeInitializeLoadType { BeforeSceneLoad }
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class RuntimeInitializeOnLoadMethodAttribute(RuntimeInitializeLoadType loadType) : Attribute { public RuntimeInitializeLoadType LoadType { get; } = loadType; }

    /// <summary>Everything "in the scene".</summary>
    public static class SimulatedWorld
    {
        public static readonly List<Object> Objects = [];
    }
}

namespace UnityEngine.SceneManagement
{
    public struct Scene { public string name; }
    public enum LoadSceneMode { Single }
    public static class SceneManager
    {
        private static Scene _active;
        public static event Action<Scene, LoadSceneMode>? sceneLoaded;
        public static Scene GetActiveScene() => _active;
        public static void LoadScene(string name) { _active = new Scene { name = name }; sceneLoaded?.Invoke(_active, LoadSceneMode.Single); }
    }
}

namespace Capstone.AutoDirector
{
    using UnityEngine;
    public enum ShotKind { Wide, Follow, Orbit, CloseUp }
    public sealed class SwitchController { public float MinShotSeconds = 2.5f; public float SmoothingSeconds = 0.6f; }
    public sealed class CameraRig : MonoBehaviour
    {
        public int programWidth = 1280, programHeight = 720;
        public RenderTexture ProgramTexture { get; } = new();
        public float EffectiveProgramHz => 30f;
    }
    public sealed class ProgramOutput : MonoBehaviour { public CameraRig? rig; public int targetDisplay = 1; }
    public sealed class AutoDirectorController : MonoBehaviour
    {
        public CameraRig? rig;
        public float minShotSeconds = 2.5f, smoothingSeconds = 0.6f;
        private SwitchController? _switcher;
        public SwitchController? Switcher => _switcher;
        public ShotKind Live { get; private set; } = ShotKind.Wide;
        public bool AutoMode { get; private set; } = true;
        /// <summary>Unity calls Start after the first frame; the switcher exists from then on.</summary>
        public void Start() => _switcher = new SwitchController();
        public void ForceShot(ShotKind shot) { Live = shot; AutoMode = false; }
        public void SetAuto(bool on) { AutoMode = on; if (on) Live = ShotKind.Follow; }
    }
}
#endif
