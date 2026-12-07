using System.Xml.Linq;
using Xunit;

namespace VRAIDetector.App.Tests;

/// <summary>Without a manifest declaring Windows 8+ support, Windows refuses the layered child window Avalonia hosts
/// the native preview in, and the app closed every time a game launched (0.4.9 crash report).</summary>
public sealed class ManifestTests
{
    [Fact]
    public void App_declares_windows_10_support_in_its_manifest()
    {
        var root = FindRepo();
        var project = File.ReadAllText(Path.Combine(root, "src", "VRAIDetector.App", "VRAIDetector.App.csproj"));
        Assert.Contains("<ApplicationManifest>app.manifest</ApplicationManifest>", project);
        var manifest = XDocument.Load(Path.Combine(root, "src", "VRAIDetector.App", "app.manifest"));
        var ids = manifest.Descendants().Where(e => e.Name.LocalName == "supportedOS").Select(e => (string?)e.Attribute("Id")).ToArray();
        Assert.Contains("{8e0f7a12-bfb3-4fe8-b9a5-48fd50a15a9a}", ids);
        var level = manifest.Descendants().Single(e => e.Name.LocalName == "requestedExecutionLevel");
        Assert.Equal("asInvoker", (string?)level.Attribute("level"));
    }

    [Fact]
    public void Avalonias_native_host_error_is_recognised()
    {
        Assert.True(NativePreviewHost.IsHostFailure(new InvalidOperationException("Unable to create child window for native control host. Application manifest with supported OS list might be required.")));
        Assert.False(NativePreviewHost.IsHostFailure(new InvalidOperationException("Something else")));
        Assert.False(NativePreviewHost.IsHostFailure(new IOException("native control host")));
    }

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "VRAIDetector.slnx"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repository root");
    }
}
