using System.Text.RegularExpressions;

namespace VRAIDetector.Core;

public static partial class ManifestValidator
{
    public static IReadOnlyList<string> Validate(GameManifest game)
    {
        var errors = new List<string>();
        if (game is null) return ["Game entry must not be null."];
        if (game.SchemaVersion != 1) errors.Add("Unsupported manifest schema version.");
        if (!Identifier().IsMatch(game.Id ?? "")) errors.Add("Game ID must contain 1–80 lowercase letters, digits or hyphens.");
        if (string.IsNullOrWhiteSpace(game.Title) || game.Title.Length > 120) errors.Add("Game title must contain 1–120 characters.");
        if (string.IsNullOrWhiteSpace(game.Version) || !VersionSlug().IsMatch(game.Version) || game.Version.EndsWith('.') || WindowsDevice().IsMatch(game.Version)) errors.Add("A build version is required (maximum 80 characters).");
        if ((game.Description?.Length ?? 0) > 4000) errors.Add("Description exceeds 4,000 characters.");
        if (game.Engine is not ("unity-mono" or "unity-il2cpp")) errors.Add("Select a supported Unity runtime type.");
        if (!Enum.IsDefined(game.Compatibility)) errors.Add("Unknown compatibility status.");
        var steam = game.Integration == GameIntegrationKind.Steam;
        if (steam)
        {
            // The player's Steam install is used: no hosted archive and no fixed fingerprint, since Steam updates the game.
            if (!SteamAppIdPattern().IsMatch(game.SteamAppId ?? "")) errors.Add("Steam games need their numeric Steam app ID.");
            if (game.Engine != "unity-mono") errors.Add("Steam games must be Unity Mono builds.");
            if (!string.IsNullOrEmpty(game.ExecutablePath) && (!IsSafeRelativePath(game.ExecutablePath) || !game.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)))
                errors.Add("Executable must be a relative .exe path within the game, or empty to find it automatically.");
            if (!string.IsNullOrEmpty(game.ExecutableSha256) || game.GameArchive is not { Url: "", Sha256: "", Destination: "" })
                errors.Add("Steam games are not hosted: leave the archive and executable fingerprint empty.");
            if (game.IntegrationPackages is not { Length: > 0 }) errors.Add("Steam games need the director packages.");
        }
        else
        {
            if (!string.IsNullOrEmpty(game.SteamAppId)) errors.Add("Only Steam games have a Steam app ID.");
            if (!IsSafeRelativePath(game.ExecutablePath) || !game.ExecutablePath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) errors.Add("Executable must be a relative .exe path within the game.");
            if (!Sha256().IsMatch(game.ExecutableSha256 ?? "")) errors.Add("Executable SHA-256 must contain exactly 64 hexadecimal characters.");
            ValidatePackage(game.GameArchive, "Original game", false, errors);
        }
        if (!string.IsNullOrEmpty(game.CoverUrl) && !IsPublicHttpsUrl(game.CoverUrl)) errors.Add("Cover image must use a public HTTPS URL.");
        if (!string.IsNullOrEmpty(game.WebsiteUrl) && !IsPublicHttpsUrl(game.WebsiteUrl)) errors.Add("Website must use a public HTTPS URL.");
        if (game.IntegrationPackages is null || game.IntegrationPackages.Length > 8) errors.Add("At most eight integration packages are allowed.");
        else foreach (var package in game.IntegrationPackages) ValidatePackage(package, "Integration", true, errors);
        var builtIn = game.Integration == GameIntegrationKind.BuiltIn;
        if (!builtIn && !steam && game.Integration != GameIntegrationKind.BepInEx) errors.Add("Unknown integration type.");
        if (builtIn && game.IntegrationPackages is { Length: > 0 }) errors.Add("Games with VR AI Director built in do not use integration packages.");
        if (game.Compatibility == CompatibilityStatus.Supported)
        {
            if (!builtIn && game.Engine != "unity-mono") errors.Add("Games that use the plugin loader must be Unity Mono builds.");
            if (game.AdapterId == "generic" || !Identifier().IsMatch(game.AdapterId ?? "")) errors.Add("Supported games require a valid adapter ID.");
            if (!builtIn && game.IntegrationPackages is not { Length: > 0 }) errors.Add("Supported games require a verified integration package.");
        }
        if ((game.CompatibilityNotes?.Length ?? 0) > 2000) errors.Add("Compatibility notes exceed 2,000 characters.");
        return errors;
    }

    public static void ThrowIfInvalid(GameManifest game)
    {
        var errors = Validate(game);
        if (errors.Count > 0) throw new ArgumentException(string.Join(" ", errors));
    }

    public static bool IsSafeRelativePath(string? path, bool allowEmpty = false)
    {
        if (string.IsNullOrEmpty(path)) return allowEmpty;
        if (path.Length > 240 || path.Any(c => char.IsControl(c) || c is ':' or '*' or '?' or '"' or '<' or '>' or '|')) return false;
        var normalized = path.Replace('\\', '/');
        if (normalized.StartsWith('/') || Path.IsPathRooted(normalized)) return false;
        return normalized.Split('/').All(part => part.Length > 0 && part is not ("." or "..") && !part.EndsWith('.') && !part.EndsWith(' ') && !WindowsDevice().IsMatch(part));
    }

    public static bool IsPublicHttpsUrl(string? value)
    {
        if (value?.Length > 2048 || !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        var host = uri.Host.TrimEnd('.');
        if (uri.IsLoopback || host.Equals("localhost", StringComparison.OrdinalIgnoreCase) || (host.EndsWith(".local", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase))) return false;
        if (System.Net.IPAddress.TryParse(host.Trim('[', ']'), out var ip))
        {
            if (System.Net.IPAddress.IsLoopback(ip) || ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal) return false;
            if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6) return false;
            var b = ip.GetAddressBytes();
            if (b[0] is 0 or 10 or 127 || b[0] >= 224 || b[0] == 169 && b[1] == 254 || b[0] == 172 && b[1] >= 16 && b[1] <= 31 || b[0] == 192 && b[1] == 168 || b[0] == 100 && b[1] >= 64 && b[1] <= 127) return false;
        }
        return uri.Host.Contains('.') && uri.Port == 443;
    }

    private static void ValidatePackage(PackageAsset? package, string name, bool integration, List<string> errors)
    {
        if (package is null) { errors.Add($"{name} package is required."); return; }
        if (!IsPublicHttpsUrl(package.Url)) errors.Add($"{name} package needs a public HTTPS download URL.");
        if (!Sha256().IsMatch(package.Sha256 ?? "")) errors.Add($"{name} package needs a 64-character SHA-256 checksum.");
        if (package.MaximumBytes <= 0 || package.MaximumBytes > 8L * 1024 * 1024 * 1024) errors.Add($"{name} package size limit must be between 1 byte and 8 GiB.");
        if (!IsSafeRelativePath(package.Destination, true)) errors.Add($"{name} destination must stay inside the game directory.");
        if (!integration && !string.IsNullOrEmpty(package.Destination)) errors.Add("Original archive destination must be the export root.");
    }

    [GeneratedRegex("^[A-Za-z0-9][A-Za-z0-9._-]{0,79}$", RegexOptions.CultureInvariant)] private static partial Regex VersionSlug();
    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,79}$", RegexOptions.CultureInvariant)] private static partial Regex Identifier();
    [GeneratedRegex("^[a-fA-F0-9]{64}$", RegexOptions.CultureInvariant)] private static partial Regex Sha256();
    [GeneratedRegex("^[1-9][0-9]{0,9}$", RegexOptions.CultureInvariant)] private static partial Regex SteamAppIdPattern();
    [GeneratedRegex("^(CON|PRN|AUX|NUL|COM[0-9]|LPT[0-9])(?:\\..*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex WindowsDevice();
}
