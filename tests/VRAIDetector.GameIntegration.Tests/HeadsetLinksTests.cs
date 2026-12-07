using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class HeadsetLinksTests
{
    /// <summary>A simulated Windows PC: which headset apps are installed and running, and the OpenXR runtime.</summary>
    internal sealed class SimulatedPc : IHeadsetSystem
    {
        public string? Runtime;
        public string? Meta, SteamVr, VirtualDesktop;
        public readonly HashSet<string> Processes = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> Started = [];
        public bool StartWorks = true;
        public string? ActiveOpenXrRuntime() => Runtime;
        public string? MetaQuestLinkFolder() => Meta;
        public string? SteamVrFolder() => SteamVr;
        public string? VirtualDesktopStreamer() => VirtualDesktop;
        public bool IsRunning(string processName) => Processes.Contains(processName);
        public bool Start(string target) { Started.Add(target); return StartWorks; }
        /// <summary>The headset as the runtime reports it; null keeps the interface's default (can't check).</summary>
        public Func<string, HeadsetProbeResult>? Probe;
        public int Probes;
        public HeadsetProbeResult ProbeHeadset(string runtimeManifest)
        {
            Probes++;
            return Probe?.Invoke(runtimeManifest) ?? new HeadsetProbeResult(HeadsetPresence.Unknown, "");
        }
    }

    [Fact]
    public void A_PC_without_headset_apps_offers_each_one_to_install()
    {
        var status = new HeadsetLinks(new SimulatedPc()).Check();
        Assert.Null(status.OpenXrRuntimeName);
        Assert.False(status.AnyRunning);
        Assert.Null(status.Running);
        Assert.Equal([HeadsetLinkKind.MetaQuestLink, HeadsetLinkKind.SteamVR, HeadsetLinkKind.VirtualDesktop], status.Links.Select(l => l.Kind));
        Assert.All(status.Links, l => { Assert.False(l.Installed); Assert.StartsWith("https://", l.InstallUrl); });
    }

    [Fact]
    public void Quest_Link_running_as_the_OpenXR_runtime_is_ready()
    {
        var pc = new SimulatedPc { Runtime = @"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json", Meta = @"C:\Program Files\Oculus" };
        pc.Processes.Add("OVRServer_x64");
        var status = new HeadsetLinks(pc).Check();
        Assert.Equal("Meta Quest Link", status.OpenXrRuntimeName);
        Assert.Equal(HeadsetLinkKind.MetaQuestLink, status.Running?.Kind);
        Assert.True(status.Links[0].IsActiveOpenXr);
        Assert.Null(status.RuntimeMismatch);
    }

    [Fact]
    public void Warns_when_OpenXR_games_would_open_in_a_different_runtime()
    {
        var pc = new SimulatedPc { Runtime = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json", Meta = @"C:\Program Files\Oculus" };
        pc.Processes.Add("OculusClient");
        var status = new HeadsetLinks(pc).Check();
        Assert.Equal("SteamVR", status.OpenXrRuntimeName);
        Assert.Equal(HeadsetLinkKind.MetaQuestLink, status.RuntimeMismatch?.Kind);
        // SteamVR running as the runtime is preferred as the "running" app over another running app.
        pc.SteamVr = @"D:\SteamLibrary\steamapps\common\SteamVR";
        pc.Processes.Add("vrserver");
        status = new HeadsetLinks(pc).Check();
        Assert.Equal(HeadsetLinkKind.SteamVR, status.Running?.Kind);
        Assert.Null(status.RuntimeMismatch);
    }

    [Theory]
    [InlineData(@"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json", "Meta Quest Link")]
    [InlineData(@"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json", "SteamVR")]
    [InlineData(@"C:\Program Files\Virtual Desktop Streamer\OpenXR\virtualdesktop-openxr.json", "Virtual Desktop")]
    [InlineData(@"C:\WINDOWS\system32\MixedRealityRuntime.json", "Windows Mixed Reality")]
    [InlineData(@"C:\Program Files\PICO Connect\openxr\pico_openxr.json", "PICO Connect")]
    [InlineData(@"C:\Runtimes\custom_runtime.json", "custom_runtime")]
    public void Names_common_OpenXR_runtimes(string manifest, string name) => Assert.Equal(name, HeadsetLinks.RuntimeName(manifest));

    [Fact]
    public void Starts_each_app_the_right_way()
    {
        var pc = new SimulatedPc { Meta = @"C:\Program Files\Oculus", VirtualDesktop = @"C:\Program Files\Virtual Desktop Streamer\VirtualDesktop.Streamer.exe" };
        var links = new HeadsetLinks(pc);
        Assert.True(links.Start(HeadsetLinkKind.MetaQuestLink));
        Assert.True(links.Start(HeadsetLinkKind.SteamVR));
        Assert.True(links.Start(HeadsetLinkKind.VirtualDesktop));
        Assert.Equal(Path.Combine(@"C:\Program Files\Oculus", "Support", "oculus-client", "OculusClient.exe"), pc.Started[0]);
        Assert.Equal("steam://run/250820", pc.Started[1]);
        Assert.EndsWith("VirtualDesktop.Streamer.exe", pc.Started[2]);
        // An app that isn't installed is not started.
        Assert.False(new HeadsetLinks(new SimulatedPc()).Start(HeadsetLinkKind.MetaQuestLink));
    }
}
