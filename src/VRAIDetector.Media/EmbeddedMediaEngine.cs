using System.Diagnostics;
using System.Runtime.InteropServices;
using VRAIDetector.Core;

namespace VRAIDetector.Media;

/// <summary>In-process libobs media pipeline. Windows x64 only; one libobs context per process.</summary>
public sealed class EmbeddedMediaEngine : IMediaEngine
{
    private static readonly string[] ProcessingFilterIds = ["noise_suppress_filter_v2", "noise_gate_filter", "compressor_filter", "limiter_filter"];
    private static readonly string[] ProcessingFilterNames = ["Noise Suppression", "Noise Gate", "Compressor", "Limiter"];
    private static readonly object GlobalLock = new();
    private static EmbeddedMediaEngine? _owner;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly object _nativeLock = new();
    private readonly NativeObs.DrawCallback _drawCallback;
    private readonly NativeObs.SignalCallback _signalCallback;
    private readonly NativeObs.MeterCallback _meterCallback;
    private readonly NativeObs.LogCallback _logCallback;
    private nint _previousLogHandler, _previousLogParam;
    private bool _logHandlerInstalled;
    private MediaConfiguration? _configuration;
    private nint _scene, _capture, _sceneItem, _gameAudio, _microphone, _gameMeter, _micMeter;
    private readonly nint[] _micFilters = new nint[4];
    private AudioProcessingPreferences _processingPreferences = new();
    private nint _display, _videoEncoder, _audioEncoder, _streamOutput, _recordOutput, _service;
    private HardwareEncoderCandidate? _selectedVideoEncoder;
    private string? _encoderFailure, _audioEncoderFailure;
    private Timer? _statisticsTimer;
    private TaskCompletionSource<bool>? _streamStarted, _streamStopped, _recordStarted, _recordStopped;
    private bool _startedObs, _initialized, _disposed;
    private int _disposing;
    private string? _lastError, _streamKey;
    private int _streaming, _recording;
    private int _encoderNeedsReprobe;
    private float _gameLevel = float.NaN, _micLevel = float.NaN;
    private int _gameChannels, _micChannels;
    private float _gameGain = 1, _micGain = 1;
    private bool _gameMuted, _micMuted;
    private int _displayWidth, _displayHeight;
    private Process? _process;
    private TimeSpan _lastCpu;
    private long _lastCpuTick;
    private double _cpuPercent = double.NaN;
    private readonly List<string> _moduleErrors = [];
    private StartupDiagnostics? _startupDiagnostics;
    private string? _registeredDataPath;

    public EmbeddedMediaEngine()
    {
        _drawCallback = DrawPreview;
        _signalCallback = OutputSignal;
        _meterCallback = MeterUpdated;
        _logCallback = NativeLog;
    }

    public event EventHandler<MediaStatistics>? StatisticsChanged;

    public async Task<MediaDiagnostics> InitializeAsync(MediaConfiguration configuration, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ValidateConfiguration(configuration);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (!OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64)
                return new(false, false, false, "Unavailable", ["Embedded libobs capture requires Windows 11 x64; this platform can run the library and settings UI only."]);
            if (_initialized) return Diagnostics();
            string root = Path.GetFullPath(string.IsNullOrWhiteSpace(configuration.RuntimeDirectory)
                ? Path.Combine(AppContext.BaseDirectory, "media-runtime") : configuration.RuntimeDirectory);
            if (Log?.StartupDiagnosticsPath is { } diagnosticPath)
            {
                _startupDiagnostics = new StartupDiagnostics(diagnosticPath, () => _streamKey);
                _startupDiagnostics.Begin();
            }
            TraceStartup($"Embedded libobs startup at {DateTimeOffset.Now:O}, runtime {ObsPath(root)}. D3D11 adapter index 0.");
            var adapters = GraphicsAdapters.Enumerate();
            TraceStartup(adapters.Count == 0 ? "DXGI adapter enumeration unavailable" :
                "DXGI adapters: " + string.Join("; ", adapters.Select(a => a.ToString())));
            string bin = Path.Combine(root, "bin", "64bit");
            string[] required = [Path.Combine(bin, "obs.dll"), Path.Combine(bin, "libobs-d3d11.dll"),
                Path.Combine(root, "data", "libobs", "default.effect"), Path.Combine(root, "core", "win-capture", "win-capture.dll"),
                Path.Combine(root, "core", "win-wasapi", "win-wasapi.dll"), Path.Combine(root, "core", "obs-ffmpeg", "obs-ffmpeg.dll"),
                Path.Combine(root, "core", "obs-outputs", "obs-outputs.dll"), Path.Combine(root, "core", "rtmp-services", "rtmp-services.dll"),
                Path.Combine(root, "core", "obs-filters", "obs-filters.dll"),
                Path.Combine(root, "core", "obs-qsv11", "obs-qsv11.dll")];
            string[] missing = required.Where(p => !File.Exists(p)).Select(p => Path.GetRelativePath(root, p)).ToArray();
            foreach (string path in required)
                TraceStartup("required file " + Path.GetRelativePath(root, path) + ": " + (File.Exists(path) ? "present" : "missing"));
            if (missing.Length > 0)
            {
                TraceStartup("startup stopped: required files missing");
                return new(true, false, false, "Unavailable", ["The embedded media runtime is incomplete: " + string.Join(", ", missing)]);
            }
            lock (GlobalLock)
            {
                if (_owner is not null && _owner != this)
                {
                    TraceStartup("startup stopped: process-wide libobs context is owned by another engine");
                    return new(true, true, false, "Unavailable", ["Another embedded media engine already owns the process-wide libobs context."]);
                }
                _owner = this;
            }
            try
            {
                _moduleErrors.Clear();
                lock (_startupLog) _startupLog.Clear();
                _captureStartupLog = true;
                TraceStartup("Configuring native loader for " + ObsPath(bin));
                NativeObs.ConfigureLoader(bin);
                TraceStartup("native loader configuration completed");
                NativeObs.base_get_log_handler(out _previousLogHandler, out _previousLogParam);
                NativeObs.base_set_log_handler(Marshal.GetFunctionPointerForDelegate(_logCallback), 0);
                _logHandlerInstalled = true;
                TraceStartup("Native log handler installed");
                TraceStartup("libobs log handler installed");
                StartVideoOnDefaultAdapter(root, configuration, adapters);
                var audio = new NativeObs.AudioInfo { SamplesPerSecond = 48000, Speakers = 2 };
                TraceStartup("obs_reset_audio began (48000 Hz, stereo)");
                bool audioReady = NativeObs.obs_reset_audio(ref audio);
                TraceStartup("obs_reset_audio result: " + (audioReady ? "success" : "failure"));
                if (!audioReady) throw new InvalidOperationException("WASAPI audio initialization failed.");
                foreach (string module in new[] { "win-capture", "win-wasapi", "obs-ffmpeg", "obs-nvenc", "obs-outputs", "rtmp-services", "obs-filters", "obs-qsv11" })
                {
                    string path = Path.Combine(root, "core", module, module + ".dll");
                    string data = Path.Combine(root, "core", module, "data");
                    if (!File.Exists(path)) { _moduleErrors.Add(module + " module is missing."); TraceStartup("module " + module + " file missing"); continue; }
                    // libobs names a module after the text following the last '/', so the paths it gets use '/'.
                    TraceStartup("module " + module + " open began");
                    int openResult = NativeObs.obs_open_module(out nint handle, ObsPath(path), ObsPath(data));
                    TraceStartup("module " + module + " open result: code " + openResult + (handle == 0 ? ", no handle" : ", handle received"));
                    if (openResult != 0 || handle == 0)
                        _moduleErrors.Add(module + " module failed to open.");
                    else
                    {
                        bool initialized = NativeObs.obs_init_module(handle);
                        TraceStartup("module " + module + " init result: " + (initialized ? "success" : "failure"));
                        if (!initialized && module != "obs-nvenc") _moduleErrors.Add(module + " module failed to initialize.");
                    }
                }
                NativeObs.obs_post_load_modules();
                TraceStartup("obs_post_load_modules completed");
                _configuration = configuration;
                _scene = NativeObs.obs_scene_create("VR AI Director Program");
                if (_scene == 0) throw new InvalidOperationException("libobs could not create a program scene.");
                NativeObs.obs_set_output_source(0, NativeObs.obs_scene_get_source(_scene));
                if (!string.IsNullOrWhiteSpace(configuration.MicrophoneDeviceId))
                {
                    try { SetMicrophoneCore(configuration.MicrophoneDeviceId); }
                    catch (InvalidOperationException ex) { _moduleErrors.Add("Saved microphone could not be selected: " + Scrub(ex.Message)); }
                }
                AcquireMissingEncoders();
                TraceStartup("startup summary: video ready; audio encoder " + (_audioEncoder == 0 ? "unavailable" : "ready") +
                    "; hardware encoder " + (_selectedVideoEncoder?.Id ?? "unavailable") + "; module errors " + _moduleErrors.Count);
                _captureStartupLog = false;
                _initialized = true;
                _process = Process.GetCurrentProcess();
                _lastCpu = _process.TotalProcessorTime;
                _lastCpuTick = Stopwatch.GetTimestamp();
                _statisticsTimer = new Timer(PublishStatistics, null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
                return Diagnostics();
            }
            catch (Exception ex)
            {
                bool nativeDependency = ex is DllNotFoundException or FileNotFoundException or BadImageFormatException;
                TraceStartup("startup failed: " + ex.GetType().Name + ": " + ex.Message);
                _captureStartupLog = false;
                string message = nativeDependency
                    ? "A packaged native media DLL or Microsoft Visual C++ x64 runtime is unavailable. Run setup's verified media prerequisite installer, then restart if requested. Details: " + Scrub(ex.Message)
                    : Scrub(ex.Message) + StartupLogSummary();
                CleanupNative();
                return new(true, false, false, "Unavailable", [message]);
            }
        }
        finally
        {
            _captureStartupLog = false;
            _startupDiagnostics?.Dispose();
            _startupDiagnostics = null;
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<CaptureTarget>> GetCaptureTargetsAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            lock (_nativeLock)
            {
                var values = ListProperty(CaptureSourceId, "window");
                return values.Where(x => !string.IsNullOrWhiteSpace(x.Id) && !x.Id.Equals("", StringComparison.Ordinal))
                    .Select(x => new CaptureTarget(x.Id, x.Name, ProcessNameFromWindowId(x.Id))).ToArray();
            }
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<AudioDevice>> GetAudioDevicesAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            lock (_nativeLock)
            {
                return ListProperty("wasapi_input_capture", "device_id").Select(x => new AudioDevice(x.Id, x.Name, true))
                    .Concat(ListProperty("wasapi_output_capture", "device_id").Select(x => new AudioDevice(x.Id, x.Name, false))).ToArray();
            }
        }
        finally { _gate.Release(); }
    }

    public async Task SetCaptureTargetAsync(CaptureTarget target, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            if (Volatile.Read(ref _streaming) != 0 || Volatile.Read(ref _recording) != 0)
                throw new InvalidOperationException("Stop streaming and recording before changing the capture target.");
            lock (_nativeLock)
            {
                if (!ListProperty(CaptureSourceId, "window").Any(x => x.Id == target.Id))
                    throw new InvalidOperationException("The selected game window is no longer available.");
                nint captureSettings = NativeObs.obs_data_create();
                nint audioSettings = NativeObs.obs_data_create();
                nint newCapture = 0, newAudio = 0, newItem = 0, newMeter = 0;
                try
                {
                    NativeObs.obs_data_set_string(captureSettings, "window", target.Id);
                    NativeObs.obs_data_set_int(captureSettings, "method", WindowCaptureMethodWgc);
                    NativeObs.obs_data_set_bool(captureSettings, "cursor", false);
                    NativeObs.obs_data_set_bool(captureSettings, "client_area", true);
                    newCapture = NativeObs.obs_source_create(CaptureSourceId, "Game Capture", captureSettings, 0);
                    if (newCapture == 0) throw new InvalidOperationException("libobs window capture source could not be created.");
                    if (!string.IsNullOrWhiteSpace(_configuration!.GameAudioDeviceId))
                    {
                        NativeObs.obs_data_set_string(audioSettings, "device_id", _configuration.GameAudioDeviceId);
                        newAudio = NativeObs.obs_source_create("wasapi_output_capture", "Game Audio", audioSettings, 0);
                    }
                    else
                    {
                        NativeObs.obs_data_set_string(audioSettings, "window", target.Id);
                        newAudio = NativeObs.obs_source_create("wasapi_process_output_capture", "Game Audio", audioSettings, 0);
                    }
                    if (newAudio == 0) throw new InvalidOperationException("WASAPI game audio source could not be created.");
                    NativeObs.obs_source_set_volume(newAudio, _gameGain);
                    NativeObs.obs_source_set_muted(newAudio, _gameMuted);
                    newMeter = MakeMeter(newAudio, 1);
                    newItem = NativeObs.obs_scene_add(_scene, newCapture);
                    if (newItem == 0) throw new InvalidOperationException("libobs could not place game capture in the program scene.");
                    // OBS_BOUNDS_SCALE_INNER preserves aspect and re-evaluates when source size changes.
                    var bounds = new NativeObs.Vec2 { X = _configuration!.Width, Y = _configuration.Height };
                    NativeObs.obs_sceneitem_set_bounds_type(newItem, 2);
                    NativeObs.obs_sceneitem_set_bounds_alignment(newItem, 0); // OBS_ALIGN_CENTER
                    NativeObs.obs_sceneitem_set_bounds(newItem, ref bounds);
                    NativeObs.obs_set_output_source(1, newAudio);
                    ReleaseGameSources();
                    _capture = newCapture; _gameAudio = newAudio; _sceneItem = newItem; _gameMeter = newMeter;
                    Volatile.Write(ref _gameChannels, newMeter == 0 ? 0 : NativeObs.obs_volmeter_get_nr_channels(newMeter));
                    newCapture = newAudio = newItem = newMeter = 0;
                }
                finally
                {
                    NativeObs.obs_data_release(captureSettings); NativeObs.obs_data_release(audioSettings);
                    if (newItem != 0) NativeObs.obs_sceneitem_remove(newItem);
                    if (newMeter != 0) DestroyMeter(newMeter, 1);
                    if (newAudio != 0) NativeObs.obs_source_release(newAudio);
                    if (newCapture != 0) NativeObs.obs_source_release(newCapture);
                }
            }
            PublishStatistics(null);
        }
        finally { _gate.Release(); }
    }

    public async Task SetMicrophoneAsync(string? deviceId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try { RequireInitialized(); lock (_nativeLock) SetMicrophoneCore(deviceId); }
        finally { _gate.Release(); }
    }

    public async Task SetAudioProcessingAsync(AudioProcessingPreferences preferences, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ThrowIfDisposed();
            if (Volatile.Read(ref _disposing) != 0) throw new ObjectDisposedException(nameof(EmbeddedMediaEngine));
            // Preferences may arrive before initialization or before selecting a microphone.
            // They are applied when a microphone source is created later.
            if (_initialized)
            {
                lock (_nativeLock)
                {
                    ValidateProcessingFilters(preferences);
                    if (_microphone != 0) ReconcileMicrophoneFilters(_microphone, preferences, _micFilters);
                }
            }
            _processingPreferences = preferences;
        }
        finally { _gate.Release(); }
    }

    public async Task SetAudioLevelsAsync(float gameVolume, bool gameMuted, float microphoneVolume, bool microphoneMuted, CancellationToken cancellationToken = default)
    {
        if (!float.IsFinite(gameVolume) || gameVolume is < 0 or > 1 || !float.IsFinite(microphoneVolume) || microphoneVolume is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(gameVolume), "Audio levels must be finite values between 0 and 1.");
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            lock (_nativeLock)
            {
                _gameGain = gameVolume; _gameMuted = gameMuted; _micGain = microphoneVolume; _micMuted = microphoneMuted;
                if (_gameAudio != 0) { NativeObs.obs_source_set_volume(_gameAudio, gameVolume); NativeObs.obs_source_set_muted(_gameAudio, gameMuted); }
                if (_microphone != 0) { NativeObs.obs_source_set_volume(_microphone, microphoneVolume); NativeObs.obs_source_set_muted(_microphone, microphoneMuted); }
            }
        }
        finally { _gate.Release(); }
    }

    public void AttachPreview(nint windowHandle, int width, int height)
    {
        if (windowHandle == 0 || width <= 0 || height <= 0) throw new ArgumentException("Preview needs a valid HWND and positive dimensions.");
        lock (_nativeLock)
        {
            RequireInitialized();
            DetachPreviewCore();
            var graphics = new NativeObs.GsInitData { Window = windowHandle, Width = (uint)width, Height = (uint)height,
                Backbuffers = 2, Format = 3, ZsFormat = 0, Adapter = 0 }; // GS_RGBA / GS_ZS_NONE
            _display = NativeObs.obs_display_create(ref graphics, 0xFF000000);
            if (_display == 0) throw new InvalidOperationException("libobs could not attach a D3D11 preview to this HWND.");
            _displayWidth = width; _displayHeight = height;
            NativeObs.obs_display_add_draw_callback(_display, _drawCallback, 0);
        }
    }

    public void ResizePreview(int width, int height)
    {
        if (width <= 0 || height <= 0) return;
        lock (_nativeLock)
        {
            if (_display == 0) return;
            _displayWidth = width; _displayHeight = height;
            NativeObs.obs_display_resize(_display, (uint)width, (uint)height);
        }
    }

    public void DetachPreview() { lock (_nativeLock) DetachPreviewCore(); }

    public async Task StartStreamingAsync(StreamDestination destination, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(destination);
        ValidateDestination(destination);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            if (_streamOutput != 0 && Volatile.Read(ref _streaming) == 0) { lock (_nativeLock) ReleaseStreamOutput(); }
            if (_streamOutput != 0) throw new InvalidOperationException("Streaming is already active or starting.");
            await WaitForCaptureAsync(cancellationToken).ConfigureAwait(false);
            lock (_nativeLock)
            {
                EnsureEncoders();
                nint settings = NativeObs.obs_data_create();
                try
                {
                    NativeObs.obs_data_set_string(settings, "server", destination.ServerUrl);
                    NativeObs.obs_data_set_string(settings, "key", destination.StreamKey);
                    _streamKey = destination.StreamKey;
                    _service = NativeObs.obs_service_create("rtmp_custom", "YouTube RTMPS", settings, 0);
                    if (_service == 0) throw new InvalidOperationException("libobs RTMPS service could not be created.");
                    _streamOutput = NativeObs.obs_output_create("rtmp_output", "YouTube Stream", 0, 0);
                    if (_streamOutput == 0) throw new InvalidOperationException("libobs RTMP output could not be created.");
                    NativeObs.obs_output_set_video_encoder(_streamOutput, _videoEncoder);
                    NativeObs.obs_output_set_audio_encoder(_streamOutput, _audioEncoder, 0);
                    NativeObs.obs_output_set_service(_streamOutput, _service);
                    _streamStarted = NewCompletion(); _streamStopped = NewCompletion();
                    ConnectSignals(_streamOutput, 1);
                    if (!NativeObs.obs_output_start(_streamOutput)) throw OutputError(_streamOutput, "RTMPS start failed");
                }
                catch
                {
                    ReleaseStreamOutput();
                    throw;
                }
                finally { NativeObs.obs_data_release(settings); }
            }
            await AwaitStartAsync(_streamStarted!, _streamStopped!, _streamOutput, "RTMPS", cancellationToken).ConfigureAwait(false);
            PublishStatistics(null);
        }
        finally { _gate.Release(); }
    }

    public async Task StopStreamingAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_streamOutput == 0) return;
            await StopOutputAsync(_streamOutput, _streamStopped, cancellationToken).ConfigureAwait(false);
            lock (_nativeLock)
            {
                ReleaseStreamOutput();
                RefreshIdleEncoders();
            }
            PublishStatistics(null);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> StartRecordingAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            RequireInitialized();
            if (_recordOutput != 0 && Volatile.Read(ref _recording) == 0) { lock (_nativeLock) ReleaseRecordOutput(); }
            if (_recordOutput != 0) throw new InvalidOperationException("Recording is already active or starting.");
            await WaitForCaptureAsync(cancellationToken).ConfigureAwait(false);
            string directory = Path.GetFullPath(_configuration!.RecordingDirectory);
            Directory.CreateDirectory(directory);
            string file = Path.Combine(directory, "VR-AI-Director-" + DateTimeOffset.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..8] + ".mkv");
            lock (_nativeLock)
            {
                EnsureEncoders();
                nint settings = NativeObs.obs_data_create();
                try
                {
                    NativeObs.obs_data_set_string(settings, "path", file);
                    _recordOutput = NativeObs.obs_output_create("ffmpeg_muxer", "Local Recording", settings, 0);
                    if (_recordOutput == 0) throw new InvalidOperationException("libobs MKV recording output could not be created.");
                    NativeObs.obs_output_set_video_encoder(_recordOutput, _videoEncoder);
                    NativeObs.obs_output_set_audio_encoder(_recordOutput, _audioEncoder, 0);
                    _recordStarted = NewCompletion(); _recordStopped = NewCompletion();
                    ConnectSignals(_recordOutput, 2);
                    if (!NativeObs.obs_output_start(_recordOutput)) throw OutputError(_recordOutput, "Recording start failed");
                }
                catch { ReleaseRecordOutput(); throw; }
                finally { NativeObs.obs_data_release(settings); }
            }
            await AwaitStartAsync(_recordStarted!, _recordStopped!, _recordOutput, "Recording", cancellationToken).ConfigureAwait(false);
            PublishStatistics(null);
            return file;
        }
        finally { _gate.Release(); }
    }

    public async Task StopRecordingAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_recordOutput == 0) return;
            await StopOutputAsync(_recordOutput, _recordStopped, cancellationToken).ConfigureAwait(false);
            lock (_nativeLock)
            {
                ReleaseRecordOutput();
                RefreshIdleEncoders();
            }
            PublishStatistics(null);
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return;
            Volatile.Write(ref _disposing, 1);
            try
            {
                if (_statisticsTimer is not null)
                {
                    await _statisticsTimer.DisposeAsync().ConfigureAwait(false);
                    _statisticsTimer = null;
                }
                if (_streamOutput != 0) await StopOutputAsync(_streamOutput, _streamStopped, CancellationToken.None).ConfigureAwait(false);
                if (_recordOutput != 0) await StopOutputAsync(_recordOutput, _recordStopped, CancellationToken.None).ConfigureAwait(false);
                lock (_nativeLock) CleanupNative();
                _process?.Dispose(); _process = null;
                _disposed = true;
            }
            catch { Volatile.Write(ref _disposing, 0); throw; }
        }
        finally { _gate.Release(); }
    }

    /// <summary>The folder libobs loads its shader effects from. libobs joins this path and a file name with no
    /// separator (check_path in libobs/obs-internal.h: path + "default.effect"), so it must end with one. Without it,
    /// libobs looked for "...\data\libobsdefault.effect", found no effects, and D3D11 video start-up failed with
    /// libobs code -1 on the first Windows PC that ran the app (2026-11-20).</summary>
    internal static string LibobsDataPath(string runtimeRoot) => ObsPath(Path.Combine(runtimeRoot, "data", "libobs")).TrimEnd('/') + "/";

    /// <summary>A path in the form libobs expects: forward slashes only. libobs finds a file's folder with
    /// strrchr(path, '/'), for example when an effect file does #include "color.effect" (libobs/util/cf-lexer.c
    /// insert_path). With Windows backslashes it found no folder, looked for color.effect in the working folder, and
    /// every effect that includes it failed: obs_reset_video returned -1 without logging anything (seen on the first
    /// Windows PC, 2026-11-20).</summary>
    internal static string ObsPath(string path) => path.Replace('\\', '/');

    /// <summary>Where libobs modules keep their own settings and caches: the app's data folder, never the install folder
    /// (Program Files isn't writable, and win-capture's caches silently failed there).</summary>
    private static string ModuleConfigPath()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VR AI Detector", "obs-modules");
        try { Directory.CreateDirectory(folder); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return ObsPath(folder);
    }

    private MediaDiagnostics Diagnostics()
    {
        string[] sources = EnumIds(NativeObs.obs_enum_source_types);
        string[] encoders = EnumIds(NativeObs.obs_enum_encoder_types);
        string[] outputs = EnumIds(NativeObs.obs_enum_output_types);
        string[] services = EnumIds(NativeObs.obs_enum_service_types);
        bool capture = sources.Contains(CaptureSourceId) && sources.Contains("wasapi_input_capture") &&
                       (sources.Contains("wasapi_process_output_capture") || sources.Contains("wasapi_output_capture"));
        bool hardware = _videoEncoder != 0 && _selectedVideoEncoder is not null && Volatile.Read(ref _encoderNeedsReprobe) == 0;
        bool audio = _audioEncoder != 0;
        bool transport = outputs.Contains("rtmp_output") && outputs.Contains("ffmpeg_muxer") && services.Contains("rtmp_custom");
        var messages = new List<string>(_moduleErrors);
        if (!capture) messages.Add("Required Windows capture or audio source module is unavailable.");
        if (!audio) messages.Add(_audioEncoderFailure ?? "AAC audio encoder is unavailable.");
        if (!transport) messages.Add("RTMPS or local recording module is unavailable.");
        if (!hardware) messages.Add(Volatile.Read(ref _encoderNeedsReprobe) != 0
            ? "Hardware encoder is being rechecked after an output stopped."
            : _encoderFailure ?? "No NVIDIA, AMD, or Intel hardware H.264 encoder could initialize on this machine.");
        if (hardware) messages.Add("Initialized hardware H.264 encoder: " + _selectedVideoEncoder!.DisplayName + ".");
        return new(true, true, hardware, hardware ? _selectedVideoEncoder!.DisplayName : "Unavailable", messages.ToArray());
    }

    /// <summary>The game's picture comes from OBS's window capture through Windows Graphics Capture, which copies the
    /// finished window from the desktop compositor. OBS's game capture was used before 0.4.9: it injects a graphics hook
    /// into the game, and on teammates' PCs the app vanished every time a VR game ran (and North Star hung), with
    /// nothing in the app's log. Window capture loads nothing into the game, so a game or hook problem can't take the
    /// app down. Needs libobs-winrt.dll (bundled) and Windows 10 1903 or later; older Windows falls back to BitBlt.</summary>
    internal const string CaptureSourceId = "window_capture";
    /// <summary>window-capture.c: METHOD_AUTO = 0, METHOD_BITBLT = 1, METHOD_WGC = 2. Auto would pick BitBlt for a
    /// Unity window, which captures black from a flip-model swap chain.</summary>
    internal const long WindowCaptureMethodWgc = 2;

    internal static string? SelectNvencEncoder(IEnumerable<string> ids)
    {
        var set = ids as ISet<string> ?? new HashSet<string>(ids, StringComparer.Ordinal);
        if (set.Contains("obs_nvenc_h264_tex")) return "obs_nvenc_h264_tex";
        if (set.Contains("jim_nvenc")) return "jim_nvenc";
        return null;
    }

    private delegate bool EnumIdsDelegate(nuint index, out nint id);
    private static string[] EnumIds(EnumIdsDelegate enumerate)
    {
        List<string> result = [];
        for (nuint i = 0; enumerate(i, out nint id); i++)
            if (Marshal.PtrToStringUTF8(id) is { } value) result.Add(value);
        return result.ToArray();
    }

    private static List<(string Id, string Name)> ListProperty(string sourceId, string propertyName)
    {
        var result = new List<(string, string)>();
        nint properties = NativeObs.obs_get_source_properties(sourceId);
        if (properties == 0) return result;
        try
        {
            nint property = NativeObs.obs_properties_get(properties, propertyName);
            if (property == 0) return result;
            nuint count = NativeObs.obs_property_list_item_count(property);
            for (nuint i = 0; i < count; i++)
            {
                string? id = Marshal.PtrToStringUTF8(NativeObs.obs_property_list_item_string(property, i));
                string? name = Marshal.PtrToStringUTF8(NativeObs.obs_property_list_item_name(property, i));
                if (!string.IsNullOrWhiteSpace(id)) result.Add((id, name ?? id));
            }
            return result;
        }
        finally { NativeObs.obs_properties_destroy(properties); }
    }

    private static string ProcessNameFromWindowId(string id)
    {
        int pos = id.LastIndexOf(':');
        return pos >= 0 && pos + 1 < id.Length ? id[(pos + 1)..] : "";
    }

    private void SetMicrophoneCore(string? deviceId)
    {
        if (deviceId is not null && !ListProperty("wasapi_input_capture", "device_id").Any(x => x.Id == deviceId))
            throw new InvalidOperationException("The selected microphone is no longer available.");
        nint source = 0, meter = 0;
        nint[] newFilters = new nint[ProcessingFilterIds.Length];
        if (deviceId is not null)
        {
            nint settings = NativeObs.obs_data_create();
            try
            {
                NativeObs.obs_data_set_string(settings, "device_id", deviceId);
                source = NativeObs.obs_source_create("wasapi_input_capture", "Microphone", settings, 0);
                if (source == 0) throw new InvalidOperationException("WASAPI microphone source could not be created.");
                NativeObs.obs_source_set_volume(source, _micGain);
                NativeObs.obs_source_set_muted(source, _micMuted);
                ValidateProcessingFilters(_processingPreferences);
                ReconcileMicrophoneFilters(source, _processingPreferences, newFilters);
                meter = MakeMeter(source, 2);
            }
            catch
            {
                if (meter != 0) DestroyMeter(meter, 2);
                if (source != 0) NativeObs.obs_source_release(source);
                throw;
            }
            finally { NativeObs.obs_data_release(settings); }
        }
        NativeObs.obs_set_output_source(2, source);
        if (_micMeter != 0) DestroyMeter(_micMeter, 2);
        if (_microphone != 0) NativeObs.obs_source_release(_microphone);
        Array.Clear(_micFilters);
        _microphone = source; _micMeter = meter;
        Array.Copy(newFilters, _micFilters, newFilters.Length);
        Volatile.Write(ref _micChannels, meter == 0 ? 0 : NativeObs.obs_volmeter_get_nr_channels(meter));
        _micLevel = float.NaN;
    }

    internal static string[] EnabledProcessingFilterIds(AudioProcessingPreferences preferences)
    {
        ArgumentNullException.ThrowIfNull(preferences);
        return Enumerable.Range(0, ProcessingFilterIds.Length)
            .Where(index => IsProcessingFilterEnabled(preferences, index))
            .Select(index => ProcessingFilterIds[index]).ToArray();
    }

    private static bool IsProcessingFilterEnabled(AudioProcessingPreferences preferences, int index) => index switch
    {
        0 => preferences.NoiseSuppression,
        1 => preferences.NoiseGate,
        2 => preferences.Compressor,
        3 => preferences.Limiter,
        _ => throw new ArgumentOutOfRangeException(nameof(index))
    };

    private static void ValidateProcessingFilters(AudioProcessingPreferences preferences)
    {
        string[] desired = EnabledProcessingFilterIds(preferences);
        if (desired.Length == 0) return;
        HashSet<string> registered = new(StringComparer.Ordinal);
        for (nuint i = 0; NativeObs.obs_enum_filter_types(i, out nint id); i++)
        {
            string? value = Marshal.PtrToStringUTF8(id);
            if (value is not null) registered.Add(value);
        }
        string[] unavailable = desired.Where(id => !registered.Contains(id)).ToArray();
        if (unavailable.Length > 0)
            throw new InvalidOperationException("The embedded OBS microphone filter module is unavailable: " + string.Join(", ", unavailable));
    }

    private static void ReconcileMicrophoneFilters(nint source, AudioProcessingPreferences preferences, nint[] slots)
    {
        // obs_source_filter_add takes a source reference and inserts at index 0.
        // libobs processes audio filters from highest index to lowest index.
        // This order gives suppression, gate, compressor, then limiter.
        nint[] added = new nint[ProcessingFilterIds.Length];
        try
        {
            for (int i = 0; i < ProcessingFilterIds.Length; i++)
            {
                if (!IsProcessingFilterEnabled(preferences, i) || slots[i] != 0) continue;
                nint filter = NativeObs.obs_source_create(ProcessingFilterIds[i], ProcessingFilterNames[i], 0, 0);
                if (filter == 0) throw new InvalidOperationException("libobs could not create the " + ProcessingFilterNames[i] + " microphone filter.");
                try
                {
                    nuint count = NativeObs.obs_source_filter_count(source);
                    NativeObs.obs_source_filter_add(source, filter);
                    if (NativeObs.obs_source_filter_count(source) != count + 1)
                        throw new InvalidOperationException("libobs could not attach the " + ProcessingFilterNames[i] + " microphone filter.");
                    added[i] = filter;
                }
                finally { NativeObs.obs_source_release(filter); }
            }

            for (int i = 0; i < ProcessingFilterIds.Length; i++)
            {
                if (IsProcessingFilterEnabled(preferences, i) || slots[i] == 0) continue;
                NativeObs.obs_source_filter_remove(source, slots[i]);
                slots[i] = 0;
            }
            for (int i = 0; i < ProcessingFilterIds.Length; i++)
                if (added[i] != 0) slots[i] = added[i];

            nuint active = (nuint)slots.Count(filter => filter != 0);
            nuint position = 0;
            for (int i = 0; i < ProcessingFilterIds.Length; i++)
            {
                if (slots[i] == 0) continue;
                NativeObs.obs_source_filter_set_index(source, slots[i], active - 1 - position);
                position++;
            }
        }
        catch
        {
            for (int i = 0; i < added.Length; i++)
            {
                if (added[i] == 0) continue;
                if (slots[i] == added[i]) slots[i] = 0;
                NativeObs.obs_source_filter_remove(source, added[i]);
            }
            throw;
        }
    }

    private nint MakeMeter(nint source, int index)
    {
        nint meter = NativeObs.obs_volmeter_create(0);
        if (meter == 0) return 0;
        NativeObs.obs_volmeter_add_callback(meter, _meterCallback, index);
        if (!NativeObs.obs_volmeter_attach_source(meter, source))
        {
            NativeObs.obs_volmeter_remove_callback(meter, _meterCallback, index);
            NativeObs.obs_volmeter_destroy(meter);
            return 0;
        }
        return meter;
    }

    private void DestroyMeter(nint meter, int index)
    {
        NativeObs.obs_volmeter_detach_source(meter);
        NativeObs.obs_volmeter_remove_callback(meter, _meterCallback, index);
        NativeObs.obs_volmeter_destroy(meter);
        if (index == 1) Volatile.Write(ref _gameChannels, 0);
        else Volatile.Write(ref _micChannels, 0);
    }

    private volatile bool _captureStartupLog;

    /// <summary>The app's log history; libobs errors after start-up are written here.</summary>
    public VRAIDetector.Core.AppLog? Log { get; set; }
    private readonly List<string> _startupLog = [];

    /// <summary>Every startup line goes to the redacted diagnostic file. Errors and warnings also retain the
    /// existing brief System health summary. After startup only errors enter the app log.</summary>
    private void NativeLog(int level, nint format, nint args, nint param)
    {
        if (!_captureStartupLog && (level > 100 || Log is null)) return;
        try
        {
            var line = Scrub(FormatNativeLog(format, args));
            if (line.Length == 0) return;
            if (_captureStartupLog) TraceStartup("libobs level " + level + ": " + line);
            if (level > 200) return;
            if (line.Length > 240) line = line[..240] + "…";
            if (_captureStartupLog) { lock (_startupLog) if (_startupLog.Count < 40) _startupLog.Add(line); }
            else if (level <= 100) Log?.Error("libobs", line);
        }
        catch (Exception) { /* a log line must never take the engine down */ }
    }

    private static string FormatNativeLog(nint format, nint args)
    {
        if (!OperatingSystem.IsWindows()) return Marshal.PtrToStringUTF8(format)?.Trim() ?? "";
        var buffer = new byte[4096];
        int written = NativeObs.__stdio_common_vsprintf(NativeObs.PrintfStandardSnprintf, buffer, (nuint)buffer.Length, format, 0, args);
        if (written >= buffer.Length && written < 1024 * 1024)
        {
            buffer = new byte[written + 1];
            written = NativeObs.__stdio_common_vsprintf(NativeObs.PrintfStandardSnprintf, buffer, (nuint)buffer.Length, format, 0, args);
        }
        int length = written >= 0 ? Math.Min(written, buffer.Length - 1) : Math.Max(0, Array.IndexOf(buffer, (byte)0));
        return System.Text.Encoding.UTF8.GetString(buffer, 0, length).Trim();
    }

    private void TraceStartup(string message)
    {
        try { if (_startupDiagnostics is not null) _startupDiagnostics.Write(Scrub(message)); }
        catch (Exception) { /* diagnostics must not change native startup behavior */ }
    }

    /// <summary>Use the public 0.4.7 baseline: one libobs startup and one video reset on DXGI adapter 0.</summary>
    private void StartVideoOnDefaultAdapter(string root, MediaConfiguration configuration, IReadOnlyList<GraphicsAdapter> adapters)
    {
        var adapter = GraphicsAdapters.Default(adapters);
        TraceStartup("D3D11 selected adapter: " + adapter);
        Log?.Info("Video engine", adapters.Count == 0
            ? "Windows didn't list the graphics cards; using the default one."
            : "Graphics cards: " + string.Join(", ", adapters) + ". Using card 0.");
        TraceStartup("obs_startup began");
        if (!NativeObs.obs_startup("en-US", ModuleConfigPath(), 0))
        {
            TraceStartup("obs_startup result: failure");
            throw new InvalidOperationException("libobs startup failed.");
        }
        TraceStartup("obs_startup result: success");
        _startedObs = true;
        string dataPath = LibobsDataPath(root);
        NativeObs.obs_add_data_path(dataPath);
        _registeredDataPath = dataPath;
        TraceStartup("obs_add_data_path completed: " + _registeredDataPath);
        var video = new NativeObs.VideoInfo
        {
            GraphicsModule = "libobs-d3d11", FpsNum = (uint)configuration.FramesPerSecond, FpsDen = 1,
            BaseWidth = (uint)configuration.Width, BaseHeight = (uint)configuration.Height,
            OutputWidth = (uint)configuration.Width, OutputHeight = (uint)configuration.Height,
            OutputFormat = 2, // VIDEO_FORMAT_NV12
            Adapter = 0, GpuConversion = true, ColorSpace = 2, // VIDEO_CS_709
            Range = 1, ScaleType = 0 // VIDEO_RANGE_PARTIAL, OBS_SCALE_DISABLE
        };
        TraceStartup("obs_reset_video began: D3D11, adapter 0, NV12, GPU conversion enabled");
        int result = NativeObs.obs_reset_video(ref video);
        TraceStartup("obs_reset_video result: code " + result);
        if (result != 0) throw new InvalidOperationException($"D3D11 video initialization failed on {adapter.Name}: libobs code {result}.");
        Log?.Info("Video engine", "Video engine started on " + adapter.Name + ".");
    }

    /// <summary>The last libobs errors from start-up, for the System health message.</summary>
    internal string StartupLogSummary()
    {
        lock (_startupLog)
            return _startupLog.Count == 0 ? "" : " libobs reported: " + string.Join(" | ", _startupLog.TakeLast(6));
    }

    internal static float DbPeakToLevel(float decibels)
    {
        if (float.IsNaN(decibels)) return float.NaN;
        if (float.IsNegativeInfinity(decibels)) return 0;
        if (float.IsPositiveInfinity(decibels)) return 1;
        return Math.Clamp(MathF.Pow(10, decibels / 20), 0, 1);
    }

    private void MeterUpdated(nint param, nint magnitude, nint peak, nint inputPeak)
    {
        // OBS 33.0.1 obs-audio-controls.c:509 emits decibels, not linear values.
        try
        {
            int channels = param == 1 ? Volatile.Read(ref _gameChannels) : Volatile.Read(ref _micChannels);
            if (channels <= 0) channels = 2; // source layout may be unknown until first audio packet
            float highestDb = float.NegativeInfinity;
            for (int channel = 0; channel < Math.Min(channels, 8); channel++)
            {
                float db = Marshal.PtrToStructure<float>(peak + channel * sizeof(float));
                if (float.IsNaN(db)) continue;
                highestDb = MathF.Max(highestDb, db);
            }
            float value = DbPeakToLevel(highestDb);
            if (param == 1) Volatile.Write(ref _gameLevel, value);
            else if (param == 2) Volatile.Write(ref _micLevel, value);
        }
        catch { /* unmanaged callbacks must never throw across the ABI */ }
    }

    private void DrawPreview(nint param, uint width, uint height)
    {
        try
        {
            if (_configuration is null || width == 0 || height == 0) return;
            float scale = MathF.Min((float)width / _configuration.Width, (float)height / _configuration.Height);
            int w = Math.Max(1, (int)MathF.Round(_configuration.Width * scale));
            int h = Math.Max(1, (int)MathF.Round(_configuration.Height * scale));
            NativeObs.gs_projection_push(); NativeObs.gs_viewport_push();
            try
            {
                NativeObs.gs_set_viewport(((int)width - w) / 2, ((int)height - h) / 2, w, h);
                NativeObs.gs_ortho(0, _configuration.Width, 0, _configuration.Height, -100, 100);
                NativeObs.obs_render_main_texture();
            }
            finally { NativeObs.gs_viewport_pop(); NativeObs.gs_projection_pop(); }
        }
        catch { /* no exception may escape native draw callback */ }
    }

    private void OutputSignal(nint param, nint calldata)
    {
        try
        {
            if (param == 1)
            {
                if (NativeObs.calldata_get_data(calldata, "code", out long code, 8))
                {
                    Volatile.Write(ref _streaming, 0);
                    if (code != 0) _lastError = SignalError("RTMPS output", code, calldata);
                    _streamStopped?.TrySetResult(code == 0);
                    _streamStarted?.TrySetResult(false);
                    if (Volatile.Read(ref _recording) == 0) Volatile.Write(ref _encoderNeedsReprobe, 1);
                    QueueStoppedOutputCleanup(1);
                }
                else { Volatile.Write(ref _streaming, 1); _streamStarted?.TrySetResult(true); }
            }
            else if (param == 2)
            {
                if (NativeObs.calldata_get_data(calldata, "code", out long code, 8))
                {
                    Volatile.Write(ref _recording, 0);
                    if (code != 0) _lastError = SignalError("Recording output", code, calldata);
                    _recordStopped?.TrySetResult(code == 0);
                    _recordStarted?.TrySetResult(false);
                    if (Volatile.Read(ref _streaming) == 0) Volatile.Write(ref _encoderNeedsReprobe, 1);
                    QueueStoppedOutputCleanup(2);
                }
                else { Volatile.Write(ref _recording, 1); _recordStarted?.TrySetResult(true); }
            }
        }
        catch { /* no exception may escape a libobs output signal */ }
    }

    private void QueueStoppedOutputCleanup(int outputId)
    {
        if (Volatile.Read(ref _disposing) != 0) return;
        // The stop signal can precede libobs' end-data-capture thread. Release
        // waits for that thread, then the retained encoder can be re-probed.
        _ = Task.Run(async () =>
        {
            try
            {
                await _gate.WaitAsync().ConfigureAwait(false);
                try
                {
                    if (_disposed || Volatile.Read(ref _disposing) != 0 || !_initialized) return;
                    lock (_nativeLock)
                    {
                        if (outputId == 1 && _streamOutput != 0 && Volatile.Read(ref _streaming) == 0)
                            ReleaseStreamOutput();
                        if (outputId == 2 && _recordOutput != 0 && Volatile.Read(ref _recording) == 0)
                            ReleaseRecordOutput();
                        if (Volatile.Read(ref _encoderNeedsReprobe) != 0) RefreshIdleEncoders();
                    }
                    PublishStatistics(null);
                }
                finally { _gate.Release(); }
            }
            catch (Exception ex) { _lastError = Scrub(ex.Message); }
        });
    }

    private string SignalError(string label, long code, nint calldata)
    {
        if (NativeObs.calldata_get_string(calldata, "last_error", out nint pointer) && pointer != 0)
        {
            string? native = Marshal.PtrToStringUTF8(pointer);
            if (!string.IsNullOrWhiteSpace(native)) return Scrub($"{label} stopped (libobs code {code}): {native}");
        }
        return $"{label} stopped (libobs code {code}).";
    }

    private static TaskCompletionSource<bool> NewCompletion() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private void ConnectSignals(nint output, int id)
    {
        nint handler = NativeObs.obs_output_get_signal_handler(output);
        NativeObs.signal_handler_connect(handler, "start", _signalCallback, id);
        NativeObs.signal_handler_connect(handler, "stop", _signalCallback, id);
    }
    private void DisconnectSignals(nint output, int id)
    {
        nint handler = NativeObs.obs_output_get_signal_handler(output);
        NativeObs.signal_handler_disconnect(handler, "start", _signalCallback, id);
        NativeObs.signal_handler_disconnect(handler, "stop", _signalCallback, id);
    }

    private void EnsureEncoders()
    {
        AcquireMissingEncoders(reprobeExisting: true);
        if (_videoEncoder == 0)
        {
            _lastError = _encoderFailure ?? "No usable hardware H.264 encoder is available.";
            throw new InvalidOperationException(_lastError);
        }
        if (_audioEncoder == 0)
        {
            _lastError = _audioEncoderFailure ?? "AAC encoder is unavailable.";
            throw new InvalidOperationException(_lastError);
        }
    }

    private void RefreshIdleEncoders()
    {
        if (Volatile.Read(ref _streaming) != 0 || Volatile.Read(ref _recording) != 0) return;
        try { AcquireMissingEncoders(reprobeExisting: true); }
        catch (InvalidOperationException ex) { _lastError = Scrub(ex.Message); }
    }

    private void AcquireMissingEncoders(bool reprobeExisting = false)
    {
        bool activeOutput = Volatile.Read(ref _streaming) != 0 || Volatile.Read(ref _recording) != 0;
        if (activeOutput && (_videoEncoder == 0 || _audioEncoder == 0))
            throw new InvalidOperationException("An active output still owns its shared encoders; stop both outputs before changing them.");
        if (_videoEncoder == 0 || reprobeExisting)
        {
            string[] ids = EnumIds(NativeObs.obs_enum_encoder_types);
            if (_captureStartupLog) TraceStartup("registered encoder IDs: " + (ids.Length == 0 ? "none" : string.Join(", ", ids)));
            List<string> failed = [];
            HardwareEncoderAcquisition? current = _videoEncoder != 0 && _selectedVideoEncoder is not null
                ? new(_selectedVideoEncoder, _videoEncoder) : null;
            string? probingId = current?.Candidate.Id;
            void ReleaseVideo(nint handle)
            {
                NativeObs.obs_encoder_release(handle);
                if (_videoEncoder == handle) { _videoEncoder = 0; _selectedVideoEncoder = null; }
            }
            nint CreateAndTrace(HardwareEncoderCandidate candidate)
            {
                probingId = candidate.Id;
                if (_captureStartupLog) TraceStartup("video encoder " + candidate.Id + " create began");
                nint handle = CreateVideoEncoder(candidate);
                if (_captureStartupLog) TraceStartup("video encoder " + candidate.Id + " create result: " + (handle == 0 ? "failure" : "success"));
                return handle;
            }
            bool ProbeAndTrace(nint handle)
            {
                bool ready = ProbeEncoder(handle, video: true);
                if (_captureStartupLog) TraceStartup("video encoder " + (probingId ?? "unknown") + " probe result: " + (ready ? "success" : "failure"));
                return ready;
            }
            HardwareEncoderAcquisition? selected = HardwareEncoderSelection.Reacquire(
                current, activeOutput, ids, CreateAndTrace, ProbeAndTrace, ReleaseVideo, failed);
            if (selected is not null)
            {
                _videoEncoder = selected.Handle;
                _selectedVideoEncoder = selected.Candidate;
                _encoderFailure = null;
            }
            else
            {
                _selectedVideoEncoder = null;
                _encoderFailure = failed.Count == 0
                    ? "No NVIDIA, AMD, or Intel hardware H.264 encoder registered; check the supported GPU, driver, and packaged helper executables."
                    : "Registered hardware H.264 encoders could not initialize: " + string.Join(", ", failed) + ". Check GPU, driver, and encoder session availability.";
            }
            Volatile.Write(ref _encoderNeedsReprobe, 0);
            if (_captureStartupLog) TraceStartup("video encoder selection: " + (selected?.Candidate.Id ?? "unavailable") +
                (failed.Count == 0 ? "" : "; failed: " + string.Join(", ", failed)));
        }
        if (_audioEncoder != 0 && reprobeExisting && !activeOutput && !ProbeEncoder(_audioEncoder, video: false))
        {
            NativeObs.obs_encoder_release(_audioEncoder);
            _audioEncoder = 0;
        }
        if (_audioEncoder == 0)
        {
            nint settings = NativeObs.obs_data_create();
            try
            {
                NativeObs.obs_data_set_int(settings, "bitrate", 160);
                nint encoder = NativeObs.obs_audio_encoder_create("ffmpeg_aac", "AAC", settings, 0, 0);
                if (_captureStartupLog) TraceStartup("AAC encoder create result: " + (encoder == 0 ? "failure" : "success"));
                if (encoder == 0) { _audioEncoderFailure = "AAC encoder could not be created."; return; }
                bool ready = false;
                try
                {
                    NativeObs.obs_encoder_set_audio(encoder, NativeObs.obs_get_audio());
                    ready = ProbeEncoder(encoder, video: false);
                    if (_captureStartupLog) TraceStartup("AAC encoder probe result: " + (ready ? "success" : "failure"));
                    if (ready) { _audioEncoder = encoder; _audioEncoderFailure = null; }
                    else _audioEncoderFailure = "AAC encoder could not initialize.";
                }
                finally { if (!ready) NativeObs.obs_encoder_release(encoder); }
            }
            finally { NativeObs.obs_data_release(settings); }
        }
    }

    private nint CreateVideoEncoder(HardwareEncoderCandidate candidate)
    {
        nint settings = NativeObs.obs_data_create();
        try
        {
            HardwareEncoderProfile profile = HardwareEncoderSelection.Profile(candidate, _configuration!.BitrateKbps);
            foreach (var (key, value) in profile.Strings) NativeObs.obs_data_set_string(settings, key, value);
            foreach (var (key, value) in profile.Integers) NativeObs.obs_data_set_int(settings, key, value);
            foreach (var (key, value) in profile.Booleans) NativeObs.obs_data_set_bool(settings, key, value);
            nint encoder = NativeObs.obs_video_encoder_create(candidate.Id, candidate.DisplayName, settings, 0);
            if (encoder == 0) return 0;
            try { NativeObs.obs_encoder_set_video(encoder, NativeObs.obs_get_video()); return encoder; }
            catch { NativeObs.obs_encoder_release(encoder); throw; }
        }
        finally { NativeObs.obs_data_release(settings); }
    }

    private static bool ProbeEncoder(nint encoder, bool video)
    {
        // obs_encoder_initialize is private to libobs. This exported API calls it
        // without starting the output, opening a network connection, or writing a file.
        nint probe = NativeObs.obs_output_create("rtmp_output", "Hardware Encoder Probe", 0, 0);
        if (probe == 0) throw new InvalidOperationException("libobs could not create the encoded-output probe.");
        try
        {
            if (video) NativeObs.obs_output_set_video_encoder(probe, encoder);
            else NativeObs.obs_output_set_audio_encoder(probe, encoder, 0);
            return NativeObs.obs_output_initialize_encoders(probe, 0);
        }
        finally { NativeObs.obs_output_release(probe); }
    }

    private async Task WaitForCaptureAsync(CancellationToken cancellationToken)
    {
        if (_capture == 0) throw new InvalidOperationException("Select a running game window before streaming or recording.");
        long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 10.0);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            cancellationToken.ThrowIfCancellationRequested();
            lock (_nativeLock)
                if (NativeObs.obs_source_get_width(_capture) > 0 && NativeObs.obs_source_get_height(_capture) > 0) return;
            await Task.Delay(200, cancellationToken).ConfigureAwait(false);
        }
        throw new InvalidOperationException("Game capture has not produced a frame within 10 seconds. Check game compatibility and capture permissions.");
    }

    private async Task AwaitStartAsync(TaskCompletionSource<bool> started, TaskCompletionSource<bool> stopped, nint output, string label, CancellationToken ct)
    {
        try
        {
            bool success = await started.Task.WaitAsync(TimeSpan.FromSeconds(15), ct).ConfigureAwait(false);
            if (!success || !NativeObs.obs_output_active(output)) throw OutputError(output, label + " failed before becoming active");
        }
        catch
        {
            if (output == _streamOutput) { await StopOutputAsync(output, stopped, CancellationToken.None).ConfigureAwait(false); lock (_nativeLock) ReleaseStreamOutput(); }
            else if (output == _recordOutput) { await StopOutputAsync(output, stopped, CancellationToken.None).ConfigureAwait(false); lock (_nativeLock) ReleaseRecordOutput(); }
            throw;
        }
    }

    private async Task StopOutputAsync(nint output, TaskCompletionSource<bool>? stopped, CancellationToken ct)
    {
        if (output == 0) return;
        lock (_nativeLock) NativeObs.obs_output_stop(output);
        if (stopped is not null)
        {
            try { await stopped.Task.WaitAsync(TimeSpan.FromSeconds(5), ct).ConfigureAwait(false); }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                // Cancellation cannot abandon a live native output. Force stop, then wait
                // for libobs' stop signal before disconnecting callbacks or releasing memory.
                lock (_nativeLock) NativeObs.obs_output_force_stop(output);
                try { await stopped.Task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (TimeoutException)
                {
                    throw new TimeoutException("libobs output did not signal stop after force-stop; native resources remain owned for a retry.");
                }
            }
        }
    }

    private Exception OutputError(nint output, string prefix)
    {
        string? native = Marshal.PtrToStringUTF8(NativeObs.obs_output_get_last_error(output));
        string message = Scrub(string.IsNullOrWhiteSpace(native) ? prefix : prefix + ": " + native);
        _lastError = message;
        return new InvalidOperationException(message);
    }

    private string Scrub(string value) => Log?.RedactKnownSecrets(StartupDiagnostics.Redact(value, _streamKey))
        ?? StartupDiagnostics.Redact(value, _streamKey);

    private void PublishStatistics(object? state)
    {
        if (!_initialized || _disposed || Volatile.Read(ref _disposing) != 0) return;
        MediaStatistics stats;
        if (!Monitor.TryEnter(_nativeLock)) return;
        try
        {
            bool captureReady = _capture != 0 && NativeObs.obs_source_get_width(_capture) > 0 && NativeObs.obs_source_get_height(_capture) > 0;
            double fps = captureReady ? NativeObs.obs_get_active_fps() : double.NaN;
            long dropped = _streamOutput != 0 ? NativeObs.obs_output_get_frames_dropped(_streamOutput) : NativeObs.obs_get_lagged_frames();
            MeasureCpu();
            stats = new(captureReady, Volatile.Read(ref _streaming) != 0,
                Volatile.Read(ref _recording) != 0, fps, dropped, _cpuPercent,
                Volatile.Read(ref _micLevel), Volatile.Read(ref _gameLevel), _lastError)
            { Diagnostics = Diagnostics() };
        }
        catch { return; }
        finally { Monitor.Exit(_nativeLock); }
        var observer = StatisticsChanged;
        if (observer is not null)
            ThreadPool.QueueUserWorkItem(_ =>
            {
                if (_disposed || Volatile.Read(ref _disposing) != 0) return;
                try { observer.Invoke(this, stats); } catch { /* UI observers cannot disrupt capture */ }
            });
    }

    private void MeasureCpu()
    {
        if (_process is null) return;
        TimeSpan now = _process.TotalProcessorTime;
        long tick = Stopwatch.GetTimestamp();
        double seconds = (tick - _lastCpuTick) / (double)Stopwatch.Frequency;
        if (seconds > 0) _cpuPercent = Math.Clamp((now - _lastCpu).TotalSeconds / seconds / Environment.ProcessorCount * 100, 0, 100);
        _lastCpu = now; _lastCpuTick = tick;
    }

    private void ReleaseStreamOutput()
    {
        if (_streamOutput != 0)
        {
            DisconnectSignals(_streamOutput, 1);
            NativeObs.obs_output_release(_streamOutput); _streamOutput = 0;
        }
        if (_service != 0) { NativeObs.obs_service_release(_service); _service = 0; }
        _streamStarted = _streamStopped = null; _streamKey = null; Volatile.Write(ref _streaming, 0);
    }
    private void ReleaseRecordOutput()
    {
        if (_recordOutput != 0) { DisconnectSignals(_recordOutput, 2); NativeObs.obs_output_release(_recordOutput); _recordOutput = 0; }
        _recordStarted = _recordStopped = null; Volatile.Write(ref _recording, 0);
    }
    private void ReleaseGameSources()
    {
        if (_sceneItem != 0) { NativeObs.obs_sceneitem_remove(_sceneItem); _sceneItem = 0; }
        if (_gameMeter != 0) { DestroyMeter(_gameMeter, 1); _gameMeter = 0; }
        if (_gameAudio != 0) { NativeObs.obs_source_release(_gameAudio); _gameAudio = 0; }
        if (_capture != 0) { NativeObs.obs_source_release(_capture); _capture = 0; }
        _gameLevel = float.NaN;
    }
    private void DetachPreviewCore()
    {
        if (_display == 0) return;
        NativeObs.obs_display_remove_draw_callback(_display, _drawCallback, 0);
        NativeObs.obs_display_destroy(_display); _display = 0; _displayWidth = _displayHeight = 0;
    }
    private void CleanupNative()
    {
        if (!_startedObs)
        {
            if (_logHandlerInstalled) { NativeObs.base_set_log_handler(_previousLogHandler, _previousLogParam); _logHandlerInstalled = false; }
            lock (GlobalLock) { if (_owner == this) _owner = null; }
            return;
        }
        DetachPreviewCore();
        ReleaseStreamOutput(); ReleaseRecordOutput();
        if (_videoEncoder != 0) { NativeObs.obs_encoder_release(_videoEncoder); _videoEncoder = 0; }
        _selectedVideoEncoder = null; _encoderFailure = null; _audioEncoderFailure = null;
        Volatile.Write(ref _encoderNeedsReprobe, 0);
        if (_audioEncoder != 0) { NativeObs.obs_encoder_release(_audioEncoder); _audioEncoder = 0; }
        NativeObs.obs_set_output_source(2, 0); NativeObs.obs_set_output_source(1, 0); NativeObs.obs_set_output_source(0, 0);
        ReleaseGameSources();
        if (_micMeter != 0) { DestroyMeter(_micMeter, 2); _micMeter = 0; }
        if (_microphone != 0) { NativeObs.obs_source_release(_microphone); _microphone = 0; }
        Array.Clear(_micFilters);
        if (_scene != 0) { NativeObs.obs_scene_release(_scene); _scene = 0; }
        if (_registeredDataPath is not null)
        {
            bool removed = NativeObs.obs_remove_data_path(_registeredDataPath);
            TraceStartup("obs_remove_data_path result: " + (removed ? "removed" : "path not found"));
            _registeredDataPath = null;
        }
        NativeObs.obs_shutdown(); _startedObs = _initialized = false;
        if (_logHandlerInstalled) { NativeObs.base_set_log_handler(_previousLogHandler, _previousLogParam); _logHandlerInstalled = false; }
        lock (GlobalLock) { if (_owner == this) _owner = null; }
    }

    private void RequireInitialized() { ThrowIfDisposed(); if (Volatile.Read(ref _disposing) != 0) throw new ObjectDisposedException(nameof(EmbeddedMediaEngine)); if (!_initialized) throw new InvalidOperationException("Embedded media is unavailable or has not initialized. Open Health for diagnostics."); }
    private void ThrowIfDisposed() { if (_disposed) throw new ObjectDisposedException(nameof(EmbeddedMediaEngine)); }

    internal static void ValidateConfiguration(MediaConfiguration config)
    {
        if (config.Width != 1280 || config.Height != 720 || config.FramesPerSecond != 30)
            throw new ArgumentException("This media build requires 1280×720 at 30 FPS.", nameof(config));
        if (config.BitrateKbps is < 1000 or > 20000) throw new ArgumentOutOfRangeException(nameof(config), "Video bitrate must be 1000–20000 kbps.");
        if (string.IsNullOrWhiteSpace(config.RecordingDirectory)) throw new ArgumentException("Choose a recording directory.", nameof(config));
    }

    internal static void ValidateDestination(StreamDestination destination)
    {
        if (!Uri.TryCreate(destination.ServerUrl, UriKind.Absolute, out Uri? uri) || uri.Scheme != "rtmps" || uri.UserInfo.Length != 0 || uri.Host.Length == 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0)
            throw new ArgumentException("Enter an RTMPS ingest URL without credentials.", nameof(destination));
        if (string.IsNullOrWhiteSpace(destination.StreamKey) || destination.StreamKey.Length > 512 || destination.StreamKey.Any(char.IsWhiteSpace))
            throw new ArgumentException("Enter a valid stream key without spaces or line breaks.", nameof(destination));
    }
}
