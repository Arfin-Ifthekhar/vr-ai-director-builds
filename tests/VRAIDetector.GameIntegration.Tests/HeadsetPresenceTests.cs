using VRAIDetector.GameIntegration;
using VRAIDetector.Tests.Simulation;
using Xunit;
using static VRAIDetector.GameIntegration.Tests.HeadsetLinksTests;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class FakeRuntimeFactAttribute : FactAttribute
{
    public FakeRuntimeFactAttribute() { if (FakeOpenXrRuntime.Unavailable is { } reason) Skip = reason; }
}

/// <summary>The headset check against a real native OpenXR runtime library (a fake one built from fake_openxr_runtime.c)
/// that validates every struct the way a runtime receives them.</summary>
public sealed class OpenXrProbeTests
{
    [FakeRuntimeFact]
    public void A_runtime_with_a_headset_reports_it_connected_and_is_closed_again()
    {
        using var runtime = new FakeOpenXrRuntime("connected");
        var result = OpenXrProbe.Run(runtime.Manifest);
        Assert.Equal(HeadsetPresence.Connected, result.Presence);
        // Negotiate, create an instance under the app's name, ask for a headset, close it. No session: nothing shows in the headset.
        Assert.Equal(["negotiate", "create VR AI Director headset check", "get-system", "destroy"], runtime.RuntimeCalls);
    }

    [FakeRuntimeFact]
    public void A_runtime_without_a_headset_reports_it_missing()
    {
        using var runtime = new FakeOpenXrRuntime("absent");
        var result = OpenXrProbe.Run(runtime.Manifest);
        Assert.Equal(HeadsetPresence.NotFound, result.Presence);
        Assert.Contains("no headset", result.Detail);
        Assert.Equal("destroy", runtime.RuntimeCalls[^1]);
    }

    [FakeRuntimeFact]
    public void A_runtime_that_fails_to_start_is_unknown_not_missing()
    {
        using var runtime = new FakeOpenXrRuntime("fail-create");
        var result = OpenXrProbe.Run(runtime.Manifest);
        Assert.Equal(HeadsetPresence.Unknown, result.Presence);
        Assert.Contains("error -2", result.Detail);
        Assert.DoesNotContain("get-system", runtime.RuntimeCalls);
    }

    [FakeRuntimeFact]
    public void A_runtime_in_another_folder_is_found_from_an_absolute_manifest_path()
    {
        using var runtime = new FakeOpenXrRuntime("connected");
        var absolute = Path.Combine(runtime.RuntimeFolder, "libfake_openxr" + (OperatingSystem.IsMacOS() ? ".dylib" : ".so"));
        var manifest = Path.Combine(runtime.Folder, "absolute.json");
        File.WriteAllText(manifest, $$$"""{"runtime":{"library_path":{{{System.Text.Json.JsonSerializer.Serialize(absolute)}}}}}""");
        Assert.Equal(HeadsetPresence.Connected, OpenXrProbe.Run(manifest).Presence);
    }

    [Fact]
    public void Missing_or_broken_runtimes_are_unknown()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vraid-xr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            Assert.Equal(HeadsetPresence.Unknown, OpenXrProbe.Run(Path.Combine(folder, "nothing.json")).Presence);
            File.WriteAllText(Path.Combine(folder, "bad.json"), "{ not json");
            Assert.Equal(HeadsetPresence.Unknown, OpenXrProbe.Run(Path.Combine(folder, "bad.json")).Presence);
            File.WriteAllText(Path.Combine(folder, "nolib.json"), """{"runtime":{"name":"x"}}""");
            Assert.Equal(HeadsetPresence.Unknown, OpenXrProbe.Run(Path.Combine(folder, "nolib.json")).Presence);
            File.WriteAllText(Path.Combine(folder, "gone.json"), """{"runtime":{"library_path":"./missing_runtime.dll"}}""");
            Assert.Equal("The OpenXR runtime couldn't be loaded.", OpenXrProbe.Run(Path.Combine(folder, "gone.json")).Detail);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void Library_paths_resolve_like_the_OpenXR_loader()
    {
        var folder = Path.Combine(Path.GetTempPath(), "vraid-xr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var manifest = Path.Combine(folder, "rt.json");
            File.WriteAllText(manifest, """{"runtime":{"library_path":"./bin/rt.dll"}}""");
            Assert.Equal(Path.GetFullPath(Path.Combine(folder, "bin", "rt.dll")), OpenXrProbe.RuntimeLibrary(manifest));
            // A bare file name that isn't beside the manifest is left to the system's library search.
            File.WriteAllText(manifest, """{"runtime":{"library_path":"system_rt.dll"}}""");
            Assert.Equal("system_rt.dll", OpenXrProbe.RuntimeLibrary(manifest));
            File.WriteAllText(Path.Combine(folder, "system_rt.dll"), "");
            Assert.Equal(Path.Combine(folder, "system_rt.dll"), OpenXrProbe.RuntimeLibrary(manifest));
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void The_probe_answer_survives_runtime_chatter_and_rejects_garbage()
    {
        var connected = new HeadsetProbeResult(HeadsetPresence.Connected, "found\r\nit");
        var output = "[Runtime] starting\n" + connected.Serialize() + "\n[Runtime] bye\n";
        Assert.Equal(new HeadsetProbeResult(HeadsetPresence.Connected, "found it"), HeadsetProbeResult.Parse(output));
        Assert.Equal(HeadsetPresence.Unknown, HeadsetProbeResult.Parse(null).Presence);
        Assert.Equal(HeadsetPresence.Unknown, HeadsetProbeResult.Parse("VRAID-HEADSET Maybe|x").Presence);
        Assert.Equal(HeadsetPresence.Unknown, HeadsetProbeResult.Parse("VRAID-HEADSET 7|x").Presence);
        Assert.Equal(HeadsetPresence.NotFound, HeadsetProbeResult.Parse("VRAID-HEADSET NotFound").Presence);
    }
}

/// <summary>When the app asks the runtime, how often, and what it does with the answer.</summary>
public sealed class HeadsetPresenceTests
{
    private const string MetaRuntime = @"C:\Program Files\Oculus\Support\oculus-runtime\oculus_openxr_64.json";
    private const string SteamRuntime = @"C:\Program Files (x86)\Steam\steamapps\common\SteamVR\steamxr_win64.json";

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static SimulatedPc QuestPc(HeadsetPresence headset)
    {
        var pc = new SimulatedPc { Runtime = MetaRuntime, Meta = @"C:\Program Files\Oculus", Probe = _ => new HeadsetProbeResult(headset, "") };
        pc.Processes.Add("OVRServer_x64");
        return pc;
    }

    [Fact]
    public void The_runtime_is_never_asked_when_its_app_is_not_running()
    {
        // Asking SteamVR's runtime would start SteamVR, so nothing is asked until the player starts it.
        var pc = new SimulatedPc { Runtime = SteamRuntime, SteamVr = @"C:\SteamVR", Probe = _ => new(HeadsetPresence.Connected, "") };
        var status = new HeadsetLinks(pc).Check(HeadsetCheck.Fresh);
        Assert.Equal(0, pc.Probes);
        Assert.Equal(HeadsetPresence.Unknown, status.Presence);
        Assert.False(status.HeadsetConnected);
    }

    [Fact]
    public void A_running_app_that_isnt_the_OpenXR_runtime_cant_be_asked()
    {
        var pc = new SimulatedPc { Runtime = SteamRuntime, Meta = @"C:\Program Files\Oculus", Probe = _ => new(HeadsetPresence.Connected, "") };
        pc.Processes.Add("OVRServer_x64");
        var status = new HeadsetLinks(pc).Check(HeadsetCheck.Fresh);
        Assert.Equal(0, pc.Probes);
        Assert.Equal(HeadsetLinkKind.MetaQuestLink, status.RuntimeMismatch?.Kind);
        Assert.Equal(HeadsetPresence.Unknown, status.Presence);
    }

    [Theory]
    [InlineData(HeadsetPresence.Connected, true, false)]
    [InlineData(HeadsetPresence.NotFound, false, true)]
    [InlineData(HeadsetPresence.Unknown, false, false)]
    public void The_answer_decides_connected_or_missing(HeadsetPresence headset, bool connected, bool missing)
    {
        var pc = QuestPc(headset);
        var status = new HeadsetLinks(pc).Check();
        Assert.Equal(1, pc.Probes);
        Assert.Equal((connected, missing), (status.HeadsetConnected, status.HeadsetMissing));
        Assert.True(status.AnyRunning);
    }

    [Fact]
    public void Answers_are_reused_for_twenty_seconds_and_not_asked_for_during_a_game()
    {
        var clock = new Clock();
        var presence = HeadsetPresence.Connected;
        var pc = QuestPc(HeadsetPresence.Connected);
        pc.Probe = _ => new(presence, "");
        var links = new HeadsetLinks(pc, clock);

        Assert.True(links.Check().HeadsetConnected);
        presence = HeadsetPresence.NotFound;
        clock.Now += TimeSpan.FromSeconds(19);
        Assert.True(links.Check().HeadsetConnected); // the 4-second watch reuses the answer
        Assert.Equal(1, pc.Probes);
        clock.Now += TimeSpan.FromSeconds(2);
        Assert.True(links.Check().HeadsetMissing);
        Assert.Equal(2, pc.Probes);

        // Check again and the pre-launch check always ask.
        presence = HeadsetPresence.Connected;
        Assert.True(links.Check(HeadsetCheck.Fresh).HeadsetConnected);
        Assert.Equal(3, pc.Probes);

        // While a game runs the runtime isn't touched, and the last answer stays.
        presence = HeadsetPresence.NotFound;
        clock.Now += TimeSpan.FromMinutes(10);
        Assert.True(links.Check(HeadsetCheck.NoProbe).HeadsetConnected);
        Assert.Equal(3, pc.Probes);
    }

    [Fact]
    public void Restarting_the_headset_app_forgets_the_old_answer()
    {
        var clock = new Clock();
        var pc = QuestPc(HeadsetPresence.Connected);
        var links = new HeadsetLinks(pc, clock);
        Assert.True(links.Check().HeadsetConnected);
        pc.Processes.Clear();
        Assert.False(links.Check().AnyRunning);
        pc.Processes.Add("OVRServer_x64");
        Assert.Equal(HeadsetPresence.Unknown, links.Check(HeadsetCheck.NoProbe).Presence);
        Assert.True(links.Check().HeadsetConnected);
        Assert.Equal(2, pc.Probes);
    }

    [Fact]
    public void A_check_that_throws_is_unknown()
    {
        var pc = QuestPc(HeadsetPresence.Connected);
        pc.Probe = _ => throw new IOException("pipe broke");
        var status = new HeadsetLinks(pc).Check();
        Assert.Equal(HeadsetPresence.Unknown, status.Presence);
        Assert.Equal(HeadsetLinkKind.MetaQuestLink, status.Running?.Kind);
    }

    [FakeRuntimeFact]
    public void Turning_the_headset_off_and_on_is_seen_through_a_real_runtime_library()
    {
        using var runtime = new FakeOpenXrRuntime("connected");
        var pc = new SimulatedPc { Runtime = MetaRuntime, Meta = @"C:\Program Files\Oculus", Probe = _ => OpenXrProbe.Run(runtime.Manifest) };
        pc.Processes.Add("OVRServer_x64");
        var links = new HeadsetLinks(pc);
        Assert.True(links.Check().HeadsetConnected);
        runtime.SetMode("absent");
        Assert.True(links.Check(HeadsetCheck.Fresh).HeadsetMissing);
        runtime.SetMode("connected");
        Assert.True(links.Check(HeadsetCheck.Fresh).HeadsetConnected);
        Assert.DoesNotContain("session", runtime.RuntimeCalls);
        Assert.Equal(runtime.RuntimeCalls.Count(c => c.StartsWith("create")), runtime.RuntimeCalls.Count(c => c == "destroy"));
    }
}
