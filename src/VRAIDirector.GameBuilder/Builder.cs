using VRAIDetector.Core;

namespace VRAIDirector.GameBuilder;

public sealed record BuildOptions
{
    public required string Repository { get; init; }
    public string Ref { get; init; } = "";
    public string? Title { get; init; }
    public string? GameId { get; init; }
    public required string WorkFolder { get; init; }
    public string? UnityPath { get; init; }
    public bool InstallUnity { get; init; }
    /// <summary>Build an already downloaded project folder instead of cloning (offline or testing).</summary>
    public string? LocalProject { get; init; }
}

/// <summary>Runs the whole local pipeline: check, download, add VR AI Director, build with Unity, package.</summary>
public sealed class Builder(HttpClient http, Action<string> log)
{
    public async Task<(BuildRecord Build, string OutputFolder)> BuildAsync(BuildOptions options, CancellationToken ct)
    {
        var (repository, urlRef) = GameSource.ParseRepository(options.Repository);
        var reference = options.Ref.Length > 0 ? options.Ref : urlRef;
        if (reference.Length > 0 && !GameSource.RefPattern().IsMatch(reference)) throw new BuildException("That branch or tag name is not valid.");
        var (gameId, title) = GameSource.DeriveGame(repository, options.Title, options.GameId);

        log($"Checking {repository} …");
        SourceInfo source;
        if (options.LocalProject is { } local)
        {
            var unity = GameSource.ParseProjectVersion(await File.ReadAllTextAsync(Path.Combine(local, "ProjectSettings", "ProjectVersion.txt"), ct));
            source = new SourceInfo(repository, new string('0', 40), "local", unity, false, "local");
            log("Using the local project folder; licence and commit are not checked.");
        }
        else
        {
            source = await GameSource.InspectAsync(http, repository, reference, ct);
            log($"  licence {source.License} · commit {source.Commit[..7]} · Unity {source.Unity.Version}{(source.UsesLfs ? " · large files (Git LFS)" : "")}");
        }

        var unityPath = options.UnityPath ?? UnityLocator.Find(source.Unity.Version);
        if (unityPath is null && options.InstallUnity)
        {
            await UnityLocator.InstallAsync(source.Unity, log, ct);
            unityPath = UnityLocator.Find(source.Unity.Version);
        }
        if (unityPath is null || !File.Exists(unityPath))
        {
            var installed = UnityLocator.InstalledVersions();
            throw new BuildException($"Unity {source.Unity.Version} is not installed" +
                (installed.Count > 0 ? $" (installed: {string.Join(", ", installed)})" : "") +
                ". Run again with --install-unity, or install it in Unity Hub → Installs, or pass --unity <path to Unity>.");
        }
        log($"  Unity editor: {unityPath}");

        var gameFolder = Path.Combine(Path.GetFullPath(options.WorkFolder), gameId);
        var project = options.LocalProject is { } localProject ? Path.GetFullPath(localProject) : Path.Combine(gameFolder, "source");
        if (options.LocalProject is null) await DownloadAsync(source, project, ct);

        log("Adding VR AI Director to the project …");
        Packager.InjectPackage(project);

        var player = Path.Combine(gameFolder, "player");
        if (Directory.Exists(player)) Directory.Delete(player, recursive: true);
        Directory.CreateDirectory(player);
        var logFile = Path.Combine(gameFolder, "unity-build.log");
        log($"Building with Unity {source.Unity.Version} for Windows (Mono). The first import of a large project can take an hour or more.");
        log($"  Full Unity log: {logFile}");
        var started = DateTimeOffset.UtcNow;
        using var heartbeat = new Timer(_ => log($"  … still building ({(DateTimeOffset.UtcNow - started).TotalMinutes:0} min)"), null, TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(5));
        var code = await ProcessRunner.RunAsync(unityPath,
            ["-batchmode", "-quit", "-projectPath", project, "-buildTarget", "Win64", "-executeMethod", "VRAIDirector.Editor.Builder.Build",
             "-customBuildPath", Path.Combine(player, gameId + ".exe"), "-vraidGameId", gameId, "-logFile", logFile],
            project, line => { if (line.Contains("[VR AI Director build]", StringComparison.Ordinal)) log("  " + line.Trim()); }, ct);
        foreach (var line in ReadBuilderLines(logFile)) log("  " + line);
        if (code != 0)
            throw new BuildException($"The Unity build failed (exit {code}). The reason is near the end of {logFile} — search for \"error\" or \"VR AI Director build\".");

        var output = Path.Combine(gameFolder, "output");
        var build = Packager.Package(player, output, source, gameId, title, DateTimeOffset.UtcNow);
        Packager.WriteJson(Path.Combine(output, "build.json"), build);
        Packager.WriteJson(Path.Combine(output, "manifest.json"), Packager.Manifest(build, null));
        log($"Done: {Path.Combine(output, build.Archive)} ({build.ArchiveSize / 1024d / 1024:0} MiB)");
        return (build, output);
    }

    private async Task DownloadAsync(SourceInfo source, string project, CancellationToken ct)
    {
        void Git(string line) { if (line.Length > 0) log("  git: " + line); }
        if (source.UsesLfs && await ProcessRunner.RunAsync("git", ["lfs", "version"], null, null, ct) != 0)
            throw new BuildException("This game stores large files with Git LFS. Install Git LFS (git-lfs.com), run \"git lfs install\" once, then run this again.");
        if (!Directory.Exists(Path.Combine(project, ".git")))
        {
            log("Downloading the source …");
            Directory.CreateDirectory(Path.GetDirectoryName(project)!);
            if (await ProcessRunner.RunAsync("git", ["clone", "--no-checkout", "--filter=blob:none", $"https://github.com/{source.Repository}.git", project], null, Git, ct) != 0)
                throw new BuildException("Downloading the source with git failed. Check your internet connection and that git is installed.");
        }
        else
        {
            log("Updating the existing source download …");
            if (await ProcessRunner.RunAsync("git", ["-C", project, "fetch", "--filter=blob:none", "origin", source.Commit], null, Git, ct) != 0)
                throw new BuildException("Updating the source with git failed.");
        }
        // Check out the exact commit without LFS smudging, then fetch large files with progress in one go.
        var environment = new Dictionary<string, string> { ["GIT_LFS_SKIP_SMUDGE"] = "1" };
        if (await ProcessRunner.RunAsync("git", ["-C", project, "checkout", "--force", source.Commit], null, Git, ct, environment) != 0)
            throw new BuildException($"Could not check out commit {source.Commit[..7]}.");
        await ProcessRunner.RunAsync("git", ["-C", project, "clean", "-fdx", "-e", "Library/"], null, null, ct);
        // The root .gitattributes is only a first hint: LFS rules can sit in a subfolder's .gitattributes too. Ask the
        // checkout itself whether it tracks LFS files, so a game is never built from LFS pointer files.
        var lfsInstalled = await ProcessRunner.RunAsync("git", ["lfs", "version"], null, null, ct) == 0;
        var lfsFiles = new List<string>();
        if (lfsInstalled) await ProcessRunner.RunAsync("git", ["-C", project, "lfs", "ls-files", "--name-only"], null, line => { lock (lfsFiles) lfsFiles.Add(line); }, ct);
        if (source.UsesLfs || lfsFiles.Count > 0)
        {
            if (!lfsInstalled)
                throw new BuildException("This game stores large files with Git LFS. Install Git LFS (git-lfs.com), run \"git lfs install\" once, then run this again.");
            log("Downloading large files (Git LFS) …");
            if (await ProcessRunner.RunAsync("git", ["-C", project, "lfs", "pull"], null, Git, ct) != 0)
                throw new BuildException("Downloading the large files (Git LFS) failed.");
        }
    }

    private static IEnumerable<string> ReadBuilderLines(string logFile)
    {
        if (!File.Exists(logFile)) return [];
        try
        {
            return File.ReadLines(logFile).Where(l => l.Contains("[VR AI Director build]", StringComparison.Ordinal)).Select(l => l.Trim()).TakeLast(12).ToArray();
        }
        catch (IOException) { return []; }
    }
}
