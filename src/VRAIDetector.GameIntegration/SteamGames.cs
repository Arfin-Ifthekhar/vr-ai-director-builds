using System.Diagnostics;
using System.Text.RegularExpressions;

namespace VRAIDetector.GameIntegration;

/// <summary>Finds games in the player's Steam libraries without asking Steam: Steam records each library in
/// steamapps/libraryfolders.vdf and each installed game in steamapps/appmanifest_&lt;appid&gt;.acf.</summary>
public sealed partial class SteamLibrary
{
    private readonly IReadOnlyList<string> _roots;

    public SteamLibrary() : this(DefaultRoots()) { }
    /// <summary>For tests: the Steam folders to search instead of the ones on this PC.</summary>
    public SteamLibrary(IReadOnlyList<string> steamRoots) => _roots = steamRoots;

    public static IReadOnlyList<string> DefaultRoots()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows())
        {
            try
            {
                if (Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) is string user) roots.Add(user);
                if (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) is string machine) roots.Add(machine);
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException) { }
            roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam"));
        }
        return roots.Where(r => r.Length > 0).Select(r => Path.GetFullPath(r.Replace('/', Path.DirectorySeparatorChar)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public IReadOnlyList<string> LibraryFolders()
    {
        var folders = new List<string>();
        foreach (var root in _roots.Where(Directory.Exists))
        {
            folders.Add(root);
            var file = Path.Combine(root, "steamapps", "libraryfolders.vdf");
            if (!File.Exists(file) || new FileInfo(file).Length > 1024 * 1024) continue;
            foreach (var (key, value) in VdfValues(File.ReadAllText(file)))
                if (key.Equals("path", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(value)) folders.Add(value);
        }
        return folders.Where(Directory.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>The install folder of a Steam app, or null when it is not installed on this PC.</summary>
    public string? FindGameDirectory(string appId)
    {
        if (!AppIdPattern().IsMatch(appId ?? "")) throw new ArgumentException("Steam app IDs are numbers.", nameof(appId));
        foreach (var library in LibraryFolders())
        {
            var manifest = Path.Combine(library, "steamapps", $"appmanifest_{appId}.acf");
            if (!File.Exists(manifest) || new FileInfo(manifest).Length > 1024 * 1024) continue;
            var installDir = VdfValues(File.ReadAllText(manifest)).FirstOrDefault(p => p.Key.Equals("installdir", StringComparison.OrdinalIgnoreCase)).Value;
            // installdir is a single folder name under steamapps/common; anything else is not trusted.
            if (string.IsNullOrWhiteSpace(installDir) || installDir is "." or ".." || installDir.IndexOfAny(['/', '\\', ':']) >= 0) continue;
            var folder = Path.Combine(library, "steamapps", "common", installDir);
            if (Directory.Exists(folder)) return Path.GetFullPath(folder);
        }
        return null;
    }

    public string? SteamExecutable() => _roots.Select(r => Path.Combine(r, "steam.exe")).FirstOrDefault(File.Exists);

    public static bool IsSteamRunning()
    {
        var processes = Process.GetProcessesByName("steam");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    /// <summary>Key/value pairs of Valve's KeyValues text format; nesting is irrelevant for the keys read here.</summary>
    internal static IEnumerable<(string Key, string Value)> VdfValues(string text)
    {
        foreach (Match match in VdfPair().Matches(text))
            yield return (Unescape(match.Groups[1].Value), Unescape(match.Groups[2].Value));
    }

    private static string Unescape(string value) => value.Replace("\\\\", "\\").Replace("\\\"", "\"");

    [GeneratedRegex("\"((?:[^\"\\\\]|\\\\.)*)\"[ \\t]+\"((?:[^\"\\\\]|\\\\.)*)\"")] private static partial Regex VdfPair();
    [GeneratedRegex("^[1-9][0-9]{0,9}$")] internal static partial Regex AppIdPattern();
}

/// <summary>Recognizes a Unity player in a game folder and whether it runs on Mono (plugins can load) or IL2CPP.</summary>
public static class UnityGameFolder
{
    /// <summary>Returns the player's executable file name, relative to <paramref name="folder"/>.</summary>
    public static string FindMonoExecutable(string folder, string? executableHint, string title)
    {
        var candidates = !string.IsNullOrEmpty(executableHint)
            ? [executableHint]
            : Directory.EnumerateFiles(folder, "*.exe", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).OfType<string>()
                .Where(n => !n.StartsWith("UnityCrashHandler", StringComparison.OrdinalIgnoreCase)).Order(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var exe in candidates)
        {
            var data = Path.Combine(folder, Path.GetFileNameWithoutExtension(exe) + "_Data");
            if (!File.Exists(Path.Combine(folder, exe)) || !Directory.Exists(data)) continue;
            if (File.Exists(Path.Combine(folder, "GameAssembly.dll")) || Directory.Exists(Path.Combine(data, "il2cpp_data")))
                throw new InvalidDataException($"This version of {title} is built with IL2CPP, so the director plugin can't load in it.");
            var managed = Path.Combine(data, "Managed");
            if (File.Exists(Path.Combine(managed, "UnityEngine.CoreModule.dll")) || File.Exists(Path.Combine(managed, "UnityEngine.dll")))
                return exe;
        }
        throw new InvalidDataException($"Couldn't find the Unity game in {folder}. Check that {title} finished installing in Steam.");
    }
}
