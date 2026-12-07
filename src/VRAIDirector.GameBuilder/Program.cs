using VRAIDirector.GameBuilder;

const string Help = """
    VR AI Director Game Builder: builds open-source Unity VR games for Windows with VR AI Director built in.

    Usage:
      vraid-gamebuilder build <github link or owner/name> [options]
          --ref <branch|tag|commit>   Build a specific version (default: the repository's main branch)
          --title "<name>"            Title in the game library
          --id <game-id>              Library id (default: from the repository name)
          --work <folder>             Where downloads and builds go (default: ./vraid-builds)
          --unity <path>              Unity editor to use (default: the matching version from Unity Hub)
          --install-unity             Install the needed Unity version with Unity Hub if it is missing
          --project <folder>          Build an already downloaded project instead of cloning it
      vraid-gamebuilder package <Windows build folder> --title "<name>" --license <MIT|Apache-2.0|…|Own> [options]
          Packages a game you built yourself in Unity (for example with AutoDirector and its VR AI Director link).
          --id <game-id>              Library id (default: from the title)
          --source <github link>      Project the game is based on, shown as its website
          --exe <name>.exe            The game's program, if the folder has more than one
          --out <folder>              Where the package goes (default: ./vraid-builds/<id>/output)
      vraid-gamebuilder publish <output folder> [--repo owner/name]
          Uploads the ZIP as a GitHub release (needs the gh tool, signed in) and finishes manifest.json.
          Default repository: VR-AI-Director-hub/vr-ai-director-builds
      vraid-gamebuilder doctor
          Checks git, Git LFS, Unity Hub, installed Unity editors and gh.

    Examples:
      vraid-gamebuilder build https://github.com/oculus-samples/Unity-FirstHand --install-unity
      vraid-gamebuilder publish vraid-builds/firsthand/output
      vraid-gamebuilder package "D:\Builds\FirstHand" --title "First Hand" --license MIT --source https://github.com/oculus-samples/Unity-FirstHand

    Then in VR AI Director: Settings → Developer access → Import manifest, and choose output/manifest.json.
    """;

using var cancel = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cancel.Cancel(); Console.Error.WriteLine("Stopping …"); };
using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
http.DefaultRequestHeaders.UserAgent.ParseAdd("vraid-gamebuilder/" + (typeof(BuildException).Assembly.GetName().Version?.ToString(3) ?? "0"));
void Log(string message) => Console.WriteLine(message);

try
{
    if (args.Length == 0 || args[0] is "-h" or "--help" or "help") { Console.WriteLine(Help); return 0; }
    var options = ParseOptions(args.Skip(1).ToArray(), out var positional);
    switch (args[0])
    {
        case "build":
            if (positional.Count != 1) throw new BuildException("Give one GitHub link, e.g. vraid-gamebuilder build https://github.com/oculus-samples/Unity-FirstHand");
            var (build, output) = await new Builder(http, Log).BuildAsync(new BuildOptions
            {
                Repository = positional[0], Ref = options.GetValueOrDefault("ref") ?? "", Title = options.GetValueOrDefault("title"),
                GameId = options.GetValueOrDefault("id"), WorkFolder = options.GetValueOrDefault("work", "vraid-builds")!,
                UnityPath = options.GetValueOrDefault("unity"), InstallUnity = options.ContainsKey("install-unity"), LocalProject = options.GetValueOrDefault("project"),
            }, cancel.Token);
            Log("");
            Log("Next:");
            Log($"  • Share it with everyone: vraid-gamebuilder publish \"{output}\"");
            Log("    then in VR AI Director → Settings → Developer access → Import manifest.");
            Log($"  • Or test it on this PC first: unzip {build.Archive} and run it from VR AI Director.");
            return 0;
        case "package":
            if (positional.Count != 1) throw new BuildException("Give the folder of your Windows build, e.g. vraid-gamebuilder package \"D:\\Builds\\FirstHand\" --title \"First Hand\" --license MIT");
            var (packaged, packageOutput) = LocalPackager.Package(new LocalPackageOptions
            {
                PlayerFolder = positional[0],
                Title = options.GetValueOrDefault("title") ?? throw new BuildException("Give the library title with --title \"<name>\"."),
                License = options.GetValueOrDefault("license") ?? throw new BuildException("Give the game's licence with --license (for example MIT, or Own if you own all of it)."),
                GameId = options.GetValueOrDefault("id"), Source = options.GetValueOrDefault("source"),
                Executable = options.GetValueOrDefault("exe"), OutputFolder = options.GetValueOrDefault("out"),
            }, Log);
            Log("");
            Log("Next:");
            Log($"  • Share it: vraid-gamebuilder publish \"{packageOutput}\"");
            Log("    then in VR AI Director → Settings → Developer access → Import manifest.");
            return 0;
        case "publish":
            if (positional.Count != 1) throw new BuildException("Give the build's output folder, e.g. vraid-gamebuilder publish vraid-builds/firsthand/output");
            var manifest = await new Publisher(Log).PublishAsync(Path.GetFullPath(positional[0]), options.GetValueOrDefault("repo", Publisher.DefaultRepository)!, cancel.Token);
            Log($"Library entry: {manifest}");
            Log("In VR AI Director: Settings → Developer access → Import manifest, and choose that file.");
            return 0;
        case "doctor":
            return await Doctor();
        default:
            throw new BuildException($"Unknown command \"{args[0]}\". Run vraid-gamebuilder --help.");
    }
}
catch (BuildException ex) { Console.Error.WriteLine("✗ " + ex.Message); return 1; }
catch (OperationCanceledException) { Console.Error.WriteLine("Stopped."); return 130; }
catch (HttpRequestException ex) { Console.Error.WriteLine("✗ Network error: " + ex.Message); return 1; }
catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException)
{ Console.Error.WriteLine("✗ " + ex.Message); return 1; }

static Dictionary<string, string?> ParseOptions(string[] args, out List<string> positional)
{
    var options = new Dictionary<string, string?>(StringComparer.Ordinal);
    positional = [];
    string[] flags = ["install-unity"];
    string[] valued = ["ref", "title", "id", "work", "unity", "project", "repo", "license", "source", "exe", "out"];
    for (var i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal)) { positional.Add(args[i]); continue; }
        var name = args[i][2..];
        if (flags.Contains(name)) options[name] = "true";
        else if (valued.Contains(name))
        {
            if (i + 1 >= args.Length) throw new BuildException($"--{name} needs a value.");
            options[name] = args[++i];
        }
        else throw new BuildException($"Unknown option --{name}. Run vraid-gamebuilder --help.");
    }
    return options;
}

async Task<int> Doctor()
{
    var ok = true;
    async Task Check(string label, string file, string[] arguments, bool required)
    {
        try { var output = await ProcessRunner.CaptureAsync(file, arguments, cancel.Token); Log($"✓ {label}: {output.Split('\n')[0]}"); }
        catch (BuildException) { Log($"{(required ? "✗" : "·")} {label}: not found{(required ? "" : " (only needed for publish)")}"); ok &= !required; }
    }
    await Check("git", "git", ["--version"], true);
    await Check("Git LFS", "git", ["lfs", "version"], true);
    await Check("GitHub CLI (gh)", "gh", ["--version"], false);
    var hub = UnityLocator.HubExecutable();
    Log(hub is null ? "✗ Unity Hub: not found. Install it from unity.com/download and sign in." : $"✓ Unity Hub: {hub}");
    ok &= hub is not null;
    var editors = UnityLocator.InstalledVersions();
    Log(editors.Count == 0 ? "· Unity editors: none yet (use --install-unity)" : $"✓ Unity editors: {string.Join(", ", editors)}");
    return ok ? 0 : 1;
}
