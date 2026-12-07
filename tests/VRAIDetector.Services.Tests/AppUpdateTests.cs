using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using VRAIDetector.Services;
using Xunit;

namespace VRAIDetector.Services.Tests;

public sealed class AppUpdateTests
{
    private const string BaseUrl = "https://updates.example.com";
    private const string InstallerUrl = "https://downloads.example.com/VR-AI-Detector-Setup-0.1.2.exe";
    private static readonly string Hash = new('A', 64);

    [Theory]
    [InlineData("0.1.0", false)]
    [InlineData("0.1.1", false)]
    [InlineData("0.1.2", true)]
    public async Task Compares_strict_release_versions(string latest, bool newer)
    {
        var seen = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            seen.Add($"{request.Method} {request.RequestUri}");
            Assert.Null(request.Headers.Authorization);
            return Json(new { version = latest, downloadUrl = InstallerUrl, sha256 = Hash });
        }));
        var service = new AppUpdateService(BaseUrl, "0.1.1", client);

        var info = await service.CheckAsync();

        Assert.Equal(latest, info.Version);
        Assert.Equal(newer, info.IsNewer);
        Assert.Equal(InstallerUrl, info.DownloadUrl);
        Assert.Equal(Hash.ToLowerInvariant(), info.Sha256);
        Assert.Equal(["GET https://updates.example.com/v1/app-release"], seen);
    }

    [Fact]
    public async Task Current_release_without_public_binary_is_up_to_date()
    {
        using var client = new HttpClient(new Handler(_ => Json(new { version = "0.1.1", downloadUrl = (string?)null, sha256 = (string?)null })));
        var info = await new AppUpdateService(BaseUrl, "0.1.1", client).CheckAsync();
        Assert.False(info.IsNewer);
        Assert.Null(info.DownloadUrl);
        Assert.Null(info.Sha256);
    }

    [Fact]
    public async Task Update_endpoint_stays_fixed_after_user_catalog_setting_changes()
    {
        using var temp = new LocalSettingsTests.TempDirectory();
        var settings = new LocalSettingsStore(temp.Path);
        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path));
        var hosts = new List<string>();
        using var client = new HttpClient(new Handler(request =>
        {
            hosts.Add(request.RequestUri!.Host);
            return Json(new { version = "0.1.1", downloadUrl = (string?)null, sha256 = (string?)null });
        }));
        var service = new AppUpdateService("https://updates.example.com", "0.1.1", client);

        await settings.SaveAsync(LocalSettingsTests.Preferences(temp.Path) with { CatalogUrl = "https://new-catalog.example.com" });
        await service.CheckAsync();

        Assert.Equal(["updates.example.com"], hosts);
    }

    [Fact]
    public async Task Offline_service_reports_a_connection_error()
    {
        using var client = new HttpClient(new Handler(_ => throw new HttpRequestException("offline fixture")));
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => new AppUpdateService(BaseUrl, "0.1.1", client).CheckAsync());
        Assert.Contains("could not be reached", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("{\"version\":\"v0.1.2\",\"downloadUrl\":null,\"sha256\":null}")]
    [InlineData("{\"version\":\"0.1.2\",\"downloadUrl\":\"https://downloads.example.com/app.exe\",\"sha256\":null}")]
    [InlineData("{\"version\":\"0.1.2\",\"downloadUrl\":null,\"sha256\":\"aaaa\"}")]
    public async Task Malformed_release_metadata_is_rejected(string body)
    {
        using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new AppUpdateService(BaseUrl, "0.1.1", client).CheckAsync());
    }

    /// <summary>A field a later server adds must not stop every installed copy from seeing updates: those copies can
    /// only be fixed through the update check itself.</summary>
    [Fact]
    public async Task Extra_release_fields_are_ignored()
    {
        using var client = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{\"version\":\"0.1.2\",\"downloadUrl\":null,\"sha256\":null,\"notes\":\"new field\"}", Encoding.UTF8, "application/json")
        }));
        var info = await new AppUpdateService(BaseUrl, "0.1.1", client).CheckAsync();
        Assert.True(info.IsNewer);
    }

    [Theory]
    [InlineData("http://downloads.example.com/app.exe")]
    [InlineData("https://localhost/app.exe")]
    [InlineData("https://downloads.local/app.exe")]
    [InlineData("https://127.0.0.1/app.exe")]
    [InlineData("https://user:password@downloads.example.com/app.exe")]
    [InlineData("https://downloads.example.com:8443/app.exe")]
    [InlineData("https://downloads.example.com/app.exe#fragment")]
    public async Task Unsafe_installer_urls_are_rejected(string url)
    {
        using var client = new HttpClient(new Handler(_ => Json(new { version = "0.1.2", downloadUrl = url, sha256 = Hash })));
        await Assert.ThrowsAsync<InvalidDataException>(() => new AppUpdateService(BaseUrl, "0.1.1", client).CheckAsync());
    }

    [Fact]
    public async Task Redirects_and_large_responses_are_rejected()
    {
        using var redirected = new HttpClient(new Handler(_ => new HttpResponseMessage(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("https://elsewhere.example.com/v1/app-release") }
        }));
        await Assert.ThrowsAsync<InvalidDataException>(() => new AppUpdateService(BaseUrl, "0.1.1", redirected).CheckAsync());

        using var oversized = new HttpClient(new Handler(_ => Json(new { version = "0.1.2", downloadUrl = InstallerUrl, sha256 = Hash, padding = new string('X', 9000) })));
        await Assert.ThrowsAsync<InvalidDataException>(() => new AppUpdateService(BaseUrl, "0.1.1", oversized).CheckAsync());
    }

    [Fact]
    public async Task Timeout_covers_stalled_response_body_and_user_cancellation_remains_distinct()
    {
        using var client = new HttpClient(new Handler(_ => StalledResponse()));
        var service = new AppUpdateService(BaseUrl, "0.1.1", client, TimeSpan.FromMilliseconds(100));
        var timeout = await Assert.ThrowsAsync<HttpRequestException>(() => service.CheckAsync());
        Assert.Contains("timed out", timeout.Message, StringComparison.OrdinalIgnoreCase);

        using var userCancellation = new CancellationTokenSource();
        userCancellation.CancelAfter(TimeSpan.FromMilliseconds(50));
        var longBudget = new AppUpdateService(BaseUrl, "0.1.1", client, TimeSpan.FromSeconds(2));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => longBudget.CheckAsync(userCancellation.Token));
    }

    [Fact]
    public void Update_base_and_current_version_must_be_valid()
    {
        Assert.Throws<ArgumentException>(() => new AppUpdateService("http://updates.example.com", "0.1.1"));
        Assert.Throws<ArgumentException>(() => new AppUpdateService("https://localhost", "0.1.1"));
        Assert.Throws<ArgumentException>(() => new AppUpdateService(BaseUrl, "v0.1.1"));
        Assert.Throws<ArgumentException>(() => new AppUpdateService(BaseUrl, "0.01.1"));
    }

    private static HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
    {
        Content = new StringContent(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json")
    };

    private static HttpResponseMessage StalledResponse()
    {
        var content = new StreamContent(new StalledStream());
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        return new HttpResponseMessage(HttpStatusCode.OK) { Content = content };
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() => throw new NotSupportedException();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
            => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(reply(request));
    }
}
