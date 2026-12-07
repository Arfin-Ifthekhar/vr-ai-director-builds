using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace VRAIDetector.GameIntegration;

/// <summary>Whether the headset itself is connected, as the active OpenXR runtime reports it. Unknown when the runtime
/// couldn't be asked (no headset app running, a different app is the OpenXR runtime, or the check failed).</summary>
public enum HeadsetPresence { Unknown, Connected, NotFound }

public sealed record HeadsetProbeResult(HeadsetPresence Presence, string Detail)
{
    /// <summary>Marks the result line in the probe process's output, so anything a runtime prints itself is ignored.</summary>
    public const string Marker = "VRAID-HEADSET ";

    public string Serialize() => Marker + Presence + "|" + Detail.ReplaceLineEndings(" ");

    public static HeadsetProbeResult Parse(string? output)
    {
        var line = output?.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.StartsWith(Marker, StringComparison.Ordinal));
        if (line is null) return new(HeadsetPresence.Unknown, "The headset check gave no answer.");
        var parts = line[Marker.Length..].Split('|', 2);
        return Enum.TryParse<HeadsetPresence>(parts[0], out var presence) && Enum.IsDefined(presence)
            ? new(presence, parts.Length > 1 ? parts[1] : "")
            : new(HeadsetPresence.Unknown, "The headset check gave an answer that couldn't be read.");
    }
}

/// <summary>Asks the active OpenXR runtime (Meta Quest Link, SteamVR, Virtual Desktop…) whether a headset is connected,
/// the same way an OpenXR game starts: load the runtime the manifest names, create an instance, and ask for a
/// head-mounted display. XR_ERROR_FORM_FACTOR_UNAVAILABLE means the runtime is running but has no headset. No session
/// is created, so nothing appears in the headset. It runs in a separate short-lived process (see
/// <see cref="HeadsetProbeProcess"/>) so a runtime that misbehaves can't take the app down with it.</summary>
public static unsafe class OpenXrProbe
{
    public const string Argument = "--headset-probe";
    private const int XrSuccess = 0;
    private const int XrErrorFormFactorUnavailable = -35;
    private const int XrTypeInstanceCreateInfo = 3;
    private const int XrTypeSystemGetInfo = 4;
    private const int XrFormFactorHeadMountedDisplay = 1;
    private const int LoaderInfoStruct = 1;
    private const int RuntimeRequestStruct = 3;

    private static ulong Version(ulong major, ulong minor, ulong patch) => (major << 48) | (minor << 32) | patch;

    [StructLayout(LayoutKind.Sequential)]
    private struct NegotiateLoaderInfo
    {
        public int StructType;
        public uint StructVersion;
        public nuint StructSize;
        public uint MinInterfaceVersion;
        public uint MaxInterfaceVersion;
        public ulong MinApiVersion;
        public ulong MaxApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NegotiateRuntimeRequest
    {
        public int StructType;
        public uint StructVersion;
        public nuint StructSize;
        public uint RuntimeInterfaceVersion;
        public ulong RuntimeApiVersion;
        public nint GetInstanceProcAddr;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ApplicationInfo
    {
        public fixed byte ApplicationName[128];
        public uint ApplicationVersion;
        public fixed byte EngineName[128];
        public uint EngineVersion;
        public ulong ApiVersion;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct InstanceCreateInfo
    {
        public int Type;
        public void* Next;
        public ulong CreateFlags;
        public ApplicationInfo ApplicationInfo;
        public uint EnabledApiLayerCount;
        public byte** EnabledApiLayerNames;
        public uint EnabledExtensionCount;
        public byte** EnabledExtensionNames;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemGetInfo
    {
        public int Type;
        public void* Next;
        public int FormFactor;
    }

    /// <summary>The runtime library a manifest names. A relative path is relative to the manifest's folder; a bare file
    /// name not found there is left for the system's library search, as the OpenXR loader does.</summary>
    public static string RuntimeLibrary(string manifestPath)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var library = document.RootElement.GetProperty("runtime").GetProperty("library_path").GetString();
        if (string.IsNullOrWhiteSpace(library)) throw new InvalidDataException("The OpenXR runtime manifest has no library_path.");
        if (Path.IsPathFullyQualified(library)) return library;
        var folder = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        var local = Path.GetFullPath(Path.Combine(folder, library));
        return library.IndexOfAny(['/', '\\']) >= 0 || File.Exists(local) ? local : library;
    }

    public static HeadsetProbeResult Run(string manifestPath)
    {
        string library;
        try { library = RuntimeLibrary(manifestPath); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException or InvalidDataException)
        { return new(HeadsetPresence.Unknown, "The OpenXR runtime's manifest couldn't be read."); }

        // The library stays loaded: a runtime may keep threads running, and the probe process exits right after.
        if (!NativeLibrary.TryLoad(library, out var handle)) return new(HeadsetPresence.Unknown, "The OpenXR runtime couldn't be loaded.");
        if (!NativeLibrary.TryGetExport(handle, "xrNegotiateLoaderRuntimeInterface", out var negotiateExport))
            return new(HeadsetPresence.Unknown, "The OpenXR runtime has no loader interface.");

        var info = new NegotiateLoaderInfo
        {
            StructType = LoaderInfoStruct, StructVersion = 1, StructSize = (nuint)sizeof(NegotiateLoaderInfo),
            MinInterfaceVersion = 1, MaxInterfaceVersion = 1, MinApiVersion = Version(1, 0, 0), MaxApiVersion = Version(1, 0x3ff, 0xfff),
        };
        var request = new NegotiateRuntimeRequest { StructType = RuntimeRequestStruct, StructVersion = 1, StructSize = (nuint)sizeof(NegotiateRuntimeRequest) };
        var negotiate = (delegate* unmanaged<NegotiateLoaderInfo*, NegotiateRuntimeRequest*, int>)negotiateExport;
        var result = negotiate(&info, &request);
        if (result != XrSuccess || request.GetInstanceProcAddr == 0) return new(HeadsetPresence.Unknown, $"The OpenXR runtime refused to start (error {result}).");

        var createInstance = (delegate* unmanaged<InstanceCreateInfo*, ulong*, int>)Function(request.GetInstanceProcAddr, 0, "xrCreateInstance");
        if (createInstance is null) return new(HeadsetPresence.Unknown, "The OpenXR runtime has no xrCreateInstance.");
        var create = new InstanceCreateInfo { Type = XrTypeInstanceCreateInfo };
        create.ApplicationInfo.ApiVersion = Version(1, 0, 0);
        create.ApplicationInfo.ApplicationVersion = 1;
        var name = Encoding.UTF8.GetBytes("VR AI Director headset check");
        for (var i = 0; i < name.Length; i++) create.ApplicationInfo.ApplicationName[i] = name[i];
        ulong instance;
        result = createInstance(&create, &instance);
        if (result != XrSuccess) return new(HeadsetPresence.Unknown, $"The OpenXR runtime didn't start (error {result}).");

        var destroyInstance = (delegate* unmanaged<ulong, int>)Function(request.GetInstanceProcAddr, instance, "xrDestroyInstance");
        try
        {
            var getSystem = (delegate* unmanaged<ulong, SystemGetInfo*, ulong*, int>)Function(request.GetInstanceProcAddr, instance, "xrGetSystem");
            if (getSystem is null) return new(HeadsetPresence.Unknown, "The OpenXR runtime has no xrGetSystem.");
            var system = new SystemGetInfo { Type = XrTypeSystemGetInfo, FormFactor = XrFormFactorHeadMountedDisplay };
            ulong systemId;
            result = getSystem(instance, &system, &systemId);
            return result switch
            {
                XrSuccess => new(HeadsetPresence.Connected, "The OpenXR runtime found a headset."),
                XrErrorFormFactorUnavailable => new(HeadsetPresence.NotFound, "The OpenXR runtime is running but no headset is connected."),
                _ => new(HeadsetPresence.Unknown, $"The OpenXR runtime couldn't check for a headset (error {result})."),
            };
        }
        finally
        {
            if (destroyInstance is not null) destroyInstance(instance);
        }
    }

    private static nint Function(nint getInstanceProcAddr, ulong instance, string name)
    {
        var get = (delegate* unmanaged<ulong, byte*, nint*, int>)getInstanceProcAddr;
        var bytes = Encoding.ASCII.GetBytes(name + "\0");
        nint function = 0;
        fixed (byte* text = bytes)
            return get(instance, text, &function) == XrSuccess ? function : 0;
    }
}

/// <summary>Runs <see cref="OpenXrProbe"/> in a child process (the app itself, started with <see cref="OpenXrProbe.Argument"/>),
/// with a time limit, and reads its one-line answer.</summary>
public static class HeadsetProbeProcess
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public static HeadsetProbeResult Run(string fileName, IEnumerable<string> arguments, TimeSpan? timeout = null)
    {
        var start = new ProcessStartInfo(fileName) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return new(HeadsetPresence.Unknown, "The headset check couldn't start.");
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(timeout ?? Timeout))
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                return new(HeadsetPresence.Unknown, "The headset check took too long.");
            }
            return output.Wait(TimeSpan.FromSeconds(2)) ? HeadsetProbeResult.Parse(output.Result) : new(HeadsetPresence.Unknown, "The headset check gave no answer.");
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            return new(HeadsetPresence.Unknown, "The headset check couldn't start.");
        }
    }
}
