namespace VRAIDetector.Core;

public sealed record AppServices(ICatalogService Catalog, IGamePreparationService Preparation, IGameLaunchService Launcher, IDirectorClient Director, IMediaEngine Media, ISettingsStore Settings)
{
    public IAppUpdateService? Updates { get; init; }
    /// <summary>Optional player account (Sign in with Google) that keeps the session history on any PC.</summary>
    public IAccountService? Account { get; init; }
    /// <summary>The log history shown under Settings → Log history (in memory only unless the app gives it a folder).</summary>
    public AppLog Log { get; init; } = new(null);
}

public sealed record PlayerAccount(string Name, string Email);
/// <summary>"Sign in with Google" for players. The history saved to the account is the Sessions list.</summary>
public interface IAccountService
{
    PlayerAccount? Player { get; }
    DateTimeOffset? LastSyncedAt { get; }
    /// <summary>Whether the server has Google sign-in set up.</summary>
    Task<bool> IsAvailableAsync(CancellationToken cancellationToken = default);
    /// <summary>Loads the sign-in saved on this PC, if it is still valid.</summary>
    Task<PlayerAccount?> RestoreAsync(CancellationToken cancellationToken = default);
    /// <summary>Opens Google's sign-in page in the browser and waits for the player to finish there.</summary>
    Task<PlayerAccount> SignInWithGoogleAsync(CancellationToken cancellationToken = default);
    Task SignOutAsync(CancellationToken cancellationToken = default);
    /// <summary>Deletes the account and its saved history from the server. Sessions on this PC stay.</summary>
    Task DeleteAccountAsync(CancellationToken cancellationToken = default);
    /// <summary>Uploads new or changed sessions from this PC and adds sessions saved from other PCs. Returns how many were added.</summary>
    Task<int> SyncSessionsAsync(CancellationToken cancellationToken = default);
    Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default);
}

public sealed record AppUpdateInfo(string Version, bool IsNewer, string? DownloadUrl, string? Sha256);
public interface IAppUpdateService
{
    Task<AppUpdateInfo> CheckAsync(CancellationToken cancellationToken = default);
}

public enum CompatibilityStatus { Unverified, Supported, Unsupported }
public sealed record PackageAsset
{
    public string Url { get; init; } = "";
    public string Sha256 { get; init; } = "";
    public long MaximumBytes { get; init; } = 2L * 1024 * 1024 * 1024;
    public string Destination { get; init; } = "";
}
public sealed record GameManifest
{
    public int SchemaVersion { get; init; } = 1;
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public string Version { get; init; } = "";
    public string Engine { get; init; } = "unity-mono";
    public string CoverUrl { get; init; } = "";
    public string WebsiteUrl { get; init; } = "";
    public PackageAsset GameArchive { get; init; } = new();
    public string ExecutablePath { get; init; } = "";
    public string ExecutableSha256 { get; init; } = "";
    public string AdapterId { get; init; } = "";
    public PackageAsset[] IntegrationPackages { get; init; } = [];
    /// <summary>"bepinex": loader and plugin packages are added to an existing build. "built-in": the build
    /// service compiled VR AI Director into the game, so no packages are installed and IL2CPP is acceptable.</summary>
    public string Integration { get; init; } = GameIntegrationKind.BepInEx;
    /// <summary>Steam app ID for <see cref="GameIntegrationKind.Steam"/> games: the player's own Steam install is used.</summary>
    public string SteamAppId { get; init; } = "";
    public CompatibilityStatus Compatibility { get; init; } = CompatibilityStatus.Unverified;
    public string CompatibilityNotes { get; init; } = "";
}
public sealed record CatalogSnapshot(GameManifest[] Games, DateTimeOffset FetchedAt, bool IsCached, string? Notice = null);
public sealed record CreatorSession(string Token, DateTimeOffset ExpiresAt, string? CatalogUrl = null);
public interface ICatalogService
{
    Task<CatalogSnapshot> GetCatalogAsync(CancellationToken cancellationToken = default);
    Task<CreatorSession> LoginAsync(string username, string password, CancellationToken cancellationToken = default);
    Task AddGameAsync(GameManifest game, CreatorSession session, CancellationToken cancellationToken = default);
    Task LogoutAsync(CreatorSession session, CancellationToken cancellationToken = default);
    /// <summary>Asks the build service to build an open-source Unity VR game from GitHub with VR AI Director built in.</summary>
    Task<GameBuild> StartBuildAsync(string repository, string? title, CreatorSession session, CancellationToken cancellationToken = default)
        => Task.FromException<GameBuild>(new NotSupportedException("Automatic builds are unavailable in this catalog service."));
    Task<IReadOnlyList<GameBuild>> GetBuildsAsync(CreatorSession session, CancellationToken cancellationToken = default)
        => Task.FromResult<IReadOnlyList<GameBuild>>([]);
    Task SetCompatibilityAsync(string gameId, CompatibilityStatus compatibility, string? notes, CreatorSession session, CancellationToken cancellationToken = default)
        => Task.FromException(new NotSupportedException("Changing compatibility is unavailable in this catalog service."));
}
public sealed record GameBuild(string Id, string Repository, string Ref, string GameId, string Title, string Status, string Message, string RunUrl, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt)
{
    public bool IsFinished => Status is "published" or "failed" or "cancelled";
}
public enum PreparationStage { Validating, Downloading, Verifying, Extracting, InstallingDirector, Exporting, Complete }
public sealed record PreparationProgress(PreparationStage Stage, double? Fraction, string Message, long BytesCompleted = 0, long? TotalBytes = null);
public sealed record PreparationRequest(GameManifest Game, string ExportRoot, string? LocalArchivePath = null, bool AllowUnverifiedForTesting = false);
public static class GameIntegrationKind
{
    public const string BepInEx = "bepinex";
    public const string BuiltIn = "built-in";
    /// <summary>The game is the player's own Steam install. Nothing of the game is downloaded; the loader and
    /// director plugin are added to its folder, recorded, and can be removed again.</summary>
    public const string Steam = "steam";
}
public sealed record PreparedGame(string GameId, string Title, string ExportDirectory, string ExecutablePath, string AdapterId, DateTimeOffset PreparedAt)
{
    /// <summary>Set for Steam games: the director was added to this Steam app's own install folder.</summary>
    public string? SteamAppId { get; init; }
    /// <summary>The folder the game runs from (the export folder, or the Steam install folder).</summary>
    public string GameDirectory => SteamAppId is null ? ExportDirectory : Path.GetDirectoryName(ExecutablePath) ?? ExportDirectory;
}
public interface IGamePreparationService
{
    Task<PreparedGame> PrepareAsync(PreparationRequest request, IProgress<PreparationProgress>? progress = null, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PreparedGame>> GetPreparedGamesAsync(string exportRoot, CancellationToken cancellationToken = default);
    /// <summary>Deletes an export, or for a Steam game removes only the files VR AI Director added to its folder.</summary>
    Task RemoveAsync(PreparedGame game, CancellationToken cancellationToken = default)
        => Task.FromException(new NotSupportedException("Removing games is unavailable in this preparation service."));
}
public sealed record GameSession(int ProcessId, string PipeName, string SessionToken, PreparedGame Game);
public interface IGameLaunchService
{
    Task<GameSession> LaunchAsync(PreparedGame game, CancellationToken cancellationToken = default);
}
public enum DirectorCommandKind { SetStyle, LockShot, Automatic, SafeView, SetSmoothing, SetMinimumShotSeconds }
public sealed record DirectorCommand(DirectorCommandKind Kind, string? Value = null, double? Number = null);
public sealed record DirectorTelemetry(bool Connected, bool Ready, string Scene, string Shot, string Style, long FrameId, double ProgramFps, int Width, int Height, double? LocalLatencyMs, string? Warning, string? ProgramWindowTitle = null);
public interface IDirectorClient : IAsyncDisposable
{
    event EventHandler<DirectorTelemetry>? TelemetryChanged;
    Task ConnectAsync(GameSession session, CancellationToken cancellationToken = default);
    Task SendAsync(DirectorCommand command, CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
}
public sealed record CaptureTarget(string Id, string Title, string ProcessName, int ProcessId = 0);
public sealed record AudioDevice(string Id, string Name, bool IsInput);
public sealed record MediaConfiguration
{
    public int Width { get; init; } = 1280;
    public int Height { get; init; } = 720;
    public int FramesPerSecond { get; init; } = 30;
    public int BitrateKbps { get; init; } = 4000;
    public string RuntimeDirectory { get; init; } = "";
    public string RecordingDirectory { get; init; } = "";
    public string? MicrophoneDeviceId { get; init; }
    public string? GameAudioDeviceId { get; init; }
}
public sealed record MediaDiagnostics(bool IsSupportedPlatform, bool RuntimeAvailable, bool HardwareEncoderAvailable, string EncoderName, string[] Messages);
public sealed record MediaStatistics(bool PreviewReady, bool IsStreaming, bool IsRecording, double FramesPerSecond, long DroppedFrames, double CpuUsagePercent, float MicrophoneLevel, float GameAudioLevel, string? LastError)
{
    public MediaDiagnostics? Diagnostics { get; init; }
}
public sealed record StreamDestination(string ServerUrl, string StreamKey);
public interface IMediaEngine : IAsyncDisposable
{
    event EventHandler<MediaStatistics>? StatisticsChanged;
    Task<MediaDiagnostics> InitializeAsync(MediaConfiguration configuration, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CaptureTarget>> GetCaptureTargetsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AudioDevice>> GetAudioDevicesAsync(CancellationToken cancellationToken = default);
    Task SetCaptureTargetAsync(CaptureTarget target, CancellationToken cancellationToken = default);
    Task SetMicrophoneAsync(string? deviceId, CancellationToken cancellationToken = default);
    Task SetAudioLevelsAsync(float gameVolume, bool gameMuted, float microphoneVolume, bool microphoneMuted, CancellationToken cancellationToken = default);
    Task SetAudioProcessingAsync(AudioProcessingPreferences preferences, CancellationToken cancellationToken = default) => Task.FromException(new NotSupportedException("Audio processing is unavailable in this media engine."));
    void AttachPreview(nint windowHandle, int width, int height);
    void ResizePreview(int width, int height);
    void DetachPreview();
    Task StartStreamingAsync(StreamDestination destination, CancellationToken cancellationToken = default);
    Task StopStreamingAsync(CancellationToken cancellationToken = default);
    Task<string> StartRecordingAsync(CancellationToken cancellationToken = default);
    Task StopRecordingAsync(CancellationToken cancellationToken = default);
}
public sealed record AppPreferences
{
    public string CatalogUrl { get; init; } = "";
    public string ExportDirectory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "VR AI Director", "Games");
    public string RecordingDirectory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "VR AI Director");
    public string MediaRuntimeDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "media-runtime");
    public bool ReduceTransparency { get; init; }
    public bool ReduceMotion { get; init; }
    public bool LargeText { get; init; }
    public string? MicrophoneDeviceId { get; init; }
    public string StreamServerUrl { get; init; } = "rtmps://a.rtmps.youtube.com/live2";
    public int BitrateKbps { get; init; } = 4000;
    public AudioProcessingPreferences AudioProcessing { get; init; } = new();
    public DirectorPreset[] DirectorPresets { get; init; } = [];
    /// <summary>The player hid the Get started checklist on Studio.</summary>
    public bool HideGettingStarted { get; init; }
}
public sealed record DirectorPreset(string Name, string Style, double SmoothingSeconds, double MinimumShotSeconds);
public sealed record SessionRecord(string Id, string GameTitle, DateTimeOffset StartedAt, DateTimeOffset? EndedAt, string Status, string? RecordingPath, string? Error)
{
    /// <summary>The PC the session ran on, for sessions added from the player's account. Null for this PC.</summary>
    public string? Device { get; init; }
}
public interface ISettingsStore
{
    Task<AppPreferences> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppPreferences preferences, CancellationToken cancellationToken = default);
    Task<string?> GetStreamKeyAsync(CancellationToken cancellationToken = default);
    Task SaveStreamKeyAsync(string? streamKey, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SessionRecord>> GetSessionsAsync(CancellationToken cancellationToken = default);
    Task SaveSessionAsync(SessionRecord session, CancellationToken cancellationToken = default);
    Task DeleteSessionAsync(string sessionId, CancellationToken cancellationToken = default) => Task.FromException(new NotSupportedException("Session deletion is unavailable in this settings store."));
    /// <summary>The player's account sign-in token, kept protected for the Windows user.</summary>
    Task<string?> GetAccountTokenAsync(CancellationToken cancellationToken = default) => Task.FromResult<string?>(null);
    Task SaveAccountTokenAsync(string? token, CancellationToken cancellationToken = default) => Task.FromException(new NotSupportedException("Signing in is unavailable in this settings store."));
}
