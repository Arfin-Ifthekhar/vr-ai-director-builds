using System.Net;
using System.Text;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>The catalog exactly as the live server returned it on 2026-11-20 (6 Steam Mono VR games), read by the app's own code.</summary>
public sealed class LiveCatalogTests
{
    private static readonly string Fixture = Path.Combine(AppContext.BaseDirectory, "Fixtures", "live-catalog-2026-11-20.json");

    [Fact]
    public async Task The_live_catalog_reaches_the_library_with_all_Mono_VR_games()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var body = await File.ReadAllTextAsync(Fixture);
        using var client = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") }));
        var snapshot = await new CatalogService(settings, client, temp.Path).GetCatalogAsync();
        Assert.Equal(["h3vr", "vtol-vr", "blade-and-sorcery", "green-hell-vr", "ancient-dungeon-vr", "gorilla-tag"], snapshot.Games.Select(g => g.Id));
        Assert.All(snapshot.Games, g => Assert.Empty(ManifestValidator.Validate(g)));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(reply(request));
    }
}

public sealed class RetiredCatalogTests
{
    private const string Current = "https://download.vr-ai-director.workers.dev";

    [Theory]
    [InlineData("https://vr-ai-detector-catalog.vr-ai-detector-catalog.workers.dev")]
    [InlineData("https://download.vr-ai-detector-catalog.workers.dev/")]
    [InlineData("")]
    public async Task Settings_saved_with_a_shut_down_or_blank_catalog_use_the_current_one(string saved)
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var old = LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = saved, BitrateKbps = 6000 };
        // Written the way an older version left it on disk.
        await File.WriteAllTextAsync(Path.Combine(temp.Path, "preferences.json"), System.Text.Json.JsonSerializer.Serialize(old, VRAIDetector.Services.Serialization.Json));
        var loaded = await new LocalSettingsStore(temp.Path, Current).LoadAsync();
        Assert.Equal(Current, loaded.CatalogUrl);
        Assert.Equal(6000, loaded.BitrateKbps); // the player's other settings are kept
    }

    [Fact]
    public async Task A_catalog_the_player_chose_is_kept()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var store = new LocalSettingsStore(temp.Path, Current);
        await store.SaveAsync(LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = "https://catalog.example.com" });
        Assert.Equal("https://catalog.example.com", (await store.LoadAsync()).CatalogUrl);
    }
}
