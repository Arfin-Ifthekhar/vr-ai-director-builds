using VRAIDetector.Media;
using Xunit;

namespace VRAIDetector.Media.Tests;

/// <summary>The game's picture comes from window capture through Windows Graphics Capture: nothing is injected
/// into the game, so a game or hook problem can't take the app down.</summary>
public sealed class WindowCaptureTests
{
    [Fact]
    public void Capture_uses_window_capture_with_windows_graphics_capture()
    {
        Assert.Equal("window_capture", EmbeddedMediaEngine.CaptureSourceId);
        Assert.Equal(2, EmbeddedMediaEngine.WindowCaptureMethodWgc);
    }

    [Fact]
    public void The_engine_no_longer_creates_an_injecting_game_capture()
    {
        var source = File.ReadAllText(Path.Combine(FindRepo(), "src", "VRAIDetector.Media", "EmbeddedMediaEngine.cs"));
        Assert.DoesNotContain("obs_source_create(\"game_capture\"", source);
        Assert.DoesNotContain("ListProperty(\"game_capture\"", source);
    }

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VRAIDetector.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }
}
