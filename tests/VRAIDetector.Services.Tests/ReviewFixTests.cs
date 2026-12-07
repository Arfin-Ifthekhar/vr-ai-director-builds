using System.Net;
using System.Text;
using VRAIDetector.Core;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

/// <summary>Fixes from the 2026-11-21 code review of the services.</summary>
public sealed class ReviewFixTests
{
    [Fact]
    public void A_saved_engine_folder_from_another_install_or_a_missing_folder_is_replaced()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var current = Path.Combine(temp.Path, "new-install", "media-runtime");
        Assert.True(LocalSettingsStore.IsStaleRuntimeFolder(Path.Combine(temp.Path, "old-install", "media-runtime"), current));
        Assert.True(LocalSettingsStore.IsStaleRuntimeFolder(Path.Combine(temp.Path, "gone"), current));
        Assert.False(LocalSettingsStore.IsStaleRuntimeFolder(current, current));
        var custom = Path.Combine(temp.Path, "my-obs");
        Directory.CreateDirectory(Path.Combine(custom, "bin", "64bit"));
        File.WriteAllText(Path.Combine(custom, "bin", "64bit", "obs.dll"), "");
        Assert.False(LocalSettingsStore.IsStaleRuntimeFolder(custom, current)); // a real custom engine folder is kept
    }

    [Fact]
    public void A_secret_crossing_the_length_cut_is_removed_completely()
    {
        var log = new AppLog(null);
        var secret = "abcd-efgh-ijkl-mnop-qrst";
        log.AddSecret(secret);
        log.Error("Go live", new string('x', 1990) + secret);
        Assert.DoesNotContain("abcd", log.Recent()[0].Message);
    }

    [Fact]
    public async Task A_large_error_page_still_falls_back_to_the_saved_library()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var ok = "{\"games\":[]}";
        var calls = 0;
        using var client = new HttpClient(new Stub(_ => ++calls == 1
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(ok, Encoding.UTF8, "application/json") }
            : new HttpResponseMessage(HttpStatusCode.ServiceUnavailable) { Content = new StringContent("<html>" + new string('x', 20_000) + "</html>", Encoding.UTF8, "text/html") }));
        var service = new CatalogService(settings, client, temp.Path);
        await service.GetCatalogAsync();
        var offline = await service.GetCatalogAsync();
        Assert.True(offline.IsCached);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => Task.FromResult(reply(request));
    }
}
