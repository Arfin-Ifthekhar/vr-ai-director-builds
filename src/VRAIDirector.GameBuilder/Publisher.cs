using VRAIDetector.Core;

namespace VRAIDirector.GameBuilder;

/// <summary>Uploads a finished build as a GitHub release and writes the library entry with its download link.</summary>
public sealed class Publisher(Action<string> log)
{
    public const string DefaultRepository = "VR-AI-Director-hub/vr-ai-director-builds";

    public async Task<string> PublishAsync(string outputFolder, string repository, CancellationToken ct)
    {
        var buildPath = Path.Combine(outputFolder, "build.json");
        if (!File.Exists(buildPath)) throw new BuildException($"No finished build in {outputFolder}. Run the build command first.");
        var build = Packager.ReadJson<BuildRecord>(buildPath);
        var archive = Path.Combine(outputFolder, build.Archive);
        if (!File.Exists(archive) || Packager.Sha256(archive) != build.ArchiveSha256)
            throw new BuildException("The build ZIP is missing or changed since it was built. Build again.");
        if (build.ArchiveSize > Packager.GitHubReleaseLimit) throw new BuildException("The build is larger than GitHub's 2 GiB release limit.");
        // The download URL is built from this, so a pasted github.com link becomes owner/name first.
        repository = GameSource.ParseRepository(repository).Repository;
        // Builds are public: only an allowed open-source licence, or the developer's own game.
        if (!GameSource.AllowedLicenses.Contains(build.License) && !build.License.Equals("Own", StringComparison.OrdinalIgnoreCase))
            throw new BuildException($"This build's licence is \"{build.License}\". Only open-source licences that allow public builds (or Own) can be published.");

        await ProcessRunner.CaptureAsync("gh", ["auth", "status"], ct);
        // The tag names the archive's own fingerprint, so a release is never replaced: a catalog entry pointing at it
        // always gets the exact file its SHA-256 promises.
        var tag = $"{build.GameId}-{build.ArchiveSha256[..12]}";
        var url = $"https://github.com/{repository}/releases/download/{tag}/{build.Archive}";
        var exists = await ProcessRunner.RunAsync("gh", ["release", "view", tag, "--repo", repository], null, null, ct) == 0;
        if (exists) { log($"Release {tag} already holds this exact build; not uploading it again."); WriteManifest(); return Path.Combine(outputFolder, "manifest.json"); }
        log($"Uploading {build.Archive} to github.com/{repository} as release {tag} …");
        var code = await ProcessRunner.RunAsync("gh", ["release", "create", tag, archive, "--repo", repository, "--title", $"{build.Title} ({tag})",
            "--notes", build.LocalBuild
                ? $"Windows build of {build.Title} with its AI camera director linked to VR AI Director ({build.License}). Install it through the VR AI Director app."
                : $"Windows build of https://github.com/{build.Repository} at {build.Commit} with VR AI Director built in. Install it through the VR AI Director app."],
            null, line => log("  gh: " + line), ct);
        if (code != 0) throw new BuildException("Uploading to GitHub failed. Sign in with \"gh auth login\" to an account that can write to " + repository + ".");

        WriteManifest();
        log($"Published: {url}");
        return Path.Combine(outputFolder, "manifest.json");

        void WriteManifest()
        {
            var manifest = Packager.Manifest(build, url);
            var errors = ManifestValidator.Validate(manifest);
            if (errors.Count > 0) throw new BuildException("The library entry is not valid: " + string.Join(" ", errors));
            Packager.WriteJson(Path.Combine(outputFolder, "manifest.json"), manifest);
        }
    }
}
