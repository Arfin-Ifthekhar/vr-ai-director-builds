using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using VRAIDetector.Core;

namespace VRAIDetector.GameIntegration;

public sealed class GameLaunchService : IGameLaunchService
{
    private readonly SteamLibrary _steam;
    public GameLaunchService() : this(new SteamLibrary()) { }
    public GameLaunchService(SteamLibrary steam) => _steam = steam;

    public async Task<GameSession> LaunchAsync(PreparedGame game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Prepared Unity Mono games launch on Windows.");
        cancellationToken.ThrowIfCancellationRequested();
        var canonical = await GamePreparationService.ReadPreparedGameAsync(game.ExportDirectory, cancellationToken);
        if (!string.Equals(canonical.GameId, game.GameId, StringComparison.Ordinal) ||
            !string.Equals(canonical.ExecutablePath, Path.GetFullPath(game.ExecutablePath), StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(canonical.AdapterId, game.AdapterId, StringComparison.Ordinal))
            throw new InvalidDataException("Prepared game does not match its export metadata.");
        var metadata = JsonSerializer.Deserialize<ExportMetadata>(await File.ReadAllTextAsync(Path.Combine(game.ExportDirectory, GamePreparationService.MetadataFile), cancellationToken))
            ?? throw new InvalidDataException("Export metadata is invalid.");
        var workingDirectory = canonical.ExportDirectory;
        if (canonical.SteamAppId is not null)
        {
            // Steam updates its games, so there is no fixed fingerprint. Check instead that it is still a Mono build
            // with the director in place, and that Steam is running so the game's own Steam check passes.
            workingDirectory = canonical.GameDirectory;
            UnityGameFolder.FindMonoExecutable(workingDirectory, Path.GetFileName(canonical.ExecutablePath), canonical.Title);
            if (!File.Exists(Path.Combine(workingDirectory, GamePreparationService.PluginPath.Replace('/', Path.DirectorySeparatorChar))))
                throw new InvalidDataException($"The director is missing from {canonical.Title}. Steam may have reset the folder; add the director again from the Game library.");
            await EnsureSteamRunningAsync(cancellationToken);
        }
        else await GamePreparationService.VerifyHashAsync(canonical.ExecutablePath, metadata.ExecutableSha256, cancellationToken);
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var pipeName = "vraidetector-" + Guid.NewGuid().ToString("N");
        var start = new ProcessStartInfo(canonical.ExecutablePath)
        {
            UseShellExecute = false,
            WorkingDirectory = workingDirectory,
        };
        foreach (var argument in WindowedArguments) start.ArgumentList.Add(argument);
        start.Environment["VRAIDETECTOR_PIPE"] = pipeName;
        start.Environment["VRAIDETECTOR_TOKEN"] = token;
        start.Environment["VRAIDETECTOR_ADAPTER"] = canonical.AdapterId;
        using var process = Process.Start(start) ?? throw new IOException("Game process did not start.");
        return new GameSession(process.Id, pipeName, token, canonical);
    }

    /// <summary>Unity player options that open the game's desktop window as a 1280×720 window (the stream's size)
    /// instead of full screen. The headset view is unchanged. Full screen covered the whole desktop, so the player
    /// couldn't see the app's program preview or press Go live while playing. Unity ignores options it doesn't know.</summary>
    public static readonly IReadOnlyList<string> WindowedArguments = ["-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720"];

    private async Task EnsureSteamRunningAsync(CancellationToken ct)
    {
        if (SteamLibrary.IsSteamRunning()) return;
        var steam = _steam.SteamExecutable() ?? throw new InvalidOperationException("Steam isn't running. Open Steam and sign in, then launch again.");
        using (Process.Start(new ProcessStartInfo(steam, "-silent") { UseShellExecute = false })) { }
        for (var waited = 0; waited < 30 && !SteamLibrary.IsSteamRunning(); waited++) await Task.Delay(1000, ct);
        if (!SteamLibrary.IsSteamRunning()) throw new InvalidOperationException("Steam didn't start. Open Steam and sign in, then launch again.");
        await Task.Delay(TimeSpan.FromSeconds(8), ct); // give Steam time to sign in before the game checks for it
    }
}
