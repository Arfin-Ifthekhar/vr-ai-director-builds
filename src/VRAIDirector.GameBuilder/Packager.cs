using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.Services;

namespace VRAIDirector.GameBuilder;

/// <param name="LocalBuild">True for a player built by the developer in their own Unity project (the package command);
/// Commit is then the start of the archive's SHA-256, which names this exact build.</param>
public sealed record BuildRecord(string GameId, string Title, string Repository, string Commit, string License, string UnityVersion,
    string Archive, long ArchiveSize, string ArchiveSha256, string ExecutablePath, string ExecutableSha256, string Version, DateTimeOffset BuiltAt,
    string Engine = "unity-mono", bool LocalBuild = false);

/// <summary>Adds the director package to a Unity project, then zips and fingerprints the finished player.</summary>
public static class Packager
{
    public const string PackageName = "com.vraidirector.director";
    public const long GitHubReleaseLimit = 2L * 1024 * 1024 * 1024 - 16 * 1024 * 1024;
    private static readonly string[] SkippedFolderSuffixes = ["_BurstDebugInformation_DoNotShip", "_BackUpThisFolder_ButDontShipItWithYourGame"];

    /// <summary>Writes the embedded VR AI Director Unity package into &lt;project&gt;/Packages and returns the files written.</summary>
    public static IReadOnlyList<string> InjectPackage(string projectPath)
    {
        if (!File.Exists(Path.Combine(projectPath, "ProjectSettings", "ProjectVersion.txt")))
            throw new BuildException("Not a Unity project folder (ProjectSettings/ProjectVersion.txt is missing).");
        var target = Path.Combine(projectPath, "Packages", PackageName);
        if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        var assembly = typeof(Packager).Assembly;
        var written = new List<string>();
        foreach (var name in assembly.GetManifestResourceNames().Where(n => n.StartsWith("unity-package/", StringComparison.Ordinal)))
        {
            var relative = name["unity-package/".Length..].Replace('\\', '/');
            if (relative.Split('/').Any(part => part is "" or "." or "..")) throw new BuildException("Invalid embedded package path.");
            var path = Path.Combine(target, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var source = assembly.GetManifestResourceStream(name)!;
            using var file = File.Create(path);
            source.CopyTo(file);
            written.Add(relative);
        }
        if (!written.Contains("package.json") || !written.Any(w => w.EndsWith("DirectorRuntime.cs", StringComparison.Ordinal)))
            throw new BuildException("The builder is missing its VR AI Director package files. Reinstall the Game Builder.");
        return written;
    }

    public static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    /// <summary>Zips the Windows player folder (without Unity's do-not-ship folders) and records checksums.</summary>
    public static BuildRecord Package(string playerFolder, string outputFolder, SourceInfo source, string gameId, string title, DateTimeOffset builtAt,
        string? executable = null, string engine = "unity-mono")
    {
        executable ??= gameId + ".exe";
        var exe = Path.Combine(playerFolder, executable);
        if (!File.Exists(exe)) throw new BuildException($"Unity did not produce {executable}. Check the build log.");
        Directory.CreateDirectory(outputFolder);
        var archive = Path.Combine(outputFolder, $"{gameId}-win64.zip");
        if (File.Exists(archive)) File.Delete(archive);
        using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
        {
            foreach (var file in Directory.EnumerateFiles(playerFolder, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(playerFolder, file).Replace(Path.DirectorySeparatorChar, '/');
                if (relative.Split('/').Any(part => SkippedFolderSuffixes.Any(part.EndsWith))) continue;
                if (new FileInfo(file).LinkTarget is not null) continue;
                zip.CreateEntryFromFile(file, relative, CompressionLevel.Optimal);
            }
        }
        var version = $"{builtAt.UtcDateTime:yyyy.MM.dd}-{source.Commit[..7]}";
        return new BuildRecord(gameId, title, source.Repository, source.Commit, source.License, source.Unity.Version,
            Path.GetFileName(archive), new FileInfo(archive).Length, Sha256(archive), executable, Sha256(exe), version, builtAt, engine);
    }

    /// <summary>The library entry for the build. Without a download URL it can only be installed from the local ZIP.</summary>
    public static GameManifest Manifest(BuildRecord build, string? downloadUrl)
    {
        var hasSource = build.Repository.Length > 0;
        return new()
        {
            Id = build.GameId, Title = build.Title, Version = build.Version, Engine = build.Engine, Integration = GameIntegrationKind.BuiltIn,
            Description = build.LocalBuild
                ? $"VR game with the AutoDirector multi-camera director, linked to VR AI Director{(hasSource ? $". Based on github.com/{build.Repository}" : "")}."
                : $"Open-source VR game built from github.com/{build.Repository} with VR AI Director built in.",
            CoverUrl = hasSource ? $"https://opengraph.githubassets.com/{build.Commit[..7]}/{build.Repository}" : "",
            WebsiteUrl = hasSource ? $"https://github.com/{build.Repository}" : "",
            GameArchive = new PackageAsset { Url = downloadUrl ?? "", Sha256 = build.ArchiveSha256, Destination = "", MaximumBytes = build.ArchiveSize },
            ExecutablePath = build.ExecutablePath, ExecutableSha256 = build.ExecutableSha256, AdapterId = build.GameId, IntegrationPackages = [],
            Compatibility = CompatibilityStatus.Unverified,
            CompatibilityNotes = build.LocalBuild
                ? $"Developer build {build.Commit[..7]} made with Unity {build.UnityVersion} ({build.License}). Test it with a headset, then mark it Supported."
                : $"Built from {build.Repository} at {build.Commit[..7]} with Unity {build.UnityVersion} ({build.License}). Test it with a headset, then mark it Supported.",
        };
    }

    public static void WriteJson<T>(string path, T value) => File.WriteAllText(path, JsonSerializer.Serialize(value, Serialization.Json));
    public static T ReadJson<T>(string path) => JsonSerializer.Deserialize<T>(File.ReadAllText(path), Serialization.Json) ?? throw new BuildException($"{Path.GetFileName(path)} is empty.");
}
