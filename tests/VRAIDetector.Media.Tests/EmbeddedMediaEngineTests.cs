using Xunit;
using System.Runtime.InteropServices;

using VRAIDetector.Core;
using VRAIDetector.Media;

namespace VRAIDetector.Media.Tests;

public sealed class EmbeddedMediaEngineTests
{
    private static MediaConfiguration Configuration(string? runtime = null) => new()
    {
        RuntimeDirectory = runtime ?? Path.Combine(Path.GetTempPath(), "vraid-media-nonexistent-" + Guid.NewGuid().ToString("N")),
        RecordingDirectory = Path.GetTempPath()
    };

    [Fact]
    public async Task UnsupportedPlatformDoesNotClaimRuntimeOrHardware()
    {
        if (OperatingSystem.IsWindows()) return;
        await using var engine = new EmbeddedMediaEngine();
        MediaDiagnostics diagnostic = await engine.InitializeAsync(Configuration());
        Assert.False(diagnostic.IsSupportedPlatform);
        Assert.False(diagnostic.RuntimeAvailable);
        Assert.False(diagnostic.HardwareEncoderAvailable);
        Assert.Contains(diagnostic.Messages, message => message.Contains("Windows", StringComparison.Ordinal));
        await Assert.ThrowsAsync<InvalidOperationException>(() => engine.GetCaptureTargetsAsync());
    }

    [Fact]
    public async Task MissingWindowsRuntimeIsExplicit()
    {
        if (!OperatingSystem.IsWindows()) return;
        await using var engine = new EmbeddedMediaEngine();
        MediaDiagnostics diagnostic = await engine.InitializeAsync(Configuration());
        Assert.True(diagnostic.IsSupportedPlatform);
        Assert.False(diagnostic.RuntimeAvailable);
        Assert.False(diagnostic.HardwareEncoderAvailable);
        Assert.Contains(diagnostic.Messages, message => message.Contains("incomplete", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(1920, 1080, 30)]
    [InlineData(1280, 720, 20)]
    public async Task UnsupportedVideoProfileIsRejected(int width, int height, int fps)
    {
        await using var engine = new EmbeddedMediaEngine();
        var config = Configuration() with { Width = width, Height = height, FramesPerSecond = fps };
        await Assert.ThrowsAsync<ArgumentException>(() => engine.InitializeAsync(config));
    }

    [Fact]
    public async Task InvalidKeyNeverAppearsInValidationException()
    {
        await using var engine = new EmbeddedMediaEngine();
        const string secret = "secret-key-with-embedded\nnewline";
        var exception = await Assert.ThrowsAsync<ArgumentException>(() => engine.StartStreamingAsync(
            new StreamDestination("rtmps://a.rtmps.youtube.com/live2", secret)));
        Assert.DoesNotContain(secret, exception.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task NonRtmpsDestinationIsRejectedBeforeNativeInitialization()
    {
        await using var engine = new EmbeddedMediaEngine();
        await Assert.ThrowsAsync<ArgumentException>(() => engine.StartStreamingAsync(
            new StreamDestination("http://127.0.0.1/", "key")));
    }


    [Theory]
    [InlineData(float.NegativeInfinity, 0f)]
    [InlineData(-20f, 0.1f)]
    [InlineData(-6.0206f, 0.5f)]
    [InlineData(0f, 1f)]
    [InlineData(6f, 1f)]
    public void MeterDecibelsBecomeLinearPeak(float db, float expected)
    {
        Assert.InRange(EmbeddedMediaEngine.DbPeakToLevel(db), expected - 0.0001f, expected + 0.0001f);
    }

    [Fact]
    public void NanMeterInputStaysUnavailable() => Assert.True(float.IsNaN(EmbeddedMediaEngine.DbPeakToLevel(float.NaN)));

    [Fact]
    public void NvencSelectionPrefersNativeTextureEncoder()
    {
        Assert.Equal("obs_nvenc_h264_tex", EmbeddedMediaEngine.SelectNvencEncoder(["jim_nvenc", "obs_nvenc_h264_tex"]));
        Assert.Equal("jim_nvenc", EmbeddedMediaEngine.SelectNvencEncoder(["jim_nvenc"]));
        Assert.Null(EmbeddedMediaEngine.SelectNvencEncoder(["ffmpeg_aac"]));
    }

    [Fact]
    public void HardwareCandidatesAreDeterministicAndExcludeSoftwareEncoders()
    {
        string[] ids = ["obs_qsv11_soft_v2", "h264_fallback_amf", "obs_qsv11", "h264_texture_amf",
            "libx264", "obs_nvenc_h264_tex", "obs_qsv11_v2", "jim_nvenc"];
        Assert.Equal(["obs_nvenc_h264_tex", "jim_nvenc", "h264_texture_amf", "obs_qsv11_v2",
            "obs_qsv11", "h264_fallback_amf"], HardwareEncoderSelection.Registered(ids).Select(candidate => candidate.Id));
        Assert.All(HardwareEncoderSelection.Registered(ids).Take(5), candidate => Assert.True(candidate.TextureInput));
        Assert.False(HardwareEncoderSelection.Registered(ids).Last().TextureInput);
    }

    [Theory]
    [InlineData("obs_nvenc_h264_tex", "preset", "p4")]
    [InlineData("jim_nvenc", "preset2", "p4")]
    [InlineData("h264_texture_amf", "preset", "balanced")]
    [InlineData("obs_qsv11_v2", "latency", "ultra-low")]
    [InlineData("obs_qsv11", "latency", "ultra-low")]
    [InlineData("h264_fallback_amf", "preset", "balanced")]
    public void HardwareProfilesUsePinnedEncoderKeysAndLiveBitrate(string id, string key, string expected)
    {
        HardwareEncoderCandidate candidate = HardwareEncoderSelection.Registered([id]).Single();
        HardwareEncoderProfile profile = HardwareEncoderSelection.Profile(candidate, 4000);
        Assert.Equal(expected, profile.Strings[key]);
        Assert.Equal(4000, profile.Integers["bitrate"]);
        Assert.Equal(2, profile.Integers["keyint_sec"]);
        Assert.Equal(0, profile.Integers[candidate.Vendor == HardwareEncoderVendor.Intel ? "bframes" : "bf"]);
        if (candidate.Vendor == HardwareEncoderVendor.Nvidia)
        {
            Assert.Equal("ll", profile.Strings["tune"]);
            Assert.Equal("disabled", profile.Strings["multipass"]);
            Assert.False(profile.Booleans["lookahead"]);
        }
        if (candidate.Vendor == HardwareEncoderVendor.Intel)
            Assert.Equal("TU4", profile.Strings["target_usage"]);
    }

    [Fact]
    public void FailedHardwareInitializationReleasesHandleBeforeFallback()
    {
        var released = new List<nint>();
        var attempted = new List<string>();
        HardwareEncoderAcquisition? selected = HardwareEncoderSelection.Acquire(
            ["h264_texture_amf", "obs_nvenc_h264_tex"],
            candidate => candidate.Id == "obs_nvenc_h264_tex" ? (nint)11 : (nint)12,
            handle => handle == (nint)12,
            released.Add,
            attempted);
        Assert.Equal("h264_texture_amf", selected?.Candidate.Id);
        Assert.Equal((nint)12, selected?.Handle);
        Assert.Equal([(nint)11], released);
        Assert.Equal(["obs_nvenc_h264_tex"], attempted);
    }

    [Fact]
    public void RestartAfterFinalOutputFallsBackWhenPriorEncoderCannotReinitialize()
    {
        var prior = new HardwareEncoderAcquisition(
            HardwareEncoderSelection.Registered(["obs_nvenc_h264_tex"])[0], (nint)21);
        var released = new List<nint>();
        HardwareEncoderAcquisition? selected = HardwareEncoderSelection.Reacquire(
            prior, anyOutputActive: false, ["obs_nvenc_h264_tex", "h264_texture_amf"],
            candidate => candidate.Id == "h264_texture_amf" ? (nint)22 : (nint)23,
            handle => handle == (nint)22,
            released.Add);
        Assert.Equal("h264_texture_amf", selected?.Candidate.Id);
        Assert.Equal([(nint)21], released);
    }

    [Fact]
    public void ActiveSharedEncoderIsNotProbedReleasedOrReplaced()
    {
        var prior = new HardwareEncoderAcquisition(
            HardwareEncoderSelection.Registered(["obs_nvenc_h264_tex"])[0], (nint)31);
        var released = new List<nint>();
        HardwareEncoderAcquisition? selected = HardwareEncoderSelection.Reacquire(
            prior, anyOutputActive: true, ["obs_nvenc_h264_tex", "h264_texture_amf"],
            _ => throw new Exception("Creation must not run while output is active."),
            _ => throw new Exception("Probe must not run while output is active."), released.Add);
        Assert.Same(prior, selected);
        Assert.Empty(released);
    }

    [Fact]
    public void PinnedWindowsX64StructuresMatchHeaderSizes()
    {
        Assert.Equal(56, Marshal.SizeOf<NativeObs.VideoInfo>());
        Assert.Equal(32, Marshal.SizeOf<NativeObs.GsInitData>());
        Assert.Equal(8, Marshal.SizeOf<NativeObs.Vec2>());
    }

    [Fact]
    public void ProcessingDefaultsAreOffAndEnabledFiltersHaveSignalOrder()
    {
        Assert.Empty(EmbeddedMediaEngine.EnabledProcessingFilterIds(new AudioProcessingPreferences()));
        Assert.Equal(["noise_suppress_filter_v2", "noise_gate_filter", "compressor_filter", "limiter_filter"],
            EmbeddedMediaEngine.EnabledProcessingFilterIds(new AudioProcessingPreferences
            {
                NoiseSuppression = true, NoiseGate = true, Compressor = true, Limiter = true
            }));
        Assert.Equal(["noise_gate_filter", "limiter_filter"],
            EmbeddedMediaEngine.EnabledProcessingFilterIds(new AudioProcessingPreferences { NoiseGate = true, Limiter = true }));
    }

    [Fact]
    public async Task ProcessingPreferencesCanBeStoredBeforeMicrophoneSelection()
    {
        await using var engine = new EmbeddedMediaEngine();
        await engine.SetAudioProcessingAsync(new AudioProcessingPreferences { NoiseSuppression = true, Limiter = true });
        if (!OperatingSystem.IsWindows())
        {
            MediaDiagnostics diagnostic = await engine.InitializeAsync(Configuration());
            Assert.False(diagnostic.RuntimeAvailable);
            await engine.SetAudioProcessingAsync(new AudioProcessingPreferences { Compressor = true });
        }
        await Assert.ThrowsAsync<ArgumentNullException>(() => engine.SetAudioProcessingAsync(null!));
    }

    [Fact]
    public async Task DestinationUrlCannotCarrySecretsInQuery()
    {
        await using var engine = new EmbeddedMediaEngine();
        await Assert.ThrowsAsync<ArgumentException>(() => engine.StartStreamingAsync(
            new StreamDestination("rtmps://a.rtmps.youtube.com/live2?token=hidden", "key")));
    }

    [Fact]
    public async Task UseAfterDisposeFailsExplicitly()
    {
        var engine = new EmbeddedMediaEngine();
        await engine.DisposeAsync();
        await Assert.ThrowsAsync<ObjectDisposedException>(() => engine.GetAudioDevicesAsync());
    }
}
