using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class CatalogHttpTests
{
    [Fact]
    public async Task Catalog_login_add_and_logout_use_distinct_routes_and_bearer_session()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var game = ManifestSecurityTests.ValidGame();
        var requests = new List<string>();
        var bearerSeen = 0;
        using var client = new HttpClient(new Handler(async request =>
        {
            requests.Add($"{request.Method} {request.RequestUri!.AbsolutePath}");
            switch (request.RequestUri.AbsolutePath)
            {
                case "/v1/catalog":
                    return Json(new { games = new[] { game } });
                case "/v1/creator/login":
                    var login = await request.Content!.ReadAsStringAsync();
                    Assert.Contains("creator", login);
                    return Json(new { token = "server-token", expiresAt = DateTimeOffset.UtcNow.AddMinutes(5) });
                case "/v1/creator/games":
                    Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                    Assert.Equal("server-token", request.Headers.Authorization?.Parameter);
                    bearerSeen++;
                    var body = await request.Content!.ReadAsStringAsync();
                    Assert.Contains("test-game", body);
                    return new HttpResponseMessage(HttpStatusCode.Created);
                case "/v1/creator/logout":
                    Assert.Equal("server-token", request.Headers.Authorization?.Parameter);
                    bearerSeen++;
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
                default: throw new InvalidOperationException("Unexpected route " + request.RequestUri);
            }
        }));
        var service = new CatalogService(settings, client, temp.Path);
        var snapshot = await service.GetCatalogAsync();
        Assert.Single(snapshot.Games);
        Assert.False(snapshot.IsCached);
        var session = await service.LoginAsync("creator", "password");
        await service.AddGameAsync(game, session);
        await service.LogoutAsync(session);
        Assert.Equal(2, bearerSeen);
        Assert.Equal(new[] { "GET /v1/catalog", "POST /v1/creator/login", "POST /v1/creator/games", "POST /v1/creator/logout" }, requests);
    }

    [Fact]
    public async Task Changing_catalog_after_login_blocks_add_and_logs_out_at_original_endpoint()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var requests = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            requests.Add($"{request.Method} {request.RequestUri!.Host}{request.RequestUri.AbsolutePath}");
            Assert.Equal("catalog.example.com", request.RequestUri.Host);
            return Task.FromResult(request.RequestUri.AbsolutePath switch
            {
                "/v1/creator/login" => Json(new
                {
                    token = "original-token",
                    expiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
                    catalogUrl = "https://new.example.com"
                }),
                "/v1/creator/logout" => LogoutResponse(request),
                _ => throw new InvalidOperationException("Unexpected route " + request.RequestUri)
            });
        }));
        var service = new CatalogService(settings, client, temp.Path);
        var session = await service.LoginAsync("creator", "password");
        Assert.Equal("https://catalog.example.com", session.CatalogUrl);

        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = "https://new.example.com" });
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AddGameAsync(ManifestSecurityTests.ValidGame(), session));
        Assert.Single(requests);

        await service.LogoutAsync(session);
        Assert.Equal(new[]
        {
            "POST catalog.example.com/v1/creator/login",
            "POST catalog.example.com/v1/creator/logout"
        }, requests);

        static HttpResponseMessage LogoutResponse(HttpRequestMessage request)
        {
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("original-token", request.Headers.Authorization?.Parameter);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    [Fact]
    public async Task Offline_fallback_uses_validated_cache_with_freshness_notice()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var online = true;
        using var client = new HttpClient(new Handler(_ =>
        {
            if (!online) throw new HttpRequestException("offline");
            return Task.FromResult(Json(new { games = new[] { ManifestSecurityTests.ValidGame() } }));
        }));
        var service = new CatalogService(settings, client, temp.Path);
        var first = await service.GetCatalogAsync();
        online = false;
        var second = await service.GetCatalogAsync();
        Assert.True(second.IsCached);
        Assert.Equal(first.FetchedAt, second.FetchedAt);
        Assert.Single(second.Games);
        Assert.Contains("offline", second.Notice!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Corrupt_cache_is_not_trusted_when_network_fails()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "catalog-cache.json"), "{damaged");
        using var client = new HttpClient(new Handler(_ => throw new HttpRequestException("offline")));
        var service = new CatalogService(settings, client, temp.Path);
        await Assert.ThrowsAsync<HttpRequestException>(() => service.GetCatalogAsync());
    }

    [Fact]
    public async Task Expired_creator_session_is_rejected_before_network_call()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var called = false;
        using var client = new HttpClient(new Handler(_ => { called = true; return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)); }));
        var service = new CatalogService(settings, client, temp.Path);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => service.AddGameAsync(ManifestSecurityTests.ValidGame(), new CreatorSession("old", DateTimeOffset.UtcNow.AddSeconds(-1))));
        Assert.False(called);
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => respond(request);
    }
}
