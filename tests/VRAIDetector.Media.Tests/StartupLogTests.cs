using System.Reflection;
using System.Runtime.InteropServices;
using VRAIDetector.Media;
using Xunit;

namespace VRAIDetector.Media.Tests;

/// <summary>A failed engine start used to say only "D3D11 video initialization failed (libobs code -1)", which has
/// several causes. libobs's own errors from start-up are now kept and shown; everything else stays dropped.</summary>
public sealed class StartupLogTests
{
    private static void Log(EmbeddedMediaEngine engine, int level, string text)
    {
        var format = Marshal.StringToCoTaskMemUTF8(text);
        try { typeof(EmbeddedMediaEngine).GetMethod("NativeLog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(engine, [level, format, (nint)0, (nint)0]); }
        finally { Marshal.FreeCoTaskMem(format); }
    }

    private static void Capturing(EmbeddedMediaEngine engine, bool on)
        => typeof(EmbeddedMediaEngine).GetField("_captureStartupLog", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, on);

    [Fact]
    public async Task Startup_errors_are_kept_and_info_or_later_lines_are_not()
    {
        await using var engine = new EmbeddedMediaEngine();
        Log(engine, 100, "Not captured before start-up");
        Capturing(engine, true);
        Log(engine, 100, "Failed to create D3D11 device");
        Log(engine, 200, "Adapter 0 does not support feature level 11.0");
        Log(engine, 300, "Loading module: win-capture.dll");
        Capturing(engine, false);
        Log(engine, 100, "rtmp: connecting with key secret-key");

        var summary = engine.StartupLogSummary();
        Assert.Contains("Failed to create D3D11 device", summary);
        Assert.Contains("feature level 11.0", summary);
        Assert.DoesNotContain("Loading module", summary);
        Assert.DoesNotContain("Not captured", summary);
        Assert.DoesNotContain("secret-key", summary);
    }

    [Fact]
    public async Task Native_callback_writes_info_and_errors_to_startup_file_only()
    {
        string folder = Path.Combine(Path.GetTempPath(), "vrad-native-log-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "logs", "libobs-startup.txt");
        await using var engine = new EmbeddedMediaEngine();
        using var diagnostic = new StartupDiagnostics(path, () => null);
        try
        {
            diagnostic.Begin();
            typeof(EmbeddedMediaEngine).GetField("_startupDiagnostics", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(engine, diagnostic);
            Capturing(engine, true);
            Log(engine, 300, "Loading up D3D11 on adapter 0");
            Log(engine, 100, "shader failed");
            Capturing(engine, false);
            Log(engine, 300, "later info");
            string content = File.ReadAllText(path);
            Assert.Contains("libobs level 300: Loading up D3D11 on adapter 0", content);
            Assert.Contains("libobs level 100: shader failed", content);
            Assert.DoesNotContain("later info", content);
            Assert.DoesNotContain("Loading up D3D11", engine.StartupLogSummary());
            Assert.Contains("shader failed", engine.StartupLogSummary());
        }
        finally
        {
            diagnostic.Dispose();
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }
}
