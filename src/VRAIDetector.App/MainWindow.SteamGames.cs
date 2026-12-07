using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;

namespace VRAIDetector.App;

/// <summary>Game library additions for Steam games: cover art, Steam store links and removing the director again.</summary>
public sealed partial class MainWindow
{
    private const long MaxCoverBytes = 3 * 1024 * 1024;
    private static readonly HttpClient CoverHttp = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly Dictionary<string, Task<Bitmap?>> Covers = new(StringComparer.Ordinal);

    private static readonly SteamLibrary LocalSteam = new();
    private readonly Dictionary<string, bool> _steamInstalled = new(StringComparer.Ordinal);
    private DateTimeOffset _steamCheckedAt;

    private static bool IsSteamGame(GameManifest game) => game.Integration == GameIntegrationKind.Steam;

    /// <summary>Whether the game is installed in a Steam library on this PC. Checked again at most every 10 seconds,
    /// so the card updates shortly after a Steam download finishes.</summary>
    private bool IsInstalledInSteam(GameManifest game)
    {
        if (!IsSteamGame(game)) return false;
        if (DateTimeOffset.UtcNow - _steamCheckedAt > TimeSpan.FromSeconds(10)) { _steamInstalled.Clear(); _steamCheckedAt = DateTimeOffset.UtcNow; }
        if (!_steamInstalled.TryGetValue(game.SteamAppId, out var installed))
        {
            try { installed = LocalSteam.FindGameDirectory(game.SteamAppId) is not null; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { installed = false; }
            _steamInstalled[game.SteamAppId] = installed;
        }
        return installed;
    }

    /// <summary>Opens the game's store page in the Steam app. If the signed-in Steam account owns the game, that page
    /// offers Install; if not, it offers to buy it. (Asking Steam to install a game the account doesn't own fails with
    /// "No licenses", so the app doesn't do that.) Without Steam on this PC, the store page opens in the browser.</summary>
    private async Task DownloadWithSteamAsync(GameManifest game)
    {
        if (!IsSteamGame(game) || game.SteamAppId.Length is 0 or > 10 || !game.SteamAppId.All(char.IsAsciiDigit)) return;
        if (OperatingSystem.IsWindows() && LocalSteam.SteamExecutable() is not null)
        {
            try
            {
                using (Process.Start(new ProcessStartInfo($"steam://store/{game.SteamAppId}") { UseShellExecute = true })) { }
                await ShowMessageAsync($"Get {game.Title} in Steam",
                    $"Steam is showing the store page for {game.Title}.\n\n" +
                    $"If your Steam account owns it, choose Install there.\n" +
                    $"If not, buy it on that page, or sign in to Steam with the account that owns it.\n\n" +
                    "This page updates once the game is installed.");
                return;
            }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { }
        }
        OpenInBrowser(SteamStoreUrl(game));
        await ShowMessageAsync("Steam isn't installed", $"{game.Title} comes from Steam, and your Steam account needs to own it. Its store page is open in your browser. Install Steam from store.steampowered.com, sign in, then choose Get it in Steam again.");
    }

    private static string SteamStoreUrl(GameManifest game) => $"https://store.steampowered.com/app/{game.SteamAppId}/";

    /// <summary>The card artwork: the illustration, replaced by the game's cover once it has loaded.</summary>
    private Control CoverArt(GameManifest game)
    {
        var art = new Grid();
        art.Children.Add(LandscapeIllustration.Create());
        if (!ManifestValidator.IsPublicHttpsUrl(game.CoverUrl)) return art;
        var image = new Image { Stretch = Stretch.UniformToFill, Opacity = 0 };
        art.Children.Add(image);
        // A cover that's already loaded is shown straight away, so re-drawing the library doesn't flash the illustration.
        Task<Bitmap?>? cached;
        lock (Covers) Covers.TryGetValue(game.CoverUrl, out cached);
        if (cached is { IsCompletedSuccessfully: true, Result: { } bitmap }) { image.Source = bitmap; image.Opacity = 1; }
        else _ = ShowCoverAsync(image, game.CoverUrl);
        return art;
    }

    private static async Task ShowCoverAsync(Image image, string url)
    {
        Task<Bitmap?> load;
        lock (Covers)
            if (!Covers.TryGetValue(url, out load!)) Covers[url] = load = LoadCoverAsync(url);
        var bitmap = await load;
        if (bitmap is null)
        {
            lock (Covers) if (Covers.TryGetValue(url, out var cached) && cached == load) Covers.Remove(url); // try again next time
            return;
        }
        await Dispatcher.UIThread.InvokeAsync(() => { image.Source = bitmap; image.Opacity = 1; });
    }

    private static async Task<Bitmap?> LoadCoverAsync(string url)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20)); // covers reading the body too
            using var response = await CoverHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxCoverBytes ||
                response.Content.Headers.ContentType?.MediaType is not ("image/jpeg" or "image/png" or "image/webp")) return null;
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, timeout.Token)) > 0)
            {
                if (buffer.Length + read > MaxCoverBytes) return null;
                buffer.Write(chunk, 0, read);
            }
            buffer.Position = 0;
            return new Bitmap(buffer);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or ArgumentException or InvalidOperationException) { return null; }
    }

    private async Task RemovePreparedAsync(PreparedGame game)
    {
        var steam = game.SteamAppId is not null;
        var message = steam
            ? $"Remove VR AI Director from {game.Title}?\n\nOnly the files VR AI Director added to\n{game.GameDirectory}\nare removed. The game itself stays installed in Steam."
            : $"Delete the prepared copy of {game.Title}?\n\n{game.ExportDirectory}\n\nThis deletes that folder. You can prepare the game again later.";
        if (!await ConfirmAsync(steam ? "Remove director" : "Delete export", message)) return;
        await RunAsync(steam ? "Remove director" : "Delete export", async ct =>
        {
            await _services.Preparation.RemoveAsync(game, ct);
            _prepared = await _services.Preparation.GetPreparedGamesAsync(_preferences.ExportDirectory, ct);
            if (_selectedPrepared?.ExportDirectory == game.ExportDirectory) _selectedPrepared = _prepared.FirstOrDefault();
        });
    }
}
