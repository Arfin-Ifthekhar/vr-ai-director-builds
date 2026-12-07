using System.Net;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class RobustnessTests
{
    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(reply(request)); }
    private static HttpResponseMessage Json(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "application/json") };
    private static async Task<LocalSettingsStore> Settings(LocalSettingsTests.TempDirectory temp)
    {
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        return settings;
    }

    [Fact]
    public async Task OnlineCatalogRejectsNullGameAsInvalidData()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        using var client = new HttpClient(new Handler(_ => Json("{\"games\":[null]}")));
        var service = new CatalogService(settings, client, temp.Path);
        await Assert.ThrowsAsync<InvalidDataException>(() => service.GetCatalogAsync());
    }

    [Fact]
    public async Task OfflineCacheWithNullGamesIsDiscarded()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "catalog-cache.json"),
            "{\"catalogUrl\":\"https://catalog.example.com\",\"snapshot\":{\"games\":null,\"fetchedAt\":\"2026-01-01T00:00:00Z\",\"isCached\":false}}");
        using var client = new HttpClient(new Handler(_ => throw new HttpRequestException("offline")));
        var service = new CatalogService(settings, client, temp.Path);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetCatalogAsync());
    }

    [Fact]
    public async Task OfflineCacheRejectsDuplicateSupportedIds()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        var game = ManifestSecurityTests.ValidGame();
        var cache = new { catalogUrl = "https://catalog.example.com", snapshot = new CatalogSnapshot([game, game], DateTimeOffset.UtcNow, false) };
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "catalog-cache.json"), JsonSerializer.Serialize(cache, Serialization.Json));
        using var client = new HttpClient(new Handler(_ => throw new HttpRequestException("offline")));
        var service = new CatalogService(settings, client, temp.Path);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetCatalogAsync());
    }

    [Fact]
    public async Task OfflineCacheRejectsNullEntryAndFutureFreshness()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        using var client = new HttpClient(new Handler(_ => throw new HttpRequestException("offline")));
        var service = new CatalogService(settings, client, temp.Path);
        var cachePath = Path.Combine(temp.Path, "catalog-cache.json");
        await File.WriteAllTextAsync(cachePath, "{\"catalogUrl\":\"https://catalog.example.com\",\"snapshot\":{\"games\":[null],\"fetchedAt\":\"2026-01-01T00:00:00Z\",\"isCached\":false}}");
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetCatalogAsync());
        var future = new { catalogUrl = "https://catalog.example.com", snapshot = new CatalogSnapshot([ManifestSecurityTests.ValidGame()], DateTimeOffset.UtcNow.AddYears(1), false) };
        await File.WriteAllTextAsync(cachePath, JsonSerializer.Serialize(future, Serialization.Json));
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetCatalogAsync());
    }

    [Fact]
    public async Task SessionsFileRejectsNullEntryBeforeUpdate()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "sessions.json"), "[null]");
        var settings = new LocalSettingsStore(temp.Path);
        var session = new SessionRecord("id", "Game", DateTimeOffset.UtcNow, null, "Ready", null, null);
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.SaveSessionAsync(session));
    }

    [Fact]
    public async Task LoadedPreferencesAreRevalidated()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        var bad = LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = "https://localhost/catalog", BitrateKbps = 10 };
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "preferences.json"), JsonSerializer.Serialize(bad, Serialization.Json));
        await Assert.ThrowsAsync<InvalidDataException>(() => settings.LoadAsync());
    }

    [Fact]
    public async Task CatalogServiceUsesSavedEndpointChangesOnNextFetch()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = await Settings(temp);
        var seen = new List<string>();
        using var client = new HttpClient(new Handler(request => { seen.Add(request.RequestUri!.Host); return Json("{\"games\":[]}"); }));
        var service = new CatalogService(settings, client, temp.Path);
        await service.GetCatalogAsync();
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = "https://new.example.com" });
        await service.GetCatalogAsync();
        Assert.Equal(["catalog.example.com", "new.example.com"], seen);
    }
}
