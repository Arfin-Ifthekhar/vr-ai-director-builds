using VRAIDetector.Core;
using System.Diagnostics.CodeAnalysis;

namespace VRAIDetector.App;

/// <summary>Guards output controls against reporting or starting unsupported capture.</summary>
public static class UiReadiness
{
    public static bool CanPrepare([NotNullWhen(true)] GameManifest? game, bool developerTesting = false) =>
        game?.Compatibility == CompatibilityStatus.Supported || developerTesting && game?.Compatibility == CompatibilityStatus.Unverified;

    public static bool CanStartOutput(bool isWindows, MediaDiagnostics? diagnostics, MediaStatistics? statistics)
        => isWindows && diagnostics is { IsSupportedPlatform: true, RuntimeAvailable: true, HardwareEncoderAvailable: true }
            && !string.IsNullOrWhiteSpace(diagnostics.EncoderName)
            && statistics?.PreviewReady == true;

    /// <summary>Why going live isn't possible yet, in the player's words, or null when it is.</summary>
    public static string? OutputBlocker(bool isWindows, MediaDiagnostics? diagnostics, MediaStatistics? statistics)
    {
        if (!isWindows) return "Streaming needs the Windows version of the app.";
        if (diagnostics is not { IsSupportedPlatform: true, RuntimeAvailable: true })
            return "The app's video engine isn't ready. Open System health to see what's missing.";
        if (diagnostics is not { HardwareEncoderAvailable: true } || string.IsNullOrWhiteSpace(diagnostics.EncoderName))
            return "No hardware video encoder was found (NVIDIA NVENC, AMD AMF or Intel Quick Sync). Update the graphics driver, then restart the app.";
        if (statistics?.PreviewReady != true)
            return "There's no picture from the game yet. Launch the game from the app's Game library, keep its window open (not minimized), then choose Retry connection in Studio.";
        return null;
    }

    public static bool SameDiagnostics(MediaDiagnostics? first, MediaDiagnostics? second)
        => ReferenceEquals(first, second) || first is not null && second is not null
            && first.IsSupportedPlatform == second.IsSupportedPlatform
            && first.RuntimeAvailable == second.RuntimeAvailable
            && first.HardwareEncoderAvailable == second.HardwareEncoderAvailable
            && string.Equals(first.EncoderName, second.EncoderName, StringComparison.Ordinal)
            && (first.Messages ?? []).SequenceEqual(second.Messages ?? [], StringComparer.Ordinal);

    public static string EncoderSummary(MediaDiagnostics? diagnostics, MediaStatistics? statistics)
    {
        if (diagnostics is not { HardwareEncoderAvailable: true } || string.IsNullOrWhiteSpace(diagnostics.EncoderName))
            return "Unavailable or unverified";
        return statistics is { IsStreaming: true } or { IsRecording: true }
            ? $"Active: {diagnostics.EncoderName}"
            : $"Initialized: {diagnostics.EncoderName}";
    }

    public static Uri? UpdateDownloadUri(AppUpdateInfo? update)
        => update is { IsNewer: true, DownloadUrl: { } url }
            && ManifestValidator.IsPublicHttpsUrl(url)
            && Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri : null;

    public static string Measured(double? value, string suffix = "")
        => value is { } number && double.IsFinite(number) ? $"{number:0.0}{suffix}" : "Unavailable";

    public static string Measured(float? value)
        => value is { } number && float.IsFinite(number) ? $"{number:P0}" : "Unavailable";

    public static CaptureTarget[] CaptureCandidates(IReadOnlyList<CaptureTarget> targets, int processId, string executableName)
    {
        var byPid = targets.Where(t => t.ProcessId != 0 && t.ProcessId == processId).ToArray();
        return byPid.Length > 0 ? byPid : targets.Where(t =>
            string.Equals(t.ProcessName, executableName, StringComparison.OrdinalIgnoreCase)).ToArray();
    }
}
