using System.Diagnostics;
using System.Text.Json;

namespace VRAIDirector.GameBuilder;

/// <summary>Runs external programs (git, Unity, Unity Hub, gh) with argument lists — never through a shell.</summary>
public static class ProcessRunner
{
    public static async Task<int> RunAsync(string file, IEnumerable<string> arguments, string? workingDirectory, Action<string>? onLine,
        CancellationToken ct, IDictionary<string, string>? environment = null)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        if (workingDirectory is not null) start.WorkingDirectory = workingDirectory;
        if (environment is not null) foreach (var (key, value) in environment) start.Environment[key] = value;
        using var process = new Process { StartInfo = start };
        try { process.Start(); }
        catch (System.ComponentModel.Win32Exception) { throw new BuildException($"Could not start {Path.GetFileName(file)}. Is it installed?"); }
        var output = Task.Run(async () => { string? line; while ((line = await process.StandardOutput.ReadLineAsync(ct)) is not null) onLine?.Invoke(line); }, ct);
        var error = Task.Run(async () => { string? line; while ((line = await process.StandardError.ReadLineAsync(ct)) is not null) onLine?.Invoke(line); }, ct);
        try { await process.WaitForExitAsync(ct); }
        catch (OperationCanceledException) { try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } throw; }
        // A child process that outlives the program (Unity's licensing client does) can keep the output pipes open, so
        // the readers never see their end. Once the program itself has exited, wait at most 5 seconds for its output.
        await Task.WhenAny(Task.WhenAll(output, error), Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None));
        return process.ExitCode;
    }

    public static async Task<string> CaptureAsync(string file, IEnumerable<string> arguments, CancellationToken ct)
    {
        var lines = new List<string>();
        // Output and error lines arrive on two threads at once; List<T> isn't safe for that.
        var code = await RunAsync(file, arguments, null, line => { lock (lines) lines.Add(line); }, ct);
        if (code != 0) throw new BuildException($"{Path.GetFileName(file)} failed: {string.Join(" ", lines.TakeLast(3))}");
        return string.Join("\n", lines);
    }
}

/// <summary>Finds an installed Unity editor of the exact version a project needs, and can install it with Unity Hub.</summary>
public static class UnityLocator
{
    public static IEnumerable<string> EditorRoots()
    {
        if (OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity", "Hub", "Editor");
        }
        else if (OperatingSystem.IsMacOS())
        {
            yield return "/Applications/Unity/Hub/Editor";
        }
        else
        {
            yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Unity", "Hub", "Editor");
        }
        // Unity Hub lets people choose another install folder; it records it here.
        var hubConfig = OperatingSystem.IsWindows()
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "UnityHub", "secondaryInstallPath.json")
            : OperatingSystem.IsMacOS()
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "UnityHub", "secondaryInstallPath.json")
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "UnityHub", "secondaryInstallPath.json");
        string? secondary = null;
        try { if (File.Exists(hubConfig)) secondary = JsonSerializer.Deserialize<string>(File.ReadAllText(hubConfig)); }
        catch (JsonException) { }
        if (!string.IsNullOrWhiteSpace(secondary)) yield return secondary;
    }

    public static string EditorExecutable(string versionFolder) =>
        OperatingSystem.IsWindows() ? Path.Combine(versionFolder, "Editor", "Unity.exe")
        : OperatingSystem.IsMacOS() ? Path.Combine(versionFolder, "Unity.app", "Contents", "MacOS", "Unity")
        : Path.Combine(versionFolder, "Editor", "Unity");

    public static string? Find(string version, IEnumerable<string>? roots = null)
    {
        foreach (var root in roots ?? EditorRoots())
        {
            var candidate = EditorExecutable(Path.Combine(root, version));
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }

    public static IReadOnlyList<string> InstalledVersions(IEnumerable<string>? roots = null) =>
        (roots ?? EditorRoots()).Where(Directory.Exists).SelectMany(Directory.EnumerateDirectories)
            .Where(d => File.Exists(EditorExecutable(d))).Select(Path.GetFileName).OfType<string>().Distinct().Order().ToArray();

    public static string? HubExecutable()
    {
        var path = OperatingSystem.IsWindows() ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Unity Hub", "Unity Hub.exe")
            : OperatingSystem.IsMacOS() ? "/Applications/Unity Hub.app/Contents/MacOS/Unity Hub" : null;
        return path is not null && File.Exists(path) ? path : null;
    }

    /// <summary>Installs the editor (plus Windows Mono build support when not on Windows) through Unity Hub's command line.</summary>
    public static async Task InstallAsync(UnityVersion unity, Action<string> log, CancellationToken ct)
    {
        var hub = HubExecutable() ?? throw new BuildException("Unity Hub is not installed. Install it from unity.com/download, sign in, then run this again.");
        if (unity.Changeset is null) throw new BuildException($"Install Unity {unity.Version} in Unity Hub (Installs → Install Editor → Archive), then run this again.");
        var arguments = new List<string> { "--", "--headless", "install", "--version", unity.Version, "--changeset", unity.Changeset };
        if (!OperatingSystem.IsWindows()) arguments.AddRange(["--module", "windows-mono"]);
        log($"Installing Unity {unity.Version} with Unity Hub. This downloads several gigabytes.");
        var code = await ProcessRunner.RunAsync(hub, arguments, null, line => log("  hub: " + line), ct);
        if (code != 0) throw new BuildException($"Unity Hub could not install Unity {unity.Version} (exit {code}). Install it from Unity Hub → Installs, then run this again.");
    }
}
