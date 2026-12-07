using VRAIDetector.GameIntegration;
using VRAIDetector.Tests.Simulation;
using Xunit;

namespace VRAIDetector.App.Tests;

/// <summary>The real app started the way the headset check starts it (a copy of itself with --headset-probe), against a
/// real native runtime library: the answer comes back through the process's output.</summary>
public sealed class HeadsetProbeProcessTests
{
    public sealed class ProbeFactAttribute : FactAttribute
    {
        public ProbeFactAttribute() { if (FakeOpenXrRuntime.Unavailable is { } reason) Skip = reason; }
    }

    private static HeadsetProbeResult RunApp(string manifest)
    {
        var app = typeof(MainWindow).Assembly.Location;
        var dotnet = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet";
        return HeadsetProbeProcess.Run(dotnet, [app, OpenXrProbe.Argument, manifest], TimeSpan.FromSeconds(30));
    }

    [ProbeFact]
    public void The_app_reports_a_connected_headset_from_a_child_process()
    {
        using var runtime = new FakeOpenXrRuntime("connected");
        Assert.Equal(HeadsetPresence.Connected, RunApp(runtime.Manifest).Presence);
        Assert.Equal(["negotiate", "create VR AI Director headset check", "get-system", "destroy"], runtime.RuntimeCalls);
    }

    [ProbeFact]
    public void The_app_reports_a_missing_headset_from_a_child_process()
    {
        using var runtime = new FakeOpenXrRuntime("absent");
        Assert.Equal(HeadsetPresence.NotFound, RunApp(runtime.Manifest).Presence);
    }

    [Fact]
    public void A_check_that_hangs_is_stopped_and_unknown()
    {
        if (OperatingSystem.IsWindows()) return;
        var started = DateTime.UtcNow;
        var result = HeadsetProbeProcess.Run("/bin/sleep", ["30"], TimeSpan.FromMilliseconds(300));
        Assert.Equal(new HeadsetProbeResult(HeadsetPresence.Unknown, "The headset check took too long."), result);
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void A_check_that_cant_start_is_unknown() =>
        Assert.Equal(HeadsetPresence.Unknown, HeadsetProbeProcess.Run("/no/such/headset-check", []).Presence);
}
