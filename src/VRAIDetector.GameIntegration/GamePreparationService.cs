using System.Buffers;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using VRAIDetector.Core;

namespace VRAIDetector.GameIntegration;

public sealed class GamePreparationService : IGamePreparationService
{
    internal const string MetadataFile = "vraidetector-export.json";
    private const long MaxExpandedBytes = 8L * 1024 * 1024 * 1024;
    private const int MaxEntries = 100_000;
    private static readonly HttpClient DefaultHttp = new(new HttpClientHandler { AllowAutoRedirect = false, AutomaticDecompression = DecompressionMethods.None }) { Timeout = TimeSpan.FromMinutes(30) };
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };
    internal const string ProfilePath = "BepInEx/config/vraidetector-profile.json";
    internal const string PluginPath = "BepInEx/plugins/VRAIDetector.UnityDirector.dll";
    private const string LoaderMarker = "BepInEx/core/BepInEx.dll";
    private readonly HttpClient _http;
    private readonly SteamLibrary _steam;

    public GamePreparationService() : this(DefaultHttp) { }
    public GamePreparationService(HttpClient httpClient) : this(httpClient, new SteamLibrary()) { }
    public GamePreparationService(HttpClient httpClient, SteamLibrary steam)
    {
        _http = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _steam = steam ?? throw new ArgumentNullException(nameof(steam));
    }

    public async Task<PreparedGame> PrepareAsync(PreparationRequest request, IProgress<PreparationProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        progress?.Report(new(PreparationStage.Validating, null, "Checking the game details"));
        ValidateManifest(request.Game, request.LocalArchivePath is { Length: > 0 }, request.AllowUnverifiedForTesting);
        if (string.IsNullOrWhiteSpace(request.ExportRoot)) throw new ArgumentException("Export root is required.", nameof(request));
        var root = Path.GetFullPath(request.ExportRoot);
        Directory.CreateDirectory(root);
        if (request.Game.Integration == GameIntegrationKind.Steam) return await PrepareSteamAsync(request.Game, root, progress, cancellationToken);
        var suffix = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(root, ".vraidetector-staging-" + suffix);
        var final = Path.Combine(root, $"{request.Game.Id}-{request.Game.Version}-{suffix[..8]}");
        Directory.CreateDirectory(stage);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            var archive = Path.Combine(stage, ".game-download.zip");
            if (request.LocalArchivePath is { Length: > 0 } local)
                await CopyBoundedAsync(local, archive, request.Game.GameArchive.MaximumBytes, cancellationToken,
                    new StageReporter(progress, PreparationStage.Downloading, $"Copying {Path.GetFileName(local)}"));
            else
                await DownloadAsync(request.Game.GameArchive, archive, new StageReporter(progress, PreparationStage.Downloading, $"Downloading {request.Game.Title}"), cancellationToken);
            await VerifyHashAsync(archive, request.Game.GameArchive.Sha256, cancellationToken,
                new StageReporter(progress, PreparationStage.Verifying, "Checking the download is complete and unchanged"));

            var content = Path.Combine(stage, "content");
            Directory.CreateDirectory(content);
            var paths = new ArchivePathRegistry();
            paths.Register(MetadataFile, false);
            var expanded = await ExtractSafeAsync(archive, content, "", paths, 0, cancellationToken,
                new StageReporter(progress, PreparationStage.Extracting, $"Unpacking {request.Game.Title}"));
            File.Delete(archive);
            var exeRelative = NormalizeRelative(request.Game.ExecutablePath, false);
            var exe = ContainedFile(content, exeRelative);
            if (!File.Exists(exe)) throw new InvalidDataException("Declared executable is absent from the original archive.");
            await VerifyHashAsync(exe, request.Game.ExecutableSha256, cancellationToken);

            var packages = request.Game.IntegrationPackages.Length;
            progress?.Report(new(PreparationStage.InstallingDirector, packages == 0 ? 1 : 0, packages == 0
                ? "The AI director is already built into this game" : "Adding the AI director"));
            for (var i = 0; i < packages; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var package = request.Game.IntegrationPackages[i];
                var packagePath = Path.Combine(stage, ".integration-" + i + ".zip");
                await DownloadAsync(package, packagePath, new StageReporter(progress, PreparationStage.InstallingDirector, $"Adding the AI director ({i + 1} of {packages})", i, packages), cancellationToken);
                await VerifyHashAsync(packagePath, package.Sha256, cancellationToken);
                var destination = NormalizeRelative(package.Destination, true);
                expanded = await ExtractSafeAsync(packagePath, content, destination, paths, expanded, cancellationToken);
                File.Delete(packagePath);
            }
            // All integration content is data. No catalog-defined commands or installers are run.
            var preparedAt = DateTimeOffset.UtcNow;
            var metadata = new ExportMetadata(1, request.Game.Id, request.Game.Title, request.Game.Version,
                request.Game.AdapterId, exeRelative, request.Game.ExecutableSha256.ToLowerInvariant(),
                request.Game.GameArchive.Sha256.ToLowerInvariant(), request.Game.IntegrationPackages.Select(p => p.Sha256.ToLowerInvariant()).ToArray(), preparedAt);
            await File.WriteAllTextAsync(Path.Combine(content, MetadataFile), JsonSerializer.Serialize(metadata, Json), cancellationToken);
            progress?.Report(new(PreparationStage.Exporting, null, "Finishing up"));
            cancellationToken.ThrowIfCancellationRequested();
            Directory.Move(content, final);
            progress?.Report(new(PreparationStage.Complete, 1, "Ready to launch"));
            return new PreparedGame(metadata.GameId, metadata.Title, final, Path.Combine(final, exeRelative.Replace('/', Path.DirectorySeparatorChar)), metadata.AdapterId, preparedAt);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    public async Task<IReadOnlyList<PreparedGame>> GetPreparedGamesAsync(string exportRoot, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exportRoot) || !Directory.Exists(exportRoot)) return [];
        var result = new List<PreparedGame>();
        foreach (var folder in Directory.EnumerateDirectories(exportRoot))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (Path.GetFileName(folder).StartsWith(".vraidetector-staging-", StringComparison.Ordinal)) continue;
            try { result.Add(await ReadPreparedGameAsync(folder, cancellationToken)); }
            // One unreadable or edited export folder is skipped; it doesn't hide every other prepared game.
            catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or UnauthorizedAccessException or InvalidDataException) { }
        }
        return result.OrderByDescending(p => p.PreparedAt).ToArray();
    }

    internal static async Task<PreparedGame> ReadPreparedGameAsync(string folder, CancellationToken ct)
    {
        var metadataPath = Path.Combine(folder, MetadataFile);
        var metadata = JsonSerializer.Deserialize<ExportMetadata>(await File.ReadAllTextAsync(metadataPath, ct), Json)
            ?? throw new InvalidDataException("Export metadata is invalid.");
        if (metadata.SchemaVersion != 1 || !ValidSlug(metadata.GameId) || !ValidSlug(metadata.AdapterId) || !ValidHash(metadata.ExecutableSha256))
            throw new InvalidDataException("Export metadata is invalid.");
        if (metadata.Kind == GameIntegrationKind.Steam)
        {
            if (metadata.GameDirectory is not { } directory || !Path.IsPathFullyQualified(directory) || metadata.SteamAppId is null ||
                !SteamLibrary.AppIdPattern().IsMatch(metadata.SteamAppId)) throw new InvalidDataException("Steam game record is invalid.");
            var steamExe = ContainedFile(directory, NormalizeRelative(metadata.ExecutablePath, false));
            if (!File.Exists(steamExe)) throw new FileNotFoundException("The Steam game is no longer installed.", steamExe);
            return new PreparedGame(metadata.GameId, metadata.Title, Path.GetFullPath(folder), steamExe, metadata.AdapterId, metadata.PreparedAt) { SteamAppId = metadata.SteamAppId };
        }
        var executable = ContainedFile(folder, NormalizeRelative(metadata.ExecutablePath, false));
        if (!File.Exists(executable)) throw new FileNotFoundException("Prepared executable is missing.", executable);
        return new PreparedGame(metadata.GameId, metadata.Title, Path.GetFullPath(folder), executable, metadata.AdapterId, metadata.PreparedAt);
    }

    internal static void ValidateManifest(GameManifest game, bool localArchiveProvided = false, bool allowUnverifiedForTesting = false)
    {
        ArgumentNullException.ThrowIfNull(game);
        var builtIn = game.Integration == GameIntegrationKind.BuiltIn;
        if (game.Integration == GameIntegrationKind.Steam) { ValidateSteamManifest(game, allowUnverifiedForTesting); return; }
        // A developer may install an Unverified build to test it; Unsupported builds are never prepared.
        var compatibilityAllowed = game.Compatibility == CompatibilityStatus.Supported ||
            allowUnverifiedForTesting && game.Compatibility == CompatibilityStatus.Unverified;
        if (game.SchemaVersion != 1 || !compatibilityAllowed || (!builtIn && game.Integration != GameIntegrationKind.BepInEx))
            throw new InvalidDataException("Only supported builds can be prepared.");
        if (!builtIn && game.Engine != "unity-mono" || builtIn && game.Engine is not ("unity-mono" or "unity-il2cpp"))
            throw new InvalidDataException("Games that use the plugin loader must be Unity Mono builds.");
        if (!ValidSlug(game.Id) || !ValidSlug(game.Version) || !ValidSlug(game.AdapterId) || game.AdapterId == "generic")
            throw new InvalidDataException("Game ID, version and a game-specific adapter ID are required.");
        if (string.IsNullOrWhiteSpace(game.Title) || game.Title.Length > 200 || !ValidHash(game.ExecutableSha256))
            throw new InvalidDataException("A title and actual executable SHA-256 fingerprint are required.");
        NormalizeRelative(game.ExecutablePath, false);
        ValidateAsset(game.GameArchive, localArchiveProvided);
        if (!string.IsNullOrEmpty(game.GameArchive.Destination)) throw new InvalidDataException("Original archive destination must be the export root.");
        if (game.IntegrationPackages is null || game.IntegrationPackages.Length > 8 ||
            (builtIn ? game.IntegrationPackages.Length != 0 : game.IntegrationPackages.Length == 0))
            throw new InvalidDataException(builtIn ? "Games with VR AI Director built in do not use integration packages." : "At least one verified integration package is required.");
        foreach (var asset in game.IntegrationPackages) { ValidateAsset(asset, false); NormalizeRelative(asset.Destination, true); }
    }

    private static void ValidateSteamManifest(GameManifest game, bool allowUnverifiedForTesting)
    {
        var compatibilityAllowed = game.Compatibility == CompatibilityStatus.Supported ||
            allowUnverifiedForTesting && game.Compatibility == CompatibilityStatus.Unverified;
        if (game.SchemaVersion != 1 || !compatibilityAllowed) throw new InvalidDataException("Only supported games can be prepared.");
        if (ManifestValidator.Validate(game) is { Count: > 0 } errors) throw new InvalidDataException(string.Join(" ", errors));
        if (!ValidSlug(game.Id) || !ValidSlug(game.AdapterId) || game.AdapterId == "generic")
            throw new InvalidDataException("Game ID and a game-specific adapter ID are required.");
        if (game.IntegrationPackages.Length > 8) throw new InvalidDataException("At most eight integration packages are allowed.");
        foreach (var asset in game.IntegrationPackages) { ValidateAsset(asset, false); NormalizeRelative(asset.Destination, true); }
    }

    /// <summary>Adds the loader, the director plugin and a profile to the player's own Steam install. Game files are never
    /// replaced: a file that already exists is skipped when identical, overwritten only if VR AI Director added it before,
    /// and otherwise stops the install. Every added file is recorded so <see cref="RemoveAsync"/> can take it out again.</summary>
    private async Task<PreparedGame> PrepareSteamAsync(GameManifest game, string root, IProgress<PreparationProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new(PreparationStage.Validating, null, $"Finding {game.Title} in your Steam library"));
        var folder = _steam.FindGameDirectory(game.SteamAppId)
            ?? throw new InvalidDataException($"{game.Title} isn't installed in Steam on this PC. Install it in Steam, then try again.");
        var exe = UnityGameFolder.FindMonoExecutable(folder, string.IsNullOrEmpty(game.ExecutablePath) ? null : game.ExecutablePath, game.Title);
        if (File.Exists(Path.Combine(folder, "BepInEx", "core", "BepInEx.Core.dll")))
            throw new InvalidDataException($"{game.Title} already has BepInEx 6 installed. The director needs BepInEx 5; remove BepInEx 6 from the game folder first.");
        var record = Path.Combine(root, $"{game.Id}-steam");
        var ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var previous = TryReadMetadata(record);
        if (previous?.Kind == GameIntegrationKind.Steam && string.Equals(previous.GameDirectory, folder, StringComparison.OrdinalIgnoreCase))
            ours.UnionWith(previous.InstalledFiles ?? []);
        var existingLoader = File.Exists(ContainedFile(folder, LoaderMarker)) && !ours.Contains(LoaderMarker);

        var stage = Path.Combine(root, ".vraidetector-staging-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var written = new List<string>();
        try
        {
            // 1. Download, verify and unpack every package into staging first, so nothing touches the game until all are good.
            var plan = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // relative path in game → staged file
            for (var i = 0; i < game.IntegrationPackages.Length; i++)
            {
                ct.ThrowIfCancellationRequested();
                var package = game.IntegrationPackages[i];
                var zip = Path.Combine(stage, $"package-{i}.zip");
                await DownloadAsync(package, zip, new StageReporter(progress, PreparationStage.Downloading,
                    $"Downloading the AI director ({i + 1} of {game.IntegrationPackages.Length})", i, game.IntegrationPackages.Length), ct);
                await VerifyHashAsync(zip, package.Sha256, ct);
                var unpacked = Path.Combine(stage, $"package-{i}");
                Directory.CreateDirectory(unpacked);
                var paths = new ArchivePathRegistry();
                await ExtractSafeAsync(zip, unpacked, NormalizeRelative(package.Destination, true), paths, 0, ct);
                // A game that is already modded keeps its own BepInEx 5; only the director is added to it.
                if (existingLoader && File.Exists(Path.Combine(unpacked, "winhttp.dll"))) continue;
                foreach (var file in Directory.EnumerateFiles(unpacked, "*", SearchOption.AllDirectories))
                    plan[Path.GetRelativePath(unpacked, file).Replace('\\', '/')] = file;
            }
            if (!plan.ContainsKey(PluginPath)) throw new InvalidDataException("The director packages don't contain the VR AI Director plugin.");
            var profile = Path.Combine(stage, "profile.json");
            await File.WriteAllTextAsync(profile, JsonSerializer.Serialize(new SteamProfile(game.AdapterId)), ct);
            plan[ProfilePath] = profile;
            var appIdFile = Path.Combine(stage, "steam_appid.txt");
            await File.WriteAllTextAsync(appIdFile, game.SteamAppId, ct);
            // With steam_appid.txt present Steam lets the game start directly instead of relaunching it, which would drop
            // the session variables the director needs. An existing file is left alone.
            if (!File.Exists(Path.Combine(folder, "steam_appid.txt")) || ours.Contains("steam_appid.txt")) plan["steam_appid.txt"] = appIdFile;

            // 2. Check every target before copying anything.
            progress?.Report(new(PreparationStage.InstallingDirector, null, $"Adding VR AI Director to {game.Title}"));
            var copies = new List<(string Source, string Target, string Relative)>();
            var conflicts = new List<string>();
            foreach (var (relative, source) in plan.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
            {
                var target = ContainedFile(folder, NormalizeRelative(relative, false));
                if (Directory.Exists(target)) { conflicts.Add(relative); continue; }
                if (File.Exists(target) && !ours.Contains(relative))
                {
                    if (!await SameContentAsync(source, target, ct)) conflicts.Add(relative);
                    continue; // identical file that VR AI Director did not add: leave it and do not claim it
                }
                copies.Add((source, target, relative));
            }
            if (conflicts.Count > 0)
                throw new InvalidDataException($"{game.Title}'s folder already has files VR AI Director would need to replace: " +
                    string.Join(", ", conflicts.Take(5)) + (conflicts.Count > 5 ? "…" : "") + ". Remove the other mod that added them, then try again.");

            // 3. Copy. If anything fails, files this run added are removed again.
            var copying = new StageReporter(progress, PreparationStage.InstallingDirector, $"Adding VR AI Director to {game.Title}");
            var copied = 0;
            foreach (var (source, target, relative) in copies)
            {
                ct.ThrowIfCancellationRequested();
                copying.Report((double)copied++ / Math.Max(1, copies.Count));
                var existed = File.Exists(target);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(source, target, overwrite: true);
                if (!existed) written.Add(target);
                ours.Add(relative);
            }
            ours.IntersectWith(ours.Where(r => File.Exists(ContainedFile(folder, r))).ToArray());

            var preparedAt = DateTimeOffset.UtcNow;
            var executableHash = await HashFileAsync(Path.Combine(folder, exe), ct);
            var metadata = new ExportMetadata(1, game.Id, game.Title, game.Version, game.AdapterId, exe, executableHash, "", [],
                preparedAt, GameIntegrationKind.Steam, folder, game.SteamAppId, ours.Order(StringComparer.OrdinalIgnoreCase).ToArray());
            Directory.CreateDirectory(record);
            var temporary = Path.Combine(record, MetadataFile + ".tmp");
            await File.WriteAllTextAsync(temporary, JsonSerializer.Serialize(metadata, Json), ct);
            File.Move(temporary, Path.Combine(record, MetadataFile), overwrite: true);
            written.Clear();
            progress?.Report(new(PreparationStage.Complete, 1, "Ready to launch"));
            return new PreparedGame(game.Id, game.Title, record, Path.Combine(folder, exe), game.AdapterId, preparedAt) { SteamAppId = game.SteamAppId };
        }
        finally
        {
            foreach (var file in written) try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }

    public async Task RemoveAsync(PreparedGame game, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(game);
        var folder = Path.GetFullPath(game.ExportDirectory);
        var metadata = TryReadMetadata(folder) ?? throw new InvalidDataException("This folder was not prepared by VR AI Director.");
        if (metadata.Kind == GameIntegrationKind.Steam && metadata.GameDirectory is { } gameFolder && Directory.Exists(gameFolder))
        {
            foreach (var relative in metadata.InstalledFiles ?? [])
            {
                cancellationToken.ThrowIfCancellationRequested();
                var path = ContainedFile(gameFolder, NormalizeRelative(relative, false));
                if (File.Exists(path)) File.Delete(path);
            }
            // BepInEx writes its own cache, logs and config at runtime. Remove the whole folder only when VR AI Director
            // installed the loader and nothing but BepInEx's own runtime files is left: another mod's plugins, patchers or
            // config files are never deleted.
            var bepinex = Path.Combine(gameFolder, "BepInEx");
            var plugins = Path.Combine(bepinex, "plugins");
            if ((metadata.InstalledFiles ?? []).Contains(LoaderMarker, StringComparer.OrdinalIgnoreCase) && Directory.Exists(bepinex) &&
                OnlyBepInExRuntimeFilesLeft(bepinex))
                Directory.Delete(bepinex, recursive: true);
            else
            {
                RemoveEmptyDirectories(plugins);
                RemoveEmptyDirectories(Path.Combine(bepinex, "config"));
                RemoveEmptyDirectories(Path.Combine(bepinex, "core"));
            }
        }
        await Task.Yield();
        Directory.Delete(folder, recursive: true);
    }

    /// <summary>Whether the BepInEx folder holds only what BepInEx 5 writes by itself while running (its cache, its log
    /// and its own BepInEx.cfg), so deleting it can't remove another mod's files.</summary>
    internal static bool OnlyBepInExRuntimeFilesLeft(string bepinex)
    {
        foreach (var file in Directory.EnumerateFiles(bepinex, "*", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(bepinex, file).Replace('\\', '/');
            var runtimeFile = relative.StartsWith("cache/", StringComparison.OrdinalIgnoreCase) ||
                relative is "LogOutput.log" or "ErrorLog.log" || relative.Equals("config/BepInEx.cfg", StringComparison.OrdinalIgnoreCase);
            if (!runtimeFile) return false;
        }
        return true;
    }

    private static void RemoveEmptyDirectories(string directory)
    {
        if (!Directory.Exists(directory)) return;
        // A junction or symbolic link is never followed: one pointing back up the tree would recurse forever.
        if (new DirectoryInfo(directory).Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        foreach (var child in Directory.EnumerateDirectories(directory)) RemoveEmptyDirectories(child);
        if (!Directory.EnumerateFileSystemEntries(directory).Any()) Directory.Delete(directory);
    }

    private static ExportMetadata? TryReadMetadata(string folder)
    {
        try { return JsonSerializer.Deserialize<ExportMetadata>(File.ReadAllText(Path.Combine(folder, MetadataFile)), Json); }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<bool> SameContentAsync(string first, string second, CancellationToken ct) =>
        new FileInfo(first).Length == new FileInfo(second).Length && await HashFileAsync(first, ct) == await HashFileAsync(second, ct);

    internal static async Task<string> HashFileAsync(string path, CancellationToken ct)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, ct)).ToLowerInvariant();
    }

    /// <summary>Profile for a game without a tested hierarchy: follow whichever camera renders to the headset.</summary>
    private sealed record SteamProfile(string AdapterId)
    {
        public bool AutoDetectHead { get; init; } = true;
        public int OcclusionMask { get; init; } = -1;
        public float FocusHeight { get; init; } = 0.1f;
        public float CollisionRadius { get; init; } = 0.35f;
    }

    private static void ValidateAsset(PackageAsset asset, bool urlOptional)
    {
        if (asset is null || !ValidHash(asset.Sha256) || asset.MaximumBytes is < 1 or > MaxExpandedBytes ||
            (!urlOptional || !string.IsNullOrEmpty(asset.Url)) && !ManifestValidator.IsPublicHttpsUrl(asset.Url))
            throw new InvalidDataException("Assets require a public HTTPS URL, SHA-256 and bounded size.");
    }

    private static bool ValidSlug(string? value) => value is { Length: > 0 and <= 80 } && !value.EndsWith('.') &&
        Regex.IsMatch(value, "^[A-Za-z0-9][A-Za-z0-9._-]*$") && value is not "." and not ".." &&
        !Regex.IsMatch(value, "^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$", RegexOptions.IgnoreCase);
    private static bool ValidHash(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    internal static string NormalizeRelative(string path, bool allowEmpty)
    {
        if (!ManifestValidator.IsSafeRelativePath(path, allowEmpty)) throw new InvalidDataException("Unsafe archive path.");
        return path.Replace('\\', '/');
    }

    private static string ContainedFile(string root, string relative)
    {
        var fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(fullRoot, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new InvalidDataException("Path escapes export root.");
        return full;
    }

    private static async Task CopyBoundedAsync(string source, string target, long max, CancellationToken ct, StageReporter? reporter = null)
    {
        using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (input.Length > max) throw new InvalidDataException("Local archive exceeds manifest size limit.");
        using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            long total = 0;
            int count;
            while ((count = await input.ReadAsync(buffer, ct)) != 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, count), ct);
                total += count;
                reporter?.Report(input.Length > 0 ? (double)total / input.Length : null, total, input.Length);
            }
            reporter?.Report(1, total, input.Length, force: true);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private async Task DownloadAsync(PackageAsset asset, string target, StageReporter? reporter, CancellationToken ct)
    {
        var url = new Uri(asset.Url);
        for (var redirect = 0; ; redirect++)
        {
            if (redirect > 5) throw new InvalidDataException("Too many redirects.");
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                var location = response.Headers.Location ?? throw new InvalidDataException("Redirect has no location.");
                url = location.IsAbsoluteUri ? location : new Uri(url, location);
                if (!ManifestValidator.IsPublicHttpsUrl(url.AbsoluteUri)) throw new InvalidDataException("Asset redirect must remain public HTTPS.");
                continue;
            }
            response.EnsureSuccessStatusCode();
            long? size = response.Content.Headers.ContentLength;
            if (size > asset.MaximumBytes) throw new InvalidDataException("Asset exceeds manifest size limit.");
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            await using var file = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            var buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long total = 0;
                int count;
                // HttpClient's timeout doesn't cover reading the body. A download that sends nothing for 60 seconds is
                // stopped with an error instead of waiting until the player cancels.
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
                while (true)
                {
                    stall.CancelAfter(TimeSpan.FromSeconds(60));
                    try { count = await stream.ReadAsync(buffer, stall.Token); }
                    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                    { throw new IOException("The download stopped: the server sent nothing for 60 seconds. Try again."); }
                    if (count == 0) break;
                    total += count;
                    if (total > asset.MaximumBytes) throw new InvalidDataException("Asset exceeds manifest size limit.");
                    await file.WriteAsync(buffer.AsMemory(0, count), ct);
                    reporter?.Report(size is > 0 ? (double)total / size.Value : null, total, size);
                }
                reporter?.Report(1, total, size ?? total, force: true);
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
            return;
        }
    }

    internal static async Task VerifyHashAsync(string path, string expected, CancellationToken ct, StageReporter? reporter = null)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(1024 * 1024);
        try
        {
            long done = 0;
            int count;
            while ((count = await stream.ReadAsync(buffer, ct)) != 0)
            {
                hash.AppendData(buffer, 0, count);
                done += count;
                reporter?.Report(stream.Length > 0 ? (double)done / stream.Length : null, done, stream.Length);
            }
            reporter?.Report(1, done, stream.Length, force: true);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
        var actual = Convert.ToHexString(hash.GetHashAndReset());
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException($"SHA-256 mismatch for {Path.GetFileName(path)}.");
    }

    private static async Task<long> ExtractSafeAsync(string archivePath, string outputRoot, string prefix, ArchivePathRegistry paths, long expanded, CancellationToken ct, StageReporter? reporter = null)
    {
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.Entries.Count > MaxEntries) throw new InvalidDataException("Archive has too many entries.");
        var done = 0;
        foreach (var entry in zip.Entries)
        {
            ct.ThrowIfCancellationRequested();
            reporter?.Report((double)done++ / Math.Max(1, zip.Entries.Count), done, zip.Entries.Count);
            var raw = entry.FullName.Replace('\\', '/');
            if (raw.Length == 0) continue;
            var isDirectory = raw.EndsWith('/');
            var relative = NormalizeRelative(isDirectory ? raw[..^1] : raw, false);
            var combined = prefix.Length == 0 ? relative : prefix + '/' + relative;
            // Unix mode in the upper 16 bits: reject links and nonregular special files.
            var mode = (entry.ExternalAttributes >> 16) & 0xF000;
            if (mode is not (0 or 0x8000 or 0x4000) || (isDirectory && mode == 0x8000) || (!isDirectory && mode == 0x4000))
                throw new InvalidDataException("Archive contains a link or special file.");
            paths.Register(combined, isDirectory);
            var destination = ContainedFile(outputRoot, combined);
            if (isDirectory)
            {
                if (File.Exists(destination)) throw new InvalidDataException("Archive directory conflicts with a file.");
                Directory.CreateDirectory(destination);
                continue;
            }
            if (Directory.Exists(destination) || File.Exists(destination)) throw new InvalidDataException("Archive would overwrite content.");
            if (entry.Length < 0 || entry.Length > MaxExpandedBytes - expanded || (entry.CompressedLength == 0 && entry.Length > 0) ||
                (entry.CompressedLength > 0 && entry.Length / Math.Max(1, entry.CompressedLength) > 200))
                throw new InvalidDataException("Archive exceeds expansion limits.");
            expanded += entry.Length;
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            await using var source = entry.Open();
            await using var target = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous);
            var buffer = ArrayPool<byte>.Shared.Rent(81920);
            try
            {
                long written = 0;
                int count;
                while ((count = await source.ReadAsync(buffer, ct)) > 0)
                {
                    written += count;
                    if (written > entry.Length) throw new InvalidDataException("Archive entry expanded past declared length.");
                    await target.WriteAsync(buffer.AsMemory(0, count), ct);
                }
                if (written != entry.Length) throw new InvalidDataException("Archive entry length mismatch.");
            }
            finally { ArrayPool<byte>.Shared.Return(buffer); }
        }
        reporter?.Report(1, zip.Entries.Count, zip.Entries.Count, force: true);
        return expanded;
    }
}

/// <summary>Reports one stage's progress at most every 150 ms (and always the final update), so a large game doesn't
/// flood the window with updates. With a part index and count, the fraction covers that part of the stage only.</summary>
internal sealed class StageReporter(IProgress<PreparationProgress>? progress, PreparationStage stage, string message, int part = 0, int parts = 1)
{
    private long _last;
    public void Report(double? fraction, long done = 0, long? total = null, bool force = false)
    {
        if (progress is null) return;
        var now = System.Diagnostics.Stopwatch.GetTimestamp();
        if (!force && _last != 0 && System.Diagnostics.Stopwatch.GetElapsedTime(_last, now) < TimeSpan.FromMilliseconds(150)) return;
        _last = now;
        double? overall = fraction is { } f && double.IsFinite(f) ? (part + Math.Clamp(f, 0, 1)) / Math.Max(1, parts) : null;
        progress.Report(new(stage, overall, message, done, total));
    }
}

internal sealed record ExportMetadata(int SchemaVersion, string GameId, string Title, string Version, string AdapterId,
    string ExecutablePath, string ExecutableSha256, string GameArchiveSha256, string[] IntegrationSha256, DateTimeOffset PreparedAt,
    string? Kind = null, string? GameDirectory = null, string? SteamAppId = null, string[]? InstalledFiles = null);

internal sealed class ArchivePathRegistry
{
    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _directories = new(StringComparer.OrdinalIgnoreCase);

    public void Register(string relative, bool directory)
    {
        var pieces = relative.Split('/');
        var parent = "";
        for (var i = 0; i < pieces.Length - 1; i++)
        {
            parent = parent.Length == 0 ? pieces[i] : parent + "/" + pieces[i];
            if (_files.ContainsKey(parent)) throw new InvalidDataException("Archive path descends through a file.");
            if (_directories.TryGetValue(parent, out var original) && original != parent)
                throw new InvalidDataException("Archive contains paths differing only by case.");
            _directories[parent] = parent;
        }
        if (_files.ContainsKey(relative)) throw new InvalidDataException("Archive would overwrite a file.");
        if (_directories.TryGetValue(relative, out var existing) && (existing != relative || !directory))
            throw new InvalidDataException("Archive has a file/directory or case conflict.");
        if (directory) _directories[relative] = relative;
        else _files[relative] = relative;
    }
}
