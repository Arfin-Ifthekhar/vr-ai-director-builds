using VRAIDetector.Media;
using Xunit;

namespace VRAIDetector.Media.Tests;

public sealed class StartupDiagnosticsTests
{
    [Fact]
    public void Synthetic_startup_events_are_written_at_all_levels_and_redacted_before_disk()
    {
        string folder = Path.Combine(Path.GetTempPath(), "vrad-startup-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "logs", "libobs-startup.txt");
        try
        {
            using (var log = new StartupDiagnostics(path, () => "known-stream-secret"))
            {
                log.Begin();
                log.Write("DXGI adapters: Intel card 0; NVIDIA card 1");
                log.Write("libobs level 300: Loading up D3D11 on adapter 0");
                log.Write("libobs level 100: failed to load shader");
                log.Write("obs_reset_video result: code -1");
                log.Write("URL rtmps://user:pass@example.invalid/live/hidden-key password=hunter2 token:abc123 key='xyz987' known-stream-secret");
                log.Write("JSON {\"key\":\"json-secret\", \"password\":\"two words\"}");
                log.Write("Authorization: Basic synthetic-base64");
            }
            string content = File.ReadAllText(path);
            Assert.Contains("DXGI adapters: Intel card 0; NVIDIA card 1", content);
            Assert.Contains("libobs level 300: Loading up D3D11 on adapter 0", content);
            Assert.Contains("libobs level 100: failed to load shader", content);
            Assert.Contains("obs_reset_video result: code -1", content);
            Assert.DoesNotContain("hidden-key", content);
            Assert.DoesNotContain("hunter2", content);
            Assert.DoesNotContain("abc123", content);
            Assert.DoesNotContain("xyz987", content);
            Assert.DoesNotContain("known-stream-secret", content);
            Assert.DoesNotContain("json-secret", content);
            Assert.DoesNotContain("two words", content);
            Assert.DoesNotContain("synthetic-base64", content);
            Assert.Contains("[REDACTED URL]", content);
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void Each_startup_replaces_earlier_diagnostic_file()
    {
        string folder = Path.Combine(Path.GetTempPath(), "vrad-startup-test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "logs", "libobs-startup.txt");
        try
        {
            using (var log = new StartupDiagnostics(path, () => null)) { log.Begin(); log.Write("old event"); }
            using (var log = new StartupDiagnostics(path, () => null)) { log.Begin(); log.Write("new event"); }
            Assert.Equal("new event" + Environment.NewLine, File.ReadAllText(path));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
    }
}
