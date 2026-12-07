using System.IO.Compression;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDirector.GameBuilder;
using Xunit;

namespace VRAIDirector.GameBuilder.Tests;

public sealed class GameBuilderTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "vraid-gamebuilder-" + Guid.NewGuid().ToString("N"));
    public GameBuilderTests() => Directory.CreateDirectory(_root);
    public void Dispose() { try { Directory.Delete(_root, true); } catch (IOException) { } }

    [Theory]
    [InlineData("oculus-samples/Unity-FirstHand", "oculus-samples/Unity-FirstHand", "")]
    [InlineData("https://github.com/oculus-samples/Unity-NorthStar.git", "oculus-samples/Unity-NorthStar", "")]
    [InlineData("https://github.com/icosa-foundation/open-brush/tree/v2.32.0", "icosa-foundation/open-brush", "v2.32.0")]
    public void Parses_repository_links(string input, string repository, string reference)
        => Assert.Equal((repository, reference), GameSource.ParseRepository(input));

    [Theory]
    [InlineData("../etc")] [InlineData("owner/repo;rm -rf /")] [InlineData("https://evil.example/owner/repo")] [InlineData("")] [InlineData("a/b/c")]
    public void Rejects_unsafe_repository_input(string input) => Assert.Throws<BuildException>(() => GameSource.ParseRepository(input));

    [Fact]
    public void Derives_friendly_ids_and_titles()
    {
        Assert.Equal(("firsthand", "First Hand"), GameSource.DeriveGame("oculus-samples/Unity-FirstHand"));
        Assert.Equal(("northstar", "North Star"), GameSource.DeriveGame("oculus-samples/Unity-NorthStar"));
        Assert.Equal(("open-brush", "Open Brush"), GameSource.DeriveGame("icosa-foundation/open-brush"));
        Assert.Equal(("pirates", "Pirates!"), GameSource.DeriveGame("a/Unity-NorthStar", "Pirates!", "pirates"));
        Assert.Throws<BuildException>(() => GameSource.DeriveGame("a/b", "<script>"));
        Assert.Throws<BuildException>(() => GameSource.DeriveGame("a/b", null, "Bad ID"));
    }

    [Fact]
    public void Reads_unity_version_and_changeset()
    {
        var unity = GameSource.ParseProjectVersion("m_EditorVersion: 2022.3.22f1\nm_EditorVersionWithRevision: 2022.3.22f1 (887be4894c44)\n");
        Assert.Equal(new UnityVersion("2022.3.22f1", "887be4894c44"), unity);
        Assert.Equal("6000.3.13f1", GameSource.ParseProjectVersion("m_EditorVersion: 6000.3.13f1\n").Version);
        Assert.Throws<BuildException>(() => GameSource.ParseProjectVersion("not unity"));
    }

    [Fact]
    public void Finds_an_installed_editor_of_the_exact_version()
    {
        var hub = Path.Combine(_root, "Editors");
        var exe = UnityLocator.EditorExecutable(Path.Combine(hub, "2022.3.22f1"));
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "");
        Assert.Equal(exe, UnityLocator.Find("2022.3.22f1", [hub]));
        Assert.Null(UnityLocator.Find("6000.3.13f1", [hub]));
        Assert.Equal(["2022.3.22f1"], UnityLocator.InstalledVersions([hub]));
    }

    [Fact]
    public void Injects_the_director_package_into_a_unity_project()
    {
        var project = FakeProject("2022.3.22f1");
        var files = Packager.InjectPackage(project);
        var package = Path.Combine(project, "Packages", Packager.PackageName);
        Assert.Contains("package.json", files);
        Assert.True(File.Exists(Path.Combine(package, "Runtime", "DirectorRuntime.cs")));
        Assert.True(File.Exists(Path.Combine(package, "Editor", "VRAIDirectorBuilder.cs")));
        Assert.Contains("VRAIDirector.Editor.Builder", File.ReadAllText(Path.Combine(package, "Editor", "VRAIDirectorBuilder.cs")).Replace("namespace VRAIDirector.Editor", "VRAIDirector.Editor.Builder"));
        Assert.Throws<BuildException>(() => Packager.InjectPackage(Path.Combine(_root, "not-a-project")));
    }

    [Fact]
    public void Packages_the_player_without_do_not_ship_folders_and_writes_a_valid_manifest()
    {
        var player = Path.Combine(_root, "player");
        Directory.CreateDirectory(Path.Combine(player, "firsthand_Data"));
        Directory.CreateDirectory(Path.Combine(player, "firsthand_BurstDebugInformation_DoNotShip"));
        File.WriteAllText(Path.Combine(player, "firsthand.exe"), "exe");
        File.WriteAllText(Path.Combine(player, "firsthand_Data", "level0"), "data");
        File.WriteAllText(Path.Combine(player, "firsthand_BurstDebugInformation_DoNotShip", "debug.pdb"), "secret");
        var source = new SourceInfo("oculus-samples/Unity-FirstHand", new string('a', 40), "MIT", new("2022.3.22f1", null), false, "main");

        var build = Packager.Package(player, Path.Combine(_root, "out"), source, "firsthand", "First Hand", new DateTimeOffset(2026, 11, 18, 0, 0, 0, TimeSpan.Zero));

        using (var zip = ZipFile.OpenRead(Path.Combine(_root, "out", build.Archive)))
            Assert.Equal(["firsthand.exe", "firsthand_Data/level0"], zip.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToArray());
        Assert.Equal("2026.11.18-aaaaaaa", build.Version);
        Assert.Equal(Packager.Sha256(Path.Combine(player, "firsthand.exe")), build.ExecutableSha256);
        var manifest = Packager.Manifest(build, "https://github.com/VR-AI-Director-hub/vr-ai-director-builds/releases/download/firsthand-aaaaaaa/firsthand-win64.zip");
        Assert.Empty(ManifestValidator.Validate(manifest));
        Assert.Equal(GameIntegrationKind.BuiltIn, manifest.Integration);
        Assert.Equal(CompatibilityStatus.Unverified, manifest.Compatibility);
        Assert.NotEmpty(ManifestValidator.Validate(Packager.Manifest(build, null))); // not shareable until published
    }

    [Fact]
    public async Task Builds_end_to_end_with_a_unity_stand_in()
    {
        if (OperatingSystem.IsWindows()) return; // the stand-in is a shell script
        var project = FakeProject("2022.3.22f1");
        var unity = FakeUnity(exitCode: 0);
        var lines = new List<string>();

        var (build, output) = await new Builder(new HttpClient(), lines.Add).BuildAsync(new BuildOptions
        {
            Repository = "oculus-samples/Unity-FirstHand", WorkFolder = Path.Combine(_root, "work"), UnityPath = unity, LocalProject = project,
        }, CancellationToken.None);

        Assert.Equal("firsthand", build.GameId);
        Assert.True(File.Exists(Path.Combine(output, "firsthand-win64.zip")));
        var manifest = JsonSerializer.Deserialize<GameManifest>(File.ReadAllText(Path.Combine(output, "manifest.json")), VRAIDetector.Services.Serialization.Json)!;
        Assert.Equal(build.ArchiveSha256, manifest.GameArchive.Sha256);
        Assert.Contains(lines, l => l.Contains("[VR AI Director build] Build succeeded", StringComparison.Ordinal));
        // The stand-in only succeeds if it was called with the builder method and found the injected package.
        var args = File.ReadAllText(Path.Combine(_root, "unity-args.txt"));
        Assert.Contains("-executeMethod VRAIDirector.Editor.Builder.Build", args);
        Assert.Contains("-vraidGameId firsthand", args);
        Assert.Contains("-buildTarget Win64", args);
    }

    [Fact]
    public async Task Reports_a_failed_unity_build_with_the_log_location()
    {
        if (OperatingSystem.IsWindows()) return;
        var error = await Assert.ThrowsAsync<BuildException>(() => new Builder(new HttpClient(), _ => { }).BuildAsync(new BuildOptions
        {
            Repository = "oculus-samples/Unity-FirstHand", WorkFolder = Path.Combine(_root, "work"), UnityPath = FakeUnity(exitCode: 1), LocalProject = FakeProject("2022.3.22f1"),
        }, CancellationToken.None));
        Assert.Contains("unity-build.log", error.Message);
    }

    [Fact]
    public async Task Publishing_refuses_missing_or_changed_builds()
    {
        var publisher = new Publisher(_ => { });
        await Assert.ThrowsAsync<BuildException>(() => publisher.PublishAsync(Path.Combine(_root, "nothing"), Publisher.DefaultRepository, CancellationToken.None));
        var output = Path.Combine(_root, "out");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "game-win64.zip"), "zip");
        Packager.WriteJson(Path.Combine(output, "build.json"), new BuildRecord("game", "Game", "a/b", new string('a', 40), "MIT", "2022.3.22f1",
            "game-win64.zip", 3, new string('0', 64), "game.exe", new string('1', 64), "2026.11.18-aaaaaaa", DateTimeOffset.UtcNow));
        var changed = await Assert.ThrowsAsync<BuildException>(() => publisher.PublishAsync(output, Publisher.DefaultRepository, CancellationToken.None));
        Assert.Contains("changed", changed.Message);
    }

    /// <summary>A Windows Unity player as Unity writes it: a 64-bit exe, its _Data folder and the scripts.</summary>
    private string FakePlayer(string name, bool link = true, bool il2cpp = false, ushort machine = 0x8664)
    {
        var folder = Path.Combine(_root, "player-" + Guid.NewGuid().ToString("N")[..6]);
        var data = Path.Combine(folder, name + "_Data");
        Directory.CreateDirectory(Path.Combine(data, "Managed"));
        var exe = new byte[0x100];
        exe[0] = (byte)'M'; exe[1] = (byte)'Z';
        BitConverter.GetBytes(0x80).CopyTo(exe, 0x3C);
        "PE\0\0"u8.ToArray().CopyTo(exe, 0x80);
        BitConverter.GetBytes(machine).CopyTo(exe, 0x84);
        File.WriteAllBytes(Path.Combine(folder, name + ".exe"), exe);
        File.WriteAllText(Path.Combine(folder, "UnityCrashHandler64.exe"), "crash handler");
        File.WriteAllText(Path.Combine(data, "globalgamemanagers"), "\0\0\0\u00162022.3.37f1\0\0 rest of the file");
        var scripts = "Capstone.AutoDirector AutoDirectorController CameraRig " + (link ? "VRAIDirectorLink" : "");
        if (il2cpp)
        {
            File.WriteAllText(Path.Combine(folder, "GameAssembly.dll"), "native code");
            Directory.CreateDirectory(Path.Combine(data, "il2cpp_data", "Metadata"));
            File.WriteAllText(Path.Combine(data, "il2cpp_data", "Metadata", "global-metadata.dat"), scripts);
        }
        else File.WriteAllText(Path.Combine(data, "Managed", "Capstone.AutoDirector.dll"), scripts);
        return folder;
    }

    [Fact]
    public void Packages_a_developer_build_with_the_director_link()
    {
        var player = FakePlayer("FirstHand");
        var (build, output) = LocalPackager.Package(new LocalPackageOptions
        {
            PlayerFolder = player, Title = "First Hand", License = "MIT", Source = "https://github.com/oculus-samples/Unity-FirstHand",
            OutputFolder = Path.Combine(_root, "out"),
        }, _ => { });

        Assert.Equal("firsthand", build.GameId);
        Assert.Equal("FirstHand.exe", build.ExecutablePath);
        Assert.Equal("2022.3.37f1", build.UnityVersion);
        Assert.True(build.LocalBuild);
        Assert.StartsWith(build.Commit, build.ArchiveSha256);
        var manifest = JsonSerializer.Deserialize<GameManifest>(File.ReadAllText(Path.Combine(output, "manifest.json")), VRAIDetector.Services.Serialization.Json)!;
        Assert.Equal(GameIntegrationKind.BuiltIn, manifest.Integration);
        Assert.Equal("unity-mono", manifest.Engine);
        Assert.Equal("https://github.com/oculus-samples/Unity-FirstHand", manifest.WebsiteUrl);
        // Valid once published: the publish command fills in the download URL.
        Assert.Empty(ManifestValidator.Validate(Packager.Manifest(Packager.ReadJson<BuildRecord>(Path.Combine(output, "build.json")), "https://github.com/x/y/releases/download/t/firsthand-win64.zip")));
        using var zip = ZipFile.OpenRead(Path.Combine(output, build.Archive));
        Assert.Contains(zip.Entries, e => e.FullName == "FirstHand.exe");
    }

    [Fact]
    public void Packages_il2cpp_builds_and_builds_without_a_source_project()
    {
        var (build, output) = LocalPackager.Package(new LocalPackageOptions
        {
            PlayerFolder = FakePlayer("VGun", il2cpp: true), Title = "VGun", License = "Own", OutputFolder = Path.Combine(_root, "out"),
        }, _ => { });
        Assert.Equal("vgun", build.GameId);
        var manifest = Packager.Manifest(build, "https://github.com/x/y/releases/download/t/vgun-win64.zip");
        Assert.Equal("unity-il2cpp", manifest.Engine);
        Assert.Equal("", manifest.WebsiteUrl);
        Assert.Empty(ManifestValidator.Validate(manifest));
        Assert.True(File.Exists(Path.Combine(output, "manifest.json")));
    }

    [Fact]
    public void Refuses_builds_the_app_could_not_use()
    {
        BuildException Fails(LocalPackageOptions o) => Assert.Throws<BuildException>(() => LocalPackager.Package(o, _ => { }));
        LocalPackageOptions Options(string folder, string license = "MIT") => new() { PlayerFolder = folder, Title = "First Hand", License = license, OutputFolder = Path.Combine(_root, "out") };

        Assert.Contains("VRAIDirectorLink.cs", Fails(Options(FakePlayer("FirstHand", link: false))).Message);
        Assert.Contains("64-bit Windows", Fails(Options(FakePlayer("FirstHand", machine: 0x014c))).Message);
        Assert.Contains("Quest", Fails(Options(Path.Combine(_root, "FirstHand.apk"))).Message);
        Assert.Contains("--license", Fails(Options(FakePlayer("FirstHand"), "Proprietary")).Message);
        Assert.Contains("No Unity Windows build", Fails(Options(_root)).Message);
    }

    private string FakeProject(string version)
    {
        var project = Path.Combine(_root, "project-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(Path.Combine(project, "ProjectSettings"));
        File.WriteAllText(Path.Combine(project, "ProjectSettings", "ProjectVersion.txt"), $"m_EditorVersion: {version}\n");
        return project;
    }

    /// <summary>A shell script that behaves like Unity's batch build: checks the package, writes a player and a log.</summary>
    private string FakeUnity(int exitCode)
    {
        var script = Path.Combine(_root, "fake-unity.sh");
        File.WriteAllText(script, $$"""
            #!/bin/sh
            echo "$@" > "{{Path.Combine(_root, "unity-args.txt")}}"
            while [ $# -gt 0 ]; do
              case "$1" in
                -projectPath) project="$2"; shift ;;
                -customBuildPath) exe="$2"; shift ;;
                -logFile) log="$2"; shift ;;
              esac
              shift
            done
            [ -f "$project/Packages/com.vraidirector.director/package.json" ] || { echo "[VR AI Director build] FAILED: package missing" > "$log"; exit 3; }
            if [ {{exitCode}} -ne 0 ]; then echo "error CS0001: broken" > "$log"; exit {{exitCode}}; fi
            mkdir -p "$(dirname "$exe")/firsthand_Data"
            echo player > "$exe"; echo data > "$(dirname "$exe")/firsthand_Data/level0"
            echo "[VR AI Director build] Build succeeded: 1 MiB" > "$log"
            exit 0
            """);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }
}
