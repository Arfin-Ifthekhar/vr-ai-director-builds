using VRAIDetector.Core;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>A run that never closed normally (a native crash in the video engine never reaches .NET's crash handler)
/// is reported at the next start with its last log lines; a normal close or a second running copy is not.</summary>
public sealed class UncleanExitTests
{
    [Fact]
    public void A_run_that_never_ended_is_reported_with_its_last_lines()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var first = new AppLog(temp.Path);
        Assert.Null(first.BeginRun(100, _ => false));
        first.Info("Capture", "Starting window capture of \"VGun\"…");
        // The process died here: no EndRun.
        var second = new AppLog(temp.Path);
        var report = second.BeginRun(200, _ => false);
        Assert.NotNull(report);
        Assert.NotNull(report.StartedAt);
        Assert.Equal("Starting window capture of \"VGun\"…", report.LastEntries[^1].Message);
    }

    [Fact]
    public void A_normal_close_is_not_reported()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var first = new AppLog(temp.Path);
        first.BeginRun(100, _ => false);
        first.Info("App", "closing");
        first.EndRun();
        Assert.Null(new AppLog(temp.Path).BeginRun(200, _ => false));
    }

    [Fact]
    public void A_second_copy_of_the_app_does_not_report_the_first_as_crashed()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        new AppLog(temp.Path).BeginRun(100, _ => false);
        Assert.Null(new AppLog(temp.Path).BeginRun(200, id => id == 100));
    }

    [Fact]
    public void Only_the_last_lines_are_kept()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var first = new AppLog(temp.Path);
        first.BeginRun(100, _ => false);
        for (var i = 0; i < 50; i++) first.Info("Test", "line " + i);
        var report = new AppLog(temp.Path).BeginRun(200, _ => false, lastEntries: 10);
        Assert.Equal(10, report!.LastEntries.Count);
        Assert.Equal("line 49", report.LastEntries[^1].Message);
    }

    [Fact]
    public void A_memory_only_log_never_reports()
    {
        var log = new AppLog(null);
        Assert.Null(log.BeginRun(1, _ => false));
        log.EndRun();
    }
}
