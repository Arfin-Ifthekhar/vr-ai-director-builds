using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class PreparationTests
{
    private static byte[] Zip(params (string Path, byte[] Bytes, int Attributes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            foreach (var (path, bytes, attributes) in entries)
            {
                var entry = zip.CreateEntry(path);
                entry.ExternalAttributes = attributes;
                using var output = entry.Open(); output.Write(bytes);
            }
        return buffer.ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));
    private static GameManifest Manifest(byte[] gameZip, byte[] packageZip, byte[] exe) => new()
    {
        Id = "testgame", Title = "Test Game", Version = "1.0", AdapterId = "testgame", Compatibility = CompatibilityStatus.Supported,
        ExecutablePath = "Game.exe", ExecutableSha256 = Hash(exe),
        GameArchive = new PackageAsset { Url = "https://example.test/game.zip", Sha256 = Hash(gameZip), MaximumBytes = 1024 * 1024 },
        IntegrationPackages = [new PackageAsset { Url = "https://example.test/plugin.zip", Sha256 = Hash(packageZip), MaximumBytes = 1024 * 1024 }]
    };
    private static HttpClient Client(byte[] package, byte[]? game = null) => new(new Handler(req =>
    {
        var bytes = req.RequestUri!.AbsolutePath.EndsWith("plugin.zip") ? package : game ?? throw new Exception("Unexpected download");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
    }));
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> response) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(response(request)); }
    private static string Temp() { var path = Path.Combine(Path.GetTempPath(), "vraidetector-tests-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(path); return path; }

    [Fact]
    public async Task Reports_every_step_in_order_with_real_progress_for_a_downloaded_game()
    {
        var exe = Encoding.UTF8.GetBytes("real executable fixture");
        // About 6 MB across 300 files, so download, verify and unpack each report several updates.
        var files = Enumerable.Range(0, 300).Select(i => ($"Game_Data/file{i}.bin", RandomNumberGenerator.GetBytes(20_000), 0)).Prepend(("Game.exe", exe, 0)).ToArray();
        var gameZip = Zip(files);
        var package = Zip(("BepInEx/plugins/Director.dll", [4, 5, 6], 0));
        var root = Temp();
        try
        {
            var reports = new List<PreparationProgress>();
            var progress = new CallbackProgress<PreparationProgress>(p => { lock (reports) reports.Add(p); });
            var slow = new HttpClient(new Handler(req => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new SlowStream(req.RequestUri!.AbsolutePath.EndsWith("plugin.zip") ? package : gameZip))
            }));
            var manifest = Manifest(gameZip, package, exe) with { GameArchive = new PackageAsset { Url = "https://example.test/game.zip", Sha256 = Hash(gameZip), MaximumBytes = 64 * 1024 * 1024 } };
            await new GamePreparationService(slow).PrepareAsync(new(manifest, Path.Combine(root, "exports")), progress);

            var stages = reports.Select(r => r.Stage).Distinct().ToArray();
            Assert.Equal([PreparationStage.Validating, PreparationStage.Downloading, PreparationStage.Verifying, PreparationStage.Extracting,
                PreparationStage.InstallingDirector, PreparationStage.Exporting, PreparationStage.Complete], stages);
            // Stages never go backwards, every fraction is a real 0–1 value, and the run ends at 100%.
            Assert.True(reports.Select(r => (int)r.Stage).Zip(reports.Skip(1).Select(r => (int)r.Stage)).All(p => p.Second >= p.First));
            Assert.All(reports.Where(r => r.Fraction is not null), r => Assert.InRange(r.Fraction!.Value, 0, 1));
            Assert.Equal(1, reports[^1].Fraction);
            var downloads = reports.Where(r => r.Stage == PreparationStage.Downloading && r.Fraction is not null).ToArray();
            Assert.True(downloads.Length >= 2, "download progress");
            Assert.Equal(gameZip.Length, downloads[^1].TotalBytes);
            Assert.Equal(1, downloads[^1].Fraction);
            Assert.Contains(reports, r => r.Stage == PreparationStage.Extracting && r.Fraction == 0);
            Assert.Contains(reports, r => r.Stage == PreparationStage.Extracting && r.Fraction == 1);
            Assert.Contains(reports, r => r.Stage == PreparationStage.Verifying && r.Fraction == 1);
            // Updates are throttled: a large game does not flood the window.
            Assert.True(reports.Count < 200, $"{reports.Count} updates");
            Assert.Equal("Ready to launch", reports[^1].Message);
        }
        finally { Directory.Delete(root, true); }
    }

    /// <summary>Serves bytes in small, slightly delayed chunks, like a real download.</summary>
    private sealed class SlowStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(8, cancellationToken);
            return await base.ReadAsync(buffer[..Math.Min(buffer.Length, 128 * 1024)], cancellationToken);
        }
    }

    [Fact]
    public async Task ExportsVerifiedGameWithoutTouchingSource()
    {
        var exe = Encoding.UTF8.GetBytes("real executable fixture");
        var gameZip = Zip(("Game.exe", exe, 0), ("Game_Data/data", [1, 2, 3], 0));
        var package = Zip(("BepInEx/plugins/Director.dll", [4, 5, 6], 0), ("BepInEx/config/vraidetector-profile.json", Encoding.UTF8.GetBytes("{\"AdapterId\":\"testgame\",\"HeadPath\":\"/Head\"}"), 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip");
            await File.WriteAllBytesAsync(source, gameZip);
            var service = new GamePreparationService(Client(package));
            var output = await service.PrepareAsync(new(Manifest(gameZip, package, exe), Path.Combine(root, "exports"), source));
            Assert.Equal(gameZip, await File.ReadAllBytesAsync(source));
            Assert.Equal(exe, await File.ReadAllBytesAsync(output.ExecutablePath));
            Assert.True(File.Exists(Path.Combine(output.ExportDirectory, "BepInEx", "plugins", "Director.dll")));
            Assert.True(File.Exists(Path.Combine(output.ExportDirectory, "vraidetector-export.json")));
            Assert.Single(await service.GetPreparedGamesAsync(Path.Combine(root, "exports")));
            Assert.DoesNotContain(Directory.GetDirectories(Path.Combine(root, "exports")), x => Path.GetFileName(x).StartsWith(".vraidetector-staging-"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task LocalOriginalArchiveMayHaveNoDownloadUrl()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0)); var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var normal = Manifest(game, package, exe);
            var localOnly = normal with { GameArchive = normal.GameArchive with { Url = "" } };
            var service = new GamePreparationService(Client(package));
            await Assert.ThrowsAsync<InvalidDataException>(() => service.PrepareAsync(new(localOnly, Path.Combine(root, "without-local"))));
            var output = await service.PrepareAsync(new(localOnly, Path.Combine(root, "with-local"), source));
            Assert.True(File.Exists(output.ExecutablePath));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("../escape.exe", 0)]
    [InlineData("C:/escape.exe", 0)]
    [InlineData("normal/../../escape.exe", 0)]
    [InlineData("link", -1610612736)]
    [InlineData("bad*name", 0)]
    [InlineData("bad?name", 0)]
    [InlineData("bad\"name", 0)]
    [InlineData("bad<name", 0)]
    [InlineData("bad>name", 0)]
    [InlineData("bad|name", 0)]
    [InlineData("COM0.txt", 0)]
    [InlineData("LPT0.txt", 0)]
    public async Task RejectsUnsafeArchiveAndLeavesNoExport(string entryName, int attributes)
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0), (entryName, [1], attributes));
        var package = Zip(("BepInEx/plugins/Director.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            await Assert.ThrowsAnyAsync<Exception>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(game, package, exe), exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsHashMismatchAndLeavesNoExport()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var actual = Zip(("Game.exe", exe, 0));
        var declared = Zip(("Game.exe", [42], 0));
        var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, actual);
            var exports = Path.Combine(root, "exports");
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(declared, package, exe), exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task CancellationCleansStaging()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0));
        var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            using var cts = new CancellationTokenSource(); cts.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(game, package, exe), exports, source), cancellationToken: cts.Token));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsUnverifiedManifestBeforeWriting()
    {
        var game = Zip(("Game.exe", [1], 0)); var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var bad = Manifest(game, package, [1]) with { Compatibility = CompatibilityStatus.Unverified };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(bad, Path.Combine(root, "exports"))));
            Assert.False(Directory.Exists(Path.Combine(root, "exports")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsFileUsedAsDirectoryAcrossPackages()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0), ("BepInEx", [7], 0));
        var package = Zip(("BepInEx/plugins/Director.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(game, package, exe), exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task CancellationAfterExtractionCleansStaging()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0));
        var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            using var cts = new CancellationTokenSource();
            var progress = new CallbackProgress<PreparationProgress>(p => { if (p.Stage == PreparationStage.InstallingDirector) cts.Cancel(); });
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(game, package, exe), exports, source), progress, cts.Token));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsExecutableFingerprintMismatch()
    {
        var actualExe = Encoding.UTF8.GetBytes("build two");
        var declaredExe = Encoding.UTF8.GetBytes("build one");
        var game = Zip(("Game.exe", actualExe, 0));
        var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(Manifest(game, package, declaredExe), exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsHttpsDowngradeRedirect()
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0));
        var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var exports = Path.Combine(root, "exports");
            using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("http://example.test/unsafe.zip") } }));
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(client).PrepareAsync(new(Manifest(game, package, exe), exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("https://127.0.0.1/game.zip")]
    [InlineData("https://files.local./game.zip")]
    [InlineData("https://user:pass@example.test/game.zip")]
    [InlineData("https://example.test:8443/game.zip")]
    [InlineData("https://example.test/game.zip#fragment")]
    public async Task RejectsNonpublicOriginalAssetUrl(string url)
    {
        var exe = Encoding.UTF8.GetBytes("exe");
        var game = Zip(("Game.exe", exe, 0)); var package = Zip(("plugin.dll", [2], 0));
        var bad = Manifest(game, package, exe) with { GameArchive = Manifest(game, package, exe).GameArchive with { Url = url } };
        var root = Temp();
        try
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package, game)).PrepareAsync(new(bad, Path.Combine(root, "exports"))));
            Assert.False(Directory.Exists(Path.Combine(root, "exports")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task RejectsPrivateHttpsRedirectAndTooManyPackages()
    {
        var exe = Encoding.UTF8.GetBytes("exe"); var game = Zip(("Game.exe", exe, 0)); var package = Zip(("plugin.dll", [2], 0));
        var root = Temp();
        try
        {
            var source = Path.Combine(root, "original.zip"); await File.WriteAllBytesAsync(source, game);
            var baseManifest = Manifest(game, package, exe);
            using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Redirect) { Headers = { Location = new Uri("https://127.0.0.1/private.zip") } }));
            var exports = Path.Combine(root, "exports");
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(client).PrepareAsync(new(baseManifest, exports, source)));
            var tooMany = baseManifest with { IntegrationPackages = Enumerable.Repeat(baseManifest.IntegrationPackages[0], 9).ToArray() };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(tooMany, exports, source)));
            var privateIntegration = baseManifest with { IntegrationPackages = [baseManifest.IntegrationPackages[0] with { Url = "https://files.local./plugin.zip" }] };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package)).PrepareAsync(new(privateIntegration, exports, source)));
            Assert.Empty(Directory.GetFileSystemEntries(exports));
        }
        finally { Directory.Delete(root, true); }
    }

    private sealed class CallbackProgress<T>(Action<T> callback) : IProgress<T>
    { public void Report(T value) => callback(value); }

    private static GameManifest BuiltIn(byte[] gameZip, byte[] exe) => Manifest(gameZip, [], exe) with
    {
        Integration = GameIntegrationKind.BuiltIn, IntegrationPackages = [],
        GameArchive = new PackageAsset { Url = "https://example.test/game.zip", Sha256 = Hash(gameZip), MaximumBytes = 1024 * 1024 }
    };

    [Fact]
    public async Task PreparesBuiltInDirectorGameWithoutIntegrationPackages()
    {
        var exe = Encoding.UTF8.GetBytes("game with director built in");
        var gameZip = Zip(("firsthand.exe", exe, 0), ("firsthand_Data/StreamingAssets/vraidirector-profile.json", Encoding.UTF8.GetBytes("{\"AdapterId\":\"testgame\"}"), 0));
        var root = Temp();
        try
        {
            var manifest = BuiltIn(gameZip, exe) with { ExecutablePath = "firsthand.exe" };
            var output = await new GamePreparationService(Client([], gameZip)).PrepareAsync(new(manifest, Path.Combine(root, "exports")));
            Assert.Equal(exe, await File.ReadAllBytesAsync(output.ExecutablePath));
            Assert.False(Directory.Exists(Path.Combine(output.ExportDirectory, "BepInEx")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task BuiltInGamesAcceptIl2CppButLoaderGamesDoNot()
    {
        var exe = Encoding.UTF8.GetBytes("il2cpp game");
        var gameZip = Zip(("Game.exe", exe, 0));
        var package = Zip(("BepInEx/plugins/Director.dll", [4], 0));
        var root = Temp();
        try
        {
            var builtIn = BuiltIn(gameZip, exe) with { Engine = "unity-il2cpp" };
            await new GamePreparationService(Client([], gameZip)).PrepareAsync(new(builtIn, Path.Combine(root, "a")));
            var loader = Manifest(gameZip, package, exe) with { Engine = "unity-il2cpp" };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package, gameZip)).PrepareAsync(new(loader, Path.Combine(root, "b"))));
            var builtInWithPackages = BuiltIn(gameZip, exe) with { IntegrationPackages = Manifest(gameZip, package, exe).IntegrationPackages };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client(package, gameZip)).PrepareAsync(new(builtInWithPackages, Path.Combine(root, "c"))));
            var unknown = BuiltIn(gameZip, exe) with { Integration = "script" };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client([], gameZip)).PrepareAsync(new(unknown, Path.Combine(root, "d"))));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public async Task UnverifiedBuildsInstallOnlyForDeveloperTestingAndUnsupportedNever()
    {
        var exe = Encoding.UTF8.GetBytes("unverified game");
        var gameZip = Zip(("Game.exe", exe, 0));
        var root = Temp();
        try
        {
            var unverified = BuiltIn(gameZip, exe) with { Compatibility = CompatibilityStatus.Unverified };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client([], gameZip)).PrepareAsync(new(unverified, Path.Combine(root, "a"))));
            var tested = await new GamePreparationService(Client([], gameZip)).PrepareAsync(new(unverified, Path.Combine(root, "b"), AllowUnverifiedForTesting: true));
            Assert.True(File.Exists(tested.ExecutablePath));
            var unsupported = unverified with { Compatibility = CompatibilityStatus.Unsupported };
            await Assert.ThrowsAsync<InvalidDataException>(() => new GamePreparationService(Client([], gameZip)).PrepareAsync(new(unsupported, Path.Combine(root, "c"), AllowUnverifiedForTesting: true)));
        }
        finally { Directory.Delete(root, true); }
    }
}
