using VRAIDetector.Core;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>Settings → Log history keeps what happened across restarts, never keeps a stream key, and stays bounded.</summary>
public sealed class AppLogTests
{
    [Fact]
    public void Entries_survive_a_restart_newest_first()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var log = new AppLog(temp.Path);
        log.Info("App", "started");
        log.Error("Video engine", "D3D11 video initialization failed (libobs code -1).\nlibobs reported: Failed to create device");
        var reopened = new AppLog(temp.Path);
        var recent = reopened.Recent();
        Assert.Equal(2, recent.Count);
        Assert.Equal(LogLevel.Error, recent[0].Level);
        Assert.Equal("Video engine", recent[0].Area);
        Assert.Contains("libobs reported", recent[0].Message);
        Assert.DoesNotContain("\n", recent[0].Message); // one entry per line in the file
        Assert.Contains("ERROR    Video engine: D3D11", reopened.Export());
    }

    [Fact]
    public async Task Copy_diagnostics_includes_adapter_and_native_trace_alongside_current_health()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var log = new AppLog(temp.Path);
        await File.WriteAllTextAsync(log.StartupDiagnosticsPath!, "Adapters: Intel, NVIDIA\nD3D11 feature level 11");
        log.AddSecret("redaction-fixture");
        var output = await log.ExportStartupDiagnosticsAsync("VR AI Director", ["reset failed", "redaction-fixture"]);
        Assert.Contains("reset failed", output);
        Assert.Contains("Adapters: Intel, NVIDIA\nD3D11 feature level 11", output);
        Assert.Contains("[REDACTED]", output);
        Assert.DoesNotContain("redaction-fixture", output);
    }

    [Fact]
    public async Task Copy_diagnostics_preserves_health_when_no_trace_was_created()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var output = await new AppLog(temp.Path).ExportStartupDiagnosticsAsync("VR AI Director", ["Runtime unavailable"]);
        Assert.Contains("Runtime unavailable", output);
        Assert.Contains("Startup trace unavailable", output);
    }

    [Fact]
    public void Secrets_are_never_kept()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var log = new AppLog(temp.Path);
        log.AddSecret("abcd-efgh-ijkl-mnop");
        log.Error("Go live", "Failed: rtmps://a.rtmps.youtube.com/live2/abcd-efgh-ijkl-mnop refused");
        Assert.DoesNotContain("abcd-efgh-ijkl-mnop", log.Export());
        Assert.DoesNotContain("abcd-efgh-ijkl-mnop", File.ReadAllText(log.FilePath!));
        Assert.Contains("[REDACTED]", log.Recent()[0].Message);
    }

    [Fact]
    public void The_file_rotates_and_clear_removes_everything()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var log = new AppLog(temp.Path);
        var line = new string('x', 1500);
        for (var i = 0; i < 400; i++) log.Info("Test", line);
        Assert.True(new FileInfo(log.FilePath!).Length <= AppLog.MaxFileBytes + 4096);
        Assert.True(File.Exists(log.PreviousFilePath));
        log.Clear();
        Assert.Empty(log.Recent());
        Assert.False(File.Exists(log.FilePath));
        Assert.Empty(new AppLog(temp.Path).Recent());
    }
}
