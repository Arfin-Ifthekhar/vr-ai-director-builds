using VRAIDetector.Core;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class ManifestSecurityTests
{
    private static readonly string Hash = new('a', 64);

    [Theory]
    [InlineData("../game.exe")]
    [InlineData("assets/../game.exe")]
    [InlineData("C:\\game.exe")]
    [InlineData("/root/game.exe")]
    [InlineData("CON.exe")]
    [InlineData("foo//game.exe")]
    [InlineData("foo/game.exe ")]
    public void Manifest_rejects_paths_that_escape_or_break_windows(string path)
    {
        Assert.False(ManifestValidator.IsSafeRelativePath(path));
        Assert.NotEmpty(ManifestValidator.Validate(ValidGame() with { ExecutablePath = path }));
    }

    [Theory]
    [InlineData("http://example.com/archive.zip")]
    [InlineData("https://localhost/archive.zip")]
    [InlineData("https://127.0.0.1/archive.zip")]
    [InlineData("https://10.1.2.3/archive.zip")]
    [InlineData("https://user:pass@example.com/archive.zip")]
    [InlineData("https://example.com/archive.zip#fragment")]
    public void Manifest_rejects_nonpublic_or_credentialed_download_urls(string url)
    {
        Assert.False(ManifestValidator.IsPublicHttpsUrl(url));
        Assert.NotEmpty(ManifestValidator.Validate(ValidGame() with { GameArchive = new PackageAsset { Url = url, Sha256 = Hash } }));
    }

    [Fact]
    public void Supported_status_requires_verified_integration_and_adapter()
    {
        Assert.Contains(ManifestValidator.Validate(ValidGame() with { AdapterId = "", IntegrationPackages = [] }),
            x => x.Contains("adapter", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(ManifestValidator.Validate(ValidGame() with { IntegrationPackages = [] }),
            x => x.Contains("integration", StringComparison.OrdinalIgnoreCase));
    }

    internal static GameManifest ValidGame() => new()
    {
        Id = "test-game", Title = "Test Game", Version = "1.0", Description = "Test fixture",
        ExecutablePath = "Game.exe", ExecutableSha256 = Hash, AdapterId = "test-adapter",
        GameArchive = new PackageAsset { Url = "https://downloads.example.com/game.zip", Sha256 = Hash },
        IntegrationPackages = [new PackageAsset { Url = "https://downloads.example.com/integration.zip", Sha256 = Hash, Destination = "plugins" }],
        Compatibility = CompatibilityStatus.Supported
    };
}
