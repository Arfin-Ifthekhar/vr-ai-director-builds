using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace VRAIDetector.Tests.Simulation;

/// <summary>Builds fake_openxr_runtime.c into a real native library with the system C compiler and installs it in a
/// folder with an OpenXR manifest, like a headset app installs its runtime. Each install is its own copy, so tests can
/// run side by side with different answers.</summary>
internal sealed class FakeOpenXrRuntime : IDisposable
{
    private static readonly Lazy<string?> Built = new(Build);
    public string Folder { get; }
    public string Manifest => Path.Combine(Folder, "fake_openxr.json");

    /// <summary>Why the fake runtime can't be built here, or null when it can.</summary>
    public static string? Unavailable => OperatingSystem.IsWindows() ? "The fake runtime is built with clang on macOS or Linux." : Built.Value is null ? "clang isn't installed." : null;

    public FakeOpenXrRuntime(string mode, string libraryPathInManifest = "runtime/libfake_openxr")
    {
        Folder = Path.Combine(Path.GetTempPath(), "vraid-fake-xr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(Folder, "runtime"));
        var library = Path.Combine(Folder, "runtime", "libfake_openxr" + Extension);
        File.Copy(Built.Value!, library);
        File.WriteAllText(Path.Combine(Folder, "runtime", "mode.txt"), mode);
        File.WriteAllText(Manifest, $$$"""{"file_format_version":"1.0.0","runtime":{"name":"Fake runtime","library_path":"{{{libraryPathInManifest}}}{{{Extension}}}"}}""");
    }

    public string RuntimeFolder => Path.Combine(Folder, "runtime");
    public string[] RuntimeCalls => File.Exists(Path.Combine(RuntimeFolder, "calls.log")) ? File.ReadAllLines(Path.Combine(RuntimeFolder, "calls.log")) : [];
    public void SetMode(string mode) => File.WriteAllText(Path.Combine(RuntimeFolder, "mode.txt"), mode);

    private static string Extension => OperatingSystem.IsMacOS() ? ".dylib" : ".so";

    private static string Source([CallerFilePath] string path = "") => Path.Combine(Path.GetDirectoryName(path)!, "fake_openxr_runtime.c");

    private static string? Build()
    {
        if (OperatingSystem.IsWindows()) return null;
        var output = Path.Combine(Path.GetTempPath(), $"vraid-fake-openxr-{Environment.ProcessId}{Extension}");
        try
        {
            var start = new ProcessStartInfo("clang") { RedirectStandardError = true, RedirectStandardOutput = true };
            foreach (var argument in new[] { "-shared", "-fPIC", "-O1", "-Wall", "-Werror", "-o", output, Source() }) start.ArgumentList.Add(argument);
            using var clang = Process.Start(start)!;
            var errors = clang.StandardError.ReadToEnd();
            clang.WaitForExit();
            if (clang.ExitCode != 0) throw new InvalidOperationException("The fake OpenXR runtime didn't compile: " + errors);
            return output;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }

    public void Dispose()
    {
        try { Directory.Delete(Folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
