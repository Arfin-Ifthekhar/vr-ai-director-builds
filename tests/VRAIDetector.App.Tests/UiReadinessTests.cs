using VRAIDetector.App;
using VRAIDetector.Core;
using Xunit;

namespace VRAIDetector.App.Tests;

public sealed class UiReadinessTests
{
    [Theory]
    [InlineData(false, true, true, true, false)]
    [InlineData(true, false, true, true, false)]
    [InlineData(true, true, false, true, false)]
    [InlineData(true, true, true, false, false)]
    [InlineData(true, true, true, true, true)]
    public void Output_never_arms_without_all_real_prerequisites(bool windows, bool runtime, bool encoder, bool preview, bool expected)
    {
        var diagnostics = new MediaDiagnostics(windows, runtime, encoder, encoder ? "NVENC" : "", []);
        var statistics = new MediaStatistics(preview, false, false, double.NaN, 0, double.NaN, float.NaN, float.NaN, null);
        Assert.Equal(expected, UiReadiness.CanStartOutput(windows, diagnostics, statistics));
    }

    [Theory]
    [InlineData("NVIDIA NVENC")]
    [InlineData("AMD AMF")]
    [InlineData("Intel QSV")]
    public void Encoder_label_distinguishes_initialized_candidate_from_active_output(string encoderName)
    {
        var diagnostics = new MediaDiagnostics(true, true, true, encoderName, []);
        var idle = new MediaStatistics(true, false, false, double.NaN, 0, double.NaN, float.NaN, float.NaN, null);
        Assert.Equal($"Initialized: {encoderName}", UiReadiness.EncoderSummary(diagnostics, idle));
        Assert.Equal($"Active: {encoderName}", UiReadiness.EncoderSummary(diagnostics, idle with { IsRecording = true }));
        Assert.Equal("Unavailable or unverified", UiReadiness.EncoderSummary(diagnostics with { HardwareEncoderAvailable = false }, idle));
    }

    [Fact]
    public void Unnamed_encoder_does_not_arm_output_even_when_capability_flag_is_true()
    {
        var diagnostics = new MediaDiagnostics(true, true, true, "", []);
        var statistics = new MediaStatistics(true, false, false, double.NaN, 0, double.NaN, float.NaN, float.NaN, null);
        Assert.False(UiReadiness.CanStartOutput(true, diagnostics, statistics));
    }

    [Fact]
    public void Update_download_requires_a_newer_release_and_a_public_https_link()
    {
        var release = new AppUpdateInfo("0.2.0", true, "https://updates.example.org/VR-AI-Detector-0.2.0.exe", null);
        Assert.Equal(release.DownloadUrl, UiReadiness.UpdateDownloadUri(release)?.AbsoluteUri);
        Assert.Null(UiReadiness.UpdateDownloadUri(release with { IsNewer = false }));
        Assert.Null(UiReadiness.UpdateDownloadUri(release with { DownloadUrl = null }));
        Assert.Null(UiReadiness.UpdateDownloadUri(release with { DownloadUrl = "file:///tmp/installer.exe" }));
        Assert.Null(UiReadiness.UpdateDownloadUri(release with { DownloadUrl = "https://localhost/installer.exe" }));
    }

    [Fact]
    public void Repeated_diagnostics_with_new_message_array_do_not_count_as_a_change()
    {
        var first = new MediaDiagnostics(true, true, true, "AMD AMF", ["Registered candidate"]);
        var duplicate = new MediaDiagnostics(true, true, true, "AMD AMF", ["Registered candidate"]);
        Assert.True(UiReadiness.SameDiagnostics(first, duplicate));
        Assert.False(UiReadiness.SameDiagnostics(first, duplicate with { EncoderName = "Intel QSV" }));
        Assert.False(UiReadiness.SameDiagnostics(first, duplicate with { Messages = ["Encoder initialized"] }));
    }

    [Fact]
    public void Unverified_game_cannot_be_prepared()
    {
        Assert.False(UiReadiness.CanPrepare(null));
        Assert.False(UiReadiness.CanPrepare(new GameManifest { Compatibility = CompatibilityStatus.Unverified }));
        Assert.False(UiReadiness.CanPrepare(new GameManifest { Compatibility = CompatibilityStatus.Unsupported }));
        Assert.True(UiReadiness.CanPrepare(new GameManifest { Compatibility = CompatibilityStatus.Supported }));
        Assert.True(UiReadiness.CanPrepare(new GameManifest { Compatibility = CompatibilityStatus.Unverified }, developerTesting: true));
        Assert.False(UiReadiness.CanPrepare(new GameManifest { Compatibility = CompatibilityStatus.Unsupported }, developerTesting: true));
    }

    [Fact]
    public void Unavailable_metrics_are_never_rendered_as_measured_zero()
    {
        Assert.Equal("Unavailable", UiReadiness.Measured(double.NaN, " fps"));
        Assert.Equal("Unavailable", UiReadiness.Measured(double.PositiveInfinity, " fps"));
        Assert.Equal("Unavailable", UiReadiness.Measured((double?)null, " fps"));
        Assert.Equal("Unavailable", UiReadiness.Measured(float.NaN));
        Assert.Equal("30.0 fps", UiReadiness.Measured(30.0, " fps"));
    }

    [Fact]
    public void Capture_uses_exact_executable_name_when_native_targets_lack_process_ids()
    {
        var targets = new[]
        {
            new CaptureTarget("a", "Unrelated game", "Other.exe"),
            new CaptureTarget("b", "VR game", "GAME.EXE"),
            new CaptureTarget("c", "Similar name", "GameHelper.exe")
        };
        var candidates = UiReadiness.CaptureCandidates(targets, 4312, "Game.exe");
        Assert.Single(candidates);
        Assert.Equal("b", candidates[0].Id);
    }

    [Fact]
    public void Multiple_matching_windows_require_user_selection()
    {
        var targets = new[]
        {
            new CaptureTarget("a", "First game window", "Game.exe"),
            new CaptureTarget("b", "Second game window", "Game.exe")
        };
        Assert.Equal(2, UiReadiness.CaptureCandidates(targets, 4312, "Game.exe").Length);
        Assert.Empty(UiReadiness.CaptureCandidates(targets, 4312, "Other.exe"));
    }

    [Fact]
    public void Verified_process_id_takes_priority_over_name_match()
    {
        var targets = new[]
        {
            new CaptureTarget("wrong", "Other process", "Game.exe", 91),
            new CaptureTarget("right", "Launched process", "SomeHost.exe", 4312)
        };
        var candidates = UiReadiness.CaptureCandidates(targets, 4312, "Game.exe");
        Assert.Single(candidates);
        Assert.Equal("right", candidates[0].Id);
    }
}
