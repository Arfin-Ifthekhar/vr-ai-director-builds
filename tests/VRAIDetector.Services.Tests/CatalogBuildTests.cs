using System.Net;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class CatalogBuildTests
{
    private static readonly string BuildJson = """
        {"id":"AbCdEfGhIjKlMnOpQrStUv","repository":"oculus-samples/Unity-FirstHand","ref":"","gameId":"firsthand","title":"First Hand",
         "status":"queued","message":"Waiting for the build server.","runUrl":"","createdAt":"2026-11-18T03:00:00Z","updatedAt":"2026-11-18T03:00:00Z"}
        """;

    [Fact]
    public async Task Starts_lists_and_approves_builds_with_the_developer_session()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var seen = new List<string>();
        using var client = new HttpClient(new Handler(async request =>
        {
            var body = request.Content is null ? "" : await request.Content.ReadAsStringAsync();
            seen.Add($"{request.Method} {request.RequestUri!.AbsolutePath} {request.Headers.Authorization?.Parameter} {body.Replace("\n", "").Replace(" ", "")}");
            return request.RequestUri.AbsolutePath switch
            {
                "/v1/creator/login" => Json("""{"token":"server-token","expiresAt":"2099-01-01T00:00:00Z"}"""),
                "/v1/creator/builds" when request.Method == HttpMethod.Post => Json(BuildJson, HttpStatusCode.Accepted),
                "/v1/creator/builds" => Json("{\"builds\":[" + BuildJson + "]}"),
                "/v1/creator/games/firsthand/compatibility" => Json("""{"id":"firsthand","compatibility":"supported"}"""),
                _ => throw new InvalidOperationException("Unexpected " + request.RequestUri)
            };
        }));
        var service = new CatalogService(settings, client, temp.Path);
        var session = await service.LoginAsync("dev", "password");

        var build = await service.StartBuildAsync(" https://github.com/oculus-samples/Unity-FirstHand ", "  ", session);
        Assert.Equal("firsthand", build.GameId);
        Assert.False(build.IsFinished);
        var builds = await service.GetBuildsAsync(session);
        Assert.Equal("First Hand", Assert.Single(builds).Title);
        await service.SetCompatibilityAsync("firsthand", CompatibilityStatus.Supported, "Tested on Quest 3", session);

        Assert.Equal("POST /v1/creator/builds server-token {\"repository\":\"https://github.com/oculus-samples/Unity-FirstHand\",\"title\":null}", seen[1]);
        Assert.Equal("GET /v1/creator/builds server-token ", seen[2]);
        Assert.Equal("POST /v1/creator/games/firsthand/compatibility server-token {\"compatibility\":\"supported\",\"notes\":\"TestedonQuest3\"}", seen[3]);
        await Assert.ThrowsAsync<ArgumentException>(() => service.SetCompatibilityAsync("../catalog", CompatibilityStatus.Supported, null, session));
    }

    [Fact]
    public async Task Shows_the_catalog_explanation_when_a_build_is_refused()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        using var client = new HttpClient(new Handler(request => Task.FromResult(request.RequestUri!.AbsolutePath == "/v1/creator/login"
            ? Json("""{"token":"server-token","expiresAt":"2099-01-01T00:00:00Z"}""")
            : Json("""{"error":"Up to 3 builds can run at once. Wait for one to finish."}""", HttpStatusCode.TooManyRequests))));
        var service = new CatalogService(settings, client, temp.Path);
        var session = await service.LoginAsync("dev", "password");
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => service.StartBuildAsync("owner/game", null, session));
        Assert.Equal("Up to 3 builds can run at once. Wait for one to finish.", error.Message);
    }

    [Fact]
    public void Built_in_games_need_no_packages_but_loader_games_still_do()
    {
        var game = ManifestSecurityTests.ValidGame();
        var builtIn = game with { Integration = GameIntegrationKind.BuiltIn, IntegrationPackages = [], Engine = "unity-il2cpp" };
        Assert.Empty(ManifestValidator.Validate(builtIn));
        Assert.Contains(ManifestValidator.Validate(builtIn with { IntegrationPackages = game.IntegrationPackages }), e => e.Contains("do not use integration packages"));
        Assert.Contains(ManifestValidator.Validate(game with { IntegrationPackages = [] }), e => e.Contains("integration package"));
        Assert.Contains(ManifestValidator.Validate(game with { Engine = "unity-il2cpp" }), e => e.Contains("Mono"));
        Assert.Contains(ManifestValidator.Validate(game with { Integration = "script" }), e => e.Contains("Unknown integration"));
        var parsed = JsonSerializer.Deserialize<GameManifest>(JsonSerializer.Serialize(builtIn, Serialization.Json), Serialization.Json)!;
        Assert.Equal(GameIntegrationKind.BuiltIn, parsed.Integration);
        var legacy = JsonSerializer.Deserialize<GameManifest>("""{"id":"x"}""", Serialization.Json)!;
        Assert.Equal(GameIntegrationKind.BepInEx, legacy.Integration);
    }

    private static HttpResponseMessage Json(string text, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(text, Encoding.UTF8, "application/json") };

    private sealed class Handler(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => respond(request);
    }
}
