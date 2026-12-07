using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class SteamGameTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vraid-steam-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] _loader = Zip(("winhttp.dll", "doorstop"u8.ToArray()), ("doorstop_config.ini", "[General]"u8.ToArray()), ("BepInEx/core/BepInEx.dll", "bepinex5"u8.ToArray()));
    private readonly byte[] _plugin = Zip(("BepInEx/plugins/VRAIDetector.UnityDirector.dll", "director"u8.ToArray()));

    public SteamGameTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    private static byte[] Zip(params (string Path, byte[] Bytes)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, true))
            foreach (var (path, bytes) in entries) { using var output = zip.CreateEntry(path).Open(); output.Write(bytes); }
        return buffer.ToArray();
    }
    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private GameManifest Game(string appId = "450540") => new()
    {
        Id = "h3vr", Title = "H3VR", Version = "steam", AdapterId = "h3vr-auto", Integration = GameIntegrationKind.Steam, SteamAppId = appId,
        Compatibility = CompatibilityStatus.Supported, ExecutablePath = "", ExecutableSha256 = "",
        GameArchive = new PackageAsset { Url = "", Sha256 = "", MaximumBytes = 0 },
        IntegrationPackages =
        [
            new PackageAsset { Url = "https://example.test/loader.zip", Sha256 = Hash(_loader), MaximumBytes = 1024 * 1024 },
            new PackageAsset { Url = "https://example.test/plugin.zip", Sha256 = Hash(_plugin), MaximumBytes = 1024 * 1024 },
        ],
    };

    private GamePreparationService Service() => new(new HttpClient(new Handler(_loader, _plugin)), new SteamLibrary([Path.Combine(_root, "Steam")]));

    private sealed class Handler(byte[] loader, byte[] plugin) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new ByteArrayContent(request.RequestUri!.AbsolutePath.EndsWith("loader.zip") ? loader : plugin) });
    }

    /// <summary>A Steam install with the game in a second library, as Steam lays it out on disk.</summary>
    private string InstallGame(bool il2cpp = false)
    {
        var steam = Path.Combine(_root, "Steam");
        var library = Path.Combine(_root, "Games Library");
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"),
            $"\"libraryfolders\"\n{{\n\t\"0\"\n\t{{\n\t\t\"path\"\t\t\"{steam.Replace("\\", "\\\\")}\"\n\t}}\n\t\"1\"\n\t{{\n\t\t\"path\"\t\t\"{library.Replace("\\", "\\\\")}\"\n\t\t\"apps\"\n\t\t{{\n\t\t\t\"450540\"\t\t\"123\"\n\t\t}}\n\t}}\n}}\n");
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_450540.acf"),
            "\"AppState\"\n{\n\t\"appid\"\t\t\"450540\"\n\t\"name\"\t\t\"Hot Dogs, Horseshoes & Hand Grenades\"\n\t\"installdir\"\t\t\"H3VR\"\n}\n");
        var game = Path.Combine(library, "steamapps", "common", "H3VR");
        Directory.CreateDirectory(Path.Combine(game, "h3vr_Data", "Managed"));
        File.WriteAllText(Path.Combine(game, "h3vr.exe"), "game");
        File.WriteAllText(Path.Combine(game, "UnityCrashHandler64.exe"), "crash handler");
        File.WriteAllText(Path.Combine(game, "h3vr_Data", "Managed", "UnityEngine.CoreModule.dll"), "unity");
        if (il2cpp) File.WriteAllText(Path.Combine(game, "GameAssembly.dll"), "native");
        return game;
    }

    private static string[] Files(string folder) => Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
        .Select(f => Path.GetRelativePath(folder, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Finds_the_game_in_any_steam_library()
    {
        var game = InstallGame();
        var steam = new SteamLibrary([Path.Combine(_root, "Steam")]);
        Assert.Equal(2, steam.LibraryFolders().Count);
        Assert.Equal(Path.GetFullPath(game), steam.FindGameDirectory("450540"));
        Assert.Null(steam.FindGameDirectory("629730"));
        Assert.Equal("h3vr.exe", UnityGameFolder.FindMonoExecutable(game, null, "H3VR"));
        Assert.Throws<ArgumentException>(() => steam.FindGameDirectory("../1"));
    }

    [Fact]
    public async Task Adds_the_director_to_a_steam_game_and_removes_only_what_it_added()
    {
        var game = InstallGame();
        var before = Files(game);
        var exports = Path.Combine(_root, "exports");
        var service = Service();

        var prepared = await service.PrepareAsync(new PreparationRequest(Game(), exports));

        Assert.Equal("450540", prepared.SteamAppId);
        Assert.Equal(Path.Combine(game, "h3vr.exe"), prepared.ExecutablePath);
        Assert.Equal(Path.GetFullPath(game), prepared.GameDirectory);
        Assert.Equal("game", File.ReadAllText(Path.Combine(game, "h3vr.exe")));
        Assert.True(File.Exists(Path.Combine(game, "winhttp.dll")));
        Assert.Equal("450540", File.ReadAllText(Path.Combine(game, "steam_appid.txt")));
        using (var profile = JsonDocument.Parse(File.ReadAllText(Path.Combine(game, "BepInEx", "config", "vraidetector-profile.json"))))
        {
            Assert.Equal("h3vr-auto", profile.RootElement.GetProperty("AdapterId").GetString());
            Assert.True(profile.RootElement.GetProperty("AutoDetectHead").GetBoolean());
        }
        var listed = Assert.Single(await service.GetPreparedGamesAsync(exports));
        Assert.Equal("450540", listed.SteamAppId);

        // Preparing again (for example after an update) reuses its own files instead of reporting conflicts.
        await service.PrepareAsync(new PreparationRequest(Game(), exports));

        // BepInEx creates logs and caches at runtime; removal still clears its folder because it installed the loader.
        File.WriteAllText(Path.Combine(game, "BepInEx", "LogOutput.log"), "log");
        await service.RemoveAsync(listed);
        Assert.Equal(before, Files(game));
        Assert.Empty(await service.GetPreparedGamesAsync(exports));
    }

    [Fact]
    public async Task Keeps_an_existing_bepinex_and_other_mods()
    {
        var game = InstallGame();
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "core"));
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "plugins"));
        File.WriteAllText(Path.Combine(game, "BepInEx", "core", "BepInEx.dll"), "their bepinex");
        File.WriteAllText(Path.Combine(game, "winhttp.dll"), "their doorstop");
        File.WriteAllText(Path.Combine(game, "BepInEx", "plugins", "OtherMod.dll"), "other mod");
        var before = Files(game);
        var service = Service();

        var prepared = await service.PrepareAsync(new PreparationRequest(Game(), Path.Combine(_root, "exports")));

        Assert.Equal("their bepinex", File.ReadAllText(Path.Combine(game, "BepInEx", "core", "BepInEx.dll")));
        Assert.Equal("their doorstop", File.ReadAllText(Path.Combine(game, "winhttp.dll")));
        Assert.True(File.Exists(Path.Combine(game, "BepInEx", "plugins", "VRAIDetector.UnityDirector.dll")));
        await service.RemoveAsync(prepared);
        Assert.Equal(before, Files(game));
    }

    [Fact]
    public async Task Stops_without_changing_anything_when_another_mod_owns_a_file()
    {
        var game = InstallGame();
        Directory.CreateDirectory(Path.Combine(game, "BepInEx", "plugins"));
        File.WriteAllText(Path.Combine(game, "BepInEx", "plugins", "VRAIDetector.UnityDirector.dll"), "someone else's file");
        var before = Files(game);

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Service().PrepareAsync(new PreparationRequest(Game(), Path.Combine(_root, "exports"))));

        Assert.Contains("VRAIDetector.UnityDirector.dll", error.Message);
        Assert.Equal(before, Files(game));
        Assert.Equal("someone else's file", File.ReadAllText(Path.Combine(game, "BepInEx", "plugins", "VRAIDetector.UnityDirector.dll")));
    }

    [Fact]
    public async Task Refuses_il2cpp_games_and_games_that_are_not_installed()
    {
        var game = InstallGame(il2cpp: true);
        var il2cpp = await Assert.ThrowsAsync<InvalidDataException>(() => Service().PrepareAsync(new PreparationRequest(Game(), Path.Combine(_root, "exports"))));
        Assert.Contains("IL2CPP", il2cpp.Message);
        Assert.False(File.Exists(Path.Combine(game, "winhttp.dll")));
        var missing = await Assert.ThrowsAsync<InvalidDataException>(() => Service().PrepareAsync(new PreparationRequest(Game("629730"), Path.Combine(_root, "exports"))));
        Assert.Contains("isn't installed in Steam", missing.Message);
    }

    [Fact]
    public async Task Unverified_steam_games_need_developer_testing_mode()
    {
        InstallGame();
        var unverified = Game() with { Compatibility = CompatibilityStatus.Unverified };
        await Assert.ThrowsAsync<InvalidDataException>(() => Service().PrepareAsync(new PreparationRequest(unverified, Path.Combine(_root, "exports"))));
        var prepared = await Service().PrepareAsync(new PreparationRequest(unverified, Path.Combine(_root, "exports"), AllowUnverifiedForTesting: true));
        Assert.Equal("h3vr", prepared.GameId);
    }

    [Fact]
    public void Validates_steam_manifests()
    {
        Assert.Empty(ManifestValidator.Validate(Game()));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { SteamAppId = "abc" }));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { Engine = "unity-il2cpp" }));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { ExecutableSha256 = new string('a', 64) }));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { IntegrationPackages = [] }));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { ExecutablePath = "../evil.exe" }));
        Assert.NotEmpty(ManifestValidator.Validate(Game() with { Integration = GameIntegrationKind.BepInEx }));
    }
}
