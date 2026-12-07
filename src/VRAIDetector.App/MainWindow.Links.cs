using System.Diagnostics;
using Avalonia.Controls;

namespace VRAIDetector.App;

public sealed partial class MainWindow
{
    private const string YouTubeStudioLiveUrl = "https://www.youtube.com/live_dashboard";

    private static void OpenInBrowser(string url)
    {
        // Only fixed https links built by the app reach this method.
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return;
        try
        {
            using var _ = OperatingSystem.IsWindows() ? Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })
                : Process.Start(new ProcessStartInfo(OperatingSystem.IsMacOS() ? "open" : "xdg-open") { ArgumentList = { uri.AbsoluteUri } });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
    }

    private static WindowIcon? AppIcon()
    {
        try { return new WindowIcon(Avalonia.Platform.AssetLoader.Open(new Uri("avares://VRAIDirector/Assets/app-icon.png"))); }
        catch (Exception) { return null; }
    }
}
