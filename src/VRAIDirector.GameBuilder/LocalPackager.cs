using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text;
using System.Text.RegularExpressions;

namespace VRAIDirector.GameBuilder;

public sealed record LocalPackageOptions
{
    public required string PlayerFolder { get; init; }
    public required string Title { get; init; }
    public required string License { get; init; }
    public string? GameId { get; init; }
    /// <summary>Optional GitHub project the game is based on (shown as its website and cover).</summary>
    public string? Source { get; init; }
    public string? Executable { get; init; }
    public string? OutputFolder { get; init; }
}

/// <summary>Packages a Windows build the developer made in their own Unity project (for example a game with the
/// AutoDirector cameras and the VR AI Director link) into the same output the build command writes.</summary>
public static partial class LocalPackager
{
    /// <summary>Type names that show the build can talk to the app: the AutoDirector link or the VR AI Director runtime.</summary>
    private static readonly string[] LinkMarkers = ["VRAIDirectorLink", "VRAIDirector.Runtime"];

    public static (BuildRecord Build, string Output) Package(LocalPackageOptions options, Action<string> log)
    {
        var folder = Path.GetFullPath(options.PlayerFolder);
        if (folder.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
            throw new BuildException("That is a Quest (Android) build. VR AI Director captures and streams Windows PC VR games: in Unity choose File → Build Settings → Windows, Architecture x86_64, build, and package that folder.");
        if (!Directory.Exists(folder)) throw new BuildException($"Folder not found: {folder}");
        if (!GameSource.AllowedLicenses.Contains(options.License) && !options.License.Equals("Own", StringComparison.OrdinalIgnoreCase))
            throw new BuildException("Give the game's licence with --license: an open-source licence such as MIT or Apache-2.0, or Own if you own all of it. Published builds are public.");
        var license = options.License.Equals("Own", StringComparison.OrdinalIgnoreCase) ? "Own" : options.License;

        var executable = FindPlayer(folder, options.Executable);
        var exePath = Path.Combine(folder, executable);
        if (!IsWindowsX64(exePath)) throw new BuildException($"{executable} is not a 64-bit Windows program. Build for Windows with Architecture x86_64.");
        var data = Path.Combine(folder, Path.GetFileNameWithoutExtension(executable) + "_Data");
        var il2cpp = File.Exists(Path.Combine(folder, "GameAssembly.dll"));
        var marker = FindDirectorLink(data, il2cpp);
        if (marker is null)
            throw new BuildException("This build does not contain the VR AI Director link, so the app could not control or capture its director. " +
                "Copy Runtime/Integration/VRAIDirectorLink.cs into the AutoDirector package of the project, build again, and package the new folder.");

        var unityVersion = UnityVersionOf(data);
        if (!il2cpp && HasStubbedPipeServer(Path.Combine(data, "Managed")) && !HasPipeFallback(Path.Combine(data, "Managed")))
            throw new BuildException($"This build was made with Unity {unityVersion}, whose .NET library can't create named pipes (its NamedPipeServerStream " +
                "only throws NotImplementedException), so the app could never connect to the game's AI director. Replace VRAIDirectorLink.cs in the project " +
                "with the current one from the Game Builder's AutoDirector-link folder: on these Unity versions it makes the pipe with Windows' own functions. " +
                "Then build again and package the new folder.");

        var repository = string.IsNullOrWhiteSpace(options.Source) ? "" : GameSource.ParseRepository(options.Source).Repository;
        var (gameId, title) = GameSource.DeriveGame(repository.Length > 0 ? repository : "local/" + options.Title, options.Title, options.GameId);
        var unity = unityVersion;
        var output = Path.GetFullPath(options.OutputFolder ?? Path.Combine("vraid-builds", gameId, "output"));
        // The package is zipped from the build folder, so it can't be written inside it (the ZIP would include itself).
        var folderWithSeparator = folder.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if ((output + Path.DirectorySeparatorChar).StartsWith(folderWithSeparator, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new BuildException($"The output folder {output} is inside the build folder. Choose an --out folder outside {folder}.");
        // A build with only the VR AI Director runtime (automatic builds) does nothing without its profile for this game.
        if (marker == "VRAIDirector.Runtime") RequireRuntimeProfile(data, gameId);
        log($"Packaging {title} ({executable}, {(il2cpp ? "IL2CPP" : "Mono")}, Unity {unity}) …");

        var placeholder = new SourceInfo(repository, new string('0', 40), license, new UnityVersion(unity, null), false, "");
        var builtAt = DateTimeOffset.UtcNow;
        var build = Packager.Package(folder, output, placeholder, gameId, title, builtAt, executable, il2cpp ? "unity-il2cpp" : "unity-mono");
        // A developer build has no source commit; the archive's fingerprint names this exact build instead.
        build = build with { Commit = build.ArchiveSha256[..40], Version = $"{builtAt.UtcDateTime:yyyy.MM.dd}-{build.ArchiveSha256[..7]}", LocalBuild = true };
        Packager.WriteJson(Path.Combine(output, "build.json"), build);
        Packager.WriteJson(Path.Combine(output, "manifest.json"), Packager.Manifest(build, null));
        log($"✓ {build.Archive}: {build.ArchiveSize / 1024d / 1024:0} MiB, SHA-256 {build.ArchiveSha256[..12]}…");
        return (build, output);
    }

    /// <summary>The Unity player executable: the .exe next to a matching &lt;name&gt;_Data folder.</summary>
    internal static string FindPlayer(string folder, string? executable)
    {
        var candidates = executable is { Length: > 0 }
            ? [Path.GetFileName(executable)]
            : Directory.EnumerateFiles(folder, "*.exe").Select(Path.GetFileName).OfType<string>()
                .Where(n => !n.StartsWith("UnityCrashHandler", StringComparison.OrdinalIgnoreCase)).ToArray();
        var players = candidates.Where(n => File.Exists(Path.Combine(folder, n)) &&
            Directory.Exists(Path.Combine(folder, Path.GetFileNameWithoutExtension(n) + "_Data"))).ToArray();
        return players.Length switch
        {
            1 => players[0],
            0 => throw new BuildException("No Unity Windows build found here: expected <Game>.exe next to a <Game>_Data folder."),
            _ => throw new BuildException("More than one game in this folder. Choose one with --exe <name>.exe."),
        };
    }

    internal static bool IsWindowsX64(string path)
    {
        using var file = File.OpenRead(path);
        using var reader = new BinaryReader(file);
        if (file.Length < 0x40 || reader.ReadUInt16() != 0x5A4D) return false; // "MZ"
        file.Position = 0x3C;
        var peOffset = reader.ReadInt32();
        if (peOffset <= 0 || peOffset > file.Length - 6) return false;
        file.Position = peOffset;
        return reader.ReadUInt32() == 0x00004550 && reader.ReadUInt16() == 0x8664; // "PE\0\0", AMD64
    }

    /// <summary>Mono builds keep the scripts as DLLs in Managed; IL2CPP keeps their type names in global-metadata.dat.</summary>
    internal static bool HasDirectorLink(string dataFolder, bool il2cpp) => FindDirectorLink(dataFolder, il2cpp) is not null;

    /// <summary>The VR AI Director runtime only starts when StreamingAssets/vraidirector-profile.json names this game's
    /// adapter; a build without it, or with another game's, is refused instead of being published as a game whose
    /// director never runs.</summary>
    internal static void RequireRuntimeProfile(string dataFolder, string gameId)
    {
        var profile = Path.Combine(dataFolder, "StreamingAssets", "vraidirector-profile.json");
        if (!File.Exists(profile))
            throw new BuildException("This build has the VR AI Director runtime but no StreamingAssets/vraidirector-profile.json, so its director would never start. Add the profile and build again.");
        string? adapter;
        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(profile));
            adapter = json.RootElement.TryGetProperty("AdapterId", out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
        }
        catch (System.Text.Json.JsonException) { throw new BuildException("StreamingAssets/vraidirector-profile.json isn't valid JSON."); }
        if (adapter != gameId)
            throw new BuildException($"StreamingAssets/vraidirector-profile.json is for \"{adapter}\", but this game's id is \"{gameId}\". Use --id {adapter}, or fix the profile and build again.");
    }

    /// <summary>Which VR AI Director marker the build contains: the AutoDirector link, the runtime, or none.</summary>
    internal static string? FindDirectorLink(string dataFolder, bool il2cpp)
    {
        var files = il2cpp
            ? [Path.Combine(dataFolder, "il2cpp_data", "Metadata", "global-metadata.dat")]
            : Directory.Exists(Path.Combine(dataFolder, "Managed")) ? Directory.GetFiles(Path.Combine(dataFolder, "Managed"), "*.dll") : [];
        var markers = LinkMarkers.Select(Encoding.UTF8.GetBytes).ToArray();
        foreach (var file in files.Where(File.Exists))
        {
            if (new FileInfo(file).Length > 512L * 1024 * 1024) continue;
            var bytes = File.ReadAllBytes(file);
            for (var i = 0; i < markers.Length; i++)
                if (bytes.AsSpan().IndexOf(markers[i]) >= 0) return LinkMarkers[i];
        }
        return null;
    }

    /// <summary>Unity 2020.3 and older ship a Mono System.Core whose NamedPipeServerStream constructor is a stub that throws
    /// NotImplementedException. A link that uses it never opens its pipe, and the app waits for it in vain (VGun, 2026-11-27).
    /// True when the build's System.Core has that stub: its seven-parameter constructor creates and throws a
    /// NotImplementedException.</summary>
    internal static bool HasStubbedPipeServer(string managedFolder)
    {
        var path = Path.Combine(managedFolder, "System.Core.dll");
        if (!File.Exists(path)) return false;
        try
        {
            using var stream = File.OpenRead(path);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return false;
            var md = pe.GetMetadataReader();
            foreach (var typeHandle in md.TypeDefinitions)
            {
                var type = md.GetTypeDefinition(typeHandle);
                if (md.GetString(type.Name) != "NamedPipeServerStream" || md.GetString(type.Namespace) != "System.IO.Pipes") continue;
                foreach (var methodHandle in type.GetMethods())
                {
                    var method = md.GetMethodDefinition(methodHandle);
                    if (md.GetString(method.Name) != ".ctor" || method.RelativeVirtualAddress == 0) continue;
                    var signature = md.GetBlobReader(method.Signature);
                    signature.ReadSignatureHeader();
                    if (signature.ReadCompressedInteger() != 7) continue;
                    var il = pe.GetMethodBody(method.RelativeVirtualAddress).GetILBytes();
                    if (il is not null && ThrowsNotImplemented(md, il)) return true;
                }
            }
        }
        catch (Exception ex) when (ex is BadImageFormatException or InvalidOperationException) { }
        return false;
    }

    /// <summary>Looks for "newobj NotImplementedException::.ctor; throw" in a method body.</summary>
    private static bool ThrowsNotImplemented(MetadataReader md, byte[] il)
    {
        for (var i = 0; i + 5 < il.Length; i++)
        {
            if (il[i] != 0x73 || il[i + 5] != 0x7A) continue; // newobj <token>; throw
            var token = BitConverter.ToInt32(il, i + 1);
            if ((token >> 24) != 0x0A) continue; // a MemberRef: the exception type lives in mscorlib
            var handle = MetadataTokens.MemberReferenceHandle(token & 0xFFFFFF);
            if (MetadataTokens.GetRowNumber(handle) > md.GetTableRowCount(TableIndex.MemberRef)) continue;
            var parent = md.GetMemberReference(handle).Parent;
            if (parent.Kind == HandleKind.TypeReference &&
                md.GetString(md.GetTypeReference((TypeReferenceHandle)parent).Name) == "NotImplementedException") return true;
        }
        return false;
    }

    /// <summary>The current link (or the patch for older builds) carries VRAIDirectorPipe, which makes the pipe itself.</summary>
    internal static bool HasPipeFallback(string managedFolder)
    {
        if (!Directory.Exists(managedFolder)) return false;
        var marker = Encoding.UTF8.GetBytes("VRAIDirectorPipe");
        return Directory.GetFiles(managedFolder, "*.dll").Any(file =>
            new FileInfo(file).Length <= 512L * 1024 * 1024 && File.ReadAllBytes(file).AsSpan().IndexOf(marker) >= 0);
    }

    /// <summary>Unity writes its version near the start of globalgamemanagers, e.g. "2022.3.22f1".</summary>
    internal static string UnityVersionOf(string dataFolder)
    {
        var file = Path.Combine(dataFolder, "globalgamemanagers");
        if (!File.Exists(file)) return "unknown";
        var buffer = new byte[4096];
        using (var stream = File.OpenRead(file)) buffer = buffer[..stream.Read(buffer)];
        var match = UnityVersionText().Match(Encoding.ASCII.GetString(buffer));
        return match.Success ? match.Value : "unknown";
    }

    [GeneratedRegex(@"\d{4}\.\d+\.\d+[abfp]\d+")] private static partial Regex UnityVersionText();
}
