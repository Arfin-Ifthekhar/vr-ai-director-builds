using System.Diagnostics;

namespace VRAIDetector.GameIntegration;

/// <summary>The PC apps that connect a VR headset to Windows games.</summary>
public enum HeadsetLinkKind { MetaQuestLink, SteamVR, VirtualDesktop }

/// <summary>One headset app on this PC: whether it is installed and running, and whether it is the OpenXR runtime that
/// OpenXR games (such as First Hand and North Star) open in.</summary>
public sealed record HeadsetLink(HeadsetLinkKind Kind, string Name, string Headsets, bool Installed, bool Running, bool IsActiveOpenXr, string InstallUrl);

public sealed record HeadsetStatus(string? OpenXrRuntimeName, IReadOnlyList<HeadsetLink> Links, HeadsetPresence Presence = HeadsetPresence.Unknown)
{
    public HeadsetLink? Running => Links.FirstOrDefault(l => l.Running && l.IsActiveOpenXr) ?? Links.FirstOrDefault(l => l.Running);
    public bool AnyRunning => Links.Any(l => l.Running);
    /// <summary>A headset app is running but OpenXR games would open in a different runtime.</summary>
    public HeadsetLink? RuntimeMismatch => Links.Any(l => l.Running && l.IsActiveOpenXr) || OpenXrRuntimeName is null ? null : Links.FirstOrDefault(l => l.Running);
    /// <summary>The headset app is running and its OpenXR runtime confirmed a headset is connected.</summary>
    public bool HeadsetConnected => Running is not null && Presence == HeadsetPresence.Connected;
    /// <summary>The headset app is running but its OpenXR runtime has no headset.</summary>
    public bool HeadsetMissing => Running is not null && Presence == HeadsetPresence.NotFound;
}

/// <summary>How <see cref="HeadsetLinks.Check"/> treats the headset check, which starts a short-lived process.</summary>
public enum HeadsetCheck
{
    /// <summary>Reuse the last answer while it is recent (<see cref="HeadsetLinks.ProbeInterval"/>).</summary>
    Cached,
    /// <summary>Ask the runtime now.</summary>
    Fresh,
    /// <summary>Don't ask the runtime (for example while a game is running); keep the last answer.</summary>
    NoProbe,
}

/// <summary>What the headset check reads from Windows. Replaced in tests.</summary>
public interface IHeadsetSystem
{
    /// <summary>The manifest path of the active OpenXR runtime (HKLM\SOFTWARE\Khronos\OpenXR\1, ActiveRuntime).</summary>
    string? ActiveOpenXrRuntime();
    string? MetaQuestLinkFolder();
    string? SteamVrFolder();
    string? VirtualDesktopStreamer();
    bool IsRunning(string processName);
    bool Start(string target);
    /// <summary>Asks the OpenXR runtime in this manifest whether a headset is connected.</summary>
    HeadsetProbeResult ProbeHeadset(string runtimeManifest) => new(HeadsetPresence.Unknown, "The headset can't be checked here.");
}

/// <summary>Finds and starts the PC apps that connect headsets: Meta Quest Link (cable or Air Link), SteamVR (Steam Link,
/// Valve Index, HTC Vive, Pico and Windows Mixed Reality through SteamVR) and Virtual Desktop.</summary>
public sealed class HeadsetLinks(IHeadsetSystem? system = null, TimeProvider? clock = null)
{
    public const string SteamVrAppId = "250820";
    /// <summary>How long a headset answer is reused before the runtime is asked again.</summary>
    public static readonly TimeSpan ProbeInterval = TimeSpan.FromSeconds(20);
    private readonly IHeadsetSystem _system = system ?? new WindowsHeadsetSystem();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Lock _probeGate = new();
    private (string Runtime, HeadsetPresence Presence, DateTimeOffset At)? _lastProbe;

    /// <summary>The headset apps, and whether the headset itself is connected. The headset is only checked when the app
    /// that is the active OpenXR runtime is already running, because asking a runtime that isn't running would start it
    /// (SteamVR does).</summary>
    public HeadsetStatus Check(HeadsetCheck check = HeadsetCheck.Cached)
    {
        var runtime = _system.ActiveOpenXrRuntime();
        var runtimeFile = runtime is null ? "" : Path.GetFileName(runtime.Replace('\\', '/')).ToLowerInvariant();
        bool Active(params string[] markers) => runtime is not null && markers.Any(m => runtimeFile.Contains(m, StringComparison.Ordinal) || runtime.Contains(m, StringComparison.OrdinalIgnoreCase));
        var links = new[]
        {
            new HeadsetLink(HeadsetLinkKind.MetaQuestLink, "Meta Quest Link", "Meta Quest 2, 3, 3S and Pro, with a USB cable or Air Link",
                _system.MetaQuestLinkFolder() is not null, _system.IsRunning("OVRServer_x64") || _system.IsRunning("OculusClient"),
                Active("oculus_openxr", "oculus"), "https://www.meta.com/quest/setup/"),
            new HeadsetLink(HeadsetLinkKind.SteamVR, "SteamVR", "Valve Index, HTC Vive, Pico, Windows Mixed Reality, and Quest through Steam Link",
                _system.SteamVrFolder() is not null, _system.IsRunning("vrserver") || _system.IsRunning("vrmonitor"),
                Active("steamxr", "steamvr"), "https://store.steampowered.com/app/250820/"),
            new HeadsetLink(HeadsetLinkKind.VirtualDesktop, "Virtual Desktop", "Meta Quest and Pico over Wi-Fi (the Virtual Desktop headset app is sold separately)",
                _system.VirtualDesktopStreamer() is not null, _system.IsRunning("VirtualDesktop.Streamer"),
                Active("virtualdesktop", "vdxr"), "https://www.vrdesktop.net/"),
        };
        var presence = HeadsetPresence.Unknown;
        if (runtime is not null && links.Any(l => l.Running && l.IsActiveOpenXr)) presence = Presence(runtime, check);
        else lock (_probeGate) _lastProbe = null;
        return new HeadsetStatus(runtime is null ? null : RuntimeName(runtime), links, presence);
    }

    private HeadsetPresence Presence(string runtime, HeadsetCheck check)
    {
        // One check at a time: the timer and a launch can ask together, and the second one reuses the first's answer.
        lock (_probeGate)
        {
            var now = _clock.GetUtcNow();
            var last = _lastProbe is { } previous && previous.Runtime == runtime ? previous : ((string, HeadsetPresence, DateTimeOffset)?)null;
            if (check == HeadsetCheck.NoProbe) return last?.Item2 ?? HeadsetPresence.Unknown;
            if (check == HeadsetCheck.Cached && last is { } recent && now - recent.Item3 < ProbeInterval) return recent.Item2;
            HeadsetPresence presence;
            try { presence = _system.ProbeHeadset(runtime).Presence; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { presence = HeadsetPresence.Unknown; }
            _lastProbe = (runtime, presence, _clock.GetUtcNow());
            return presence;
        }
    }

    /// <summary>A readable name for the OpenXR runtime manifest Windows points to.</summary>
    public static string RuntimeName(string manifestPath)
    {
        var path = manifestPath.Replace('\\', '/').ToLowerInvariant();
        var file = Path.GetFileNameWithoutExtension(path);
        if (path.Contains("oculus")) return "Meta Quest Link";
        if (path.Contains("steamxr") || path.Contains("steamvr")) return "SteamVR";
        if (path.Contains("virtualdesktop") || path.Contains("vdxr")) return "Virtual Desktop";
        if (path.Contains("mixedrealityruntime")) return "Windows Mixed Reality";
        if (path.Contains("pico")) return "PICO Connect";
        if (path.Contains("vive")) return "VIVE";
        if (path.Contains("varjo")) return "Varjo";
        return file.Length > 0 ? file : "Unknown runtime";
    }

    /// <summary>Opens the headset app. SteamVR starts through Steam.</summary>
    public bool Start(HeadsetLinkKind kind) => kind switch
    {
        HeadsetLinkKind.MetaQuestLink => _system.MetaQuestLinkFolder() is { } meta && _system.Start(Path.Combine(meta, "Support", "oculus-client", "OculusClient.exe")),
        HeadsetLinkKind.SteamVR => _system.Start($"steam://run/{SteamVrAppId}"),
        HeadsetLinkKind.VirtualDesktop => _system.VirtualDesktopStreamer() is { } streamer && _system.Start(streamer),
        _ => false,
    };

    /// <summary>Opens the place to get the app: Steam's own install dialog for SteamVR, otherwise the maker's page.</summary>
    public bool Install(HeadsetLink link) =>
        link.Kind == HeadsetLinkKind.SteamVR && new SteamLibrary().SteamExecutable() is not null ? _system.Start($"steam://install/{SteamVrAppId}") : _system.Start(link.InstallUrl);
}

/// <summary>Reads the registry, install folders and running processes on Windows. On other systems nothing is found.</summary>
public sealed class WindowsHeadsetSystem : IHeadsetSystem
{
    public string? ActiveOpenXrRuntime()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Khronos\OpenXR\1", "ActiveRuntime", null) as string; }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { return null; }
    }

    public string? MetaQuestLinkFolder()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var candidates = new List<string>();
        try
        {
            if (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Oculus VR, LLC\Oculus", "Base", null) is string registered) candidates.Add(registered);
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
        candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Oculus"));
        return candidates.Where(Path.IsPathFullyQualified).FirstOrDefault(c => File.Exists(Path.Combine(c, "Support", "oculus-client", "OculusClient.exe")));
    }

    public string? SteamVrFolder()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try { return new SteamLibrary().FindGameDirectory(HeadsetLinks.SteamVrAppId); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }

    public string? VirtualDesktopStreamer()
    {
        if (!OperatingSystem.IsWindows()) return null;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Virtual Desktop Streamer", "VirtualDesktop.Streamer.exe");
        return File.Exists(path) ? path : null;
    }

    public bool IsRunning(string processName)
    {
        try
        {
            var processes = Process.GetProcessesByName(processName);
            foreach (var p in processes) p.Dispose();
            return processes.Length > 0;
        }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>Runs the check in a child copy of this app (<see cref="OpenXrProbe.Argument"/>), so the runtime's DLL
    /// never loads into the app itself.</summary>
    public HeadsetProbeResult ProbeHeadset(string runtimeManifest) =>
        Environment.ProcessPath is { } app ? HeadsetProbeProcess.Run(app, [OpenXrProbe.Argument, runtimeManifest])
            : new(HeadsetPresence.Unknown, "The headset check couldn't start.");

    public bool Start(string target)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException or PlatformNotSupportedException) { return false; }
    }
}
