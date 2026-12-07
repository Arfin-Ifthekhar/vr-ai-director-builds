using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using VRAIDetector.Media;

namespace VRAIDetector.Services;

public static class AppBootstrap
{
    public static AppServices Create()
    {
        var (catalogUrl, updateBaseUrl) = ReadPublicEndpoints();
        var settings = new LocalSettingsStore(defaultCatalogUrl: catalogUrl);
        var entry = System.Reflection.Assembly.GetEntryAssembly()?.GetName();
        var currentVersion = entry is { Name: "VRAIDirector", Version: { Build: >= 0 } version } ? version.ToString(3) : "0.0.0";
        var log = new AppLog(settings.DataDirectory);
        return new AppServices(new CatalogService(settings), new GamePreparationService(), new GameLaunchService(), new DirectorPipeClient(), new EmbeddedMediaEngine { Log = log }, settings)
        {
            Updates = new AppUpdateService(updateBaseUrl ?? catalogUrl ?? "https://download.vr-ai-director.workers.dev", currentVersion),
            Account = new AccountService(settings, catalogUrl ?? "https://download.vr-ai-director.workers.dev", settings.DataDirectory),
            Log = log
        };
    }
    private static (string? CatalogUrl, string? UpdateBaseUrl) ReadPublicEndpoints()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (!File.Exists(path)) return (null, null);
        if (new FileInfo(path).Length > 8192) throw new InvalidDataException("App configuration exceeds its size limit.");
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        if (json.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object) throw new InvalidDataException("App configuration must be an object.");
        var catalog = json.RootElement.TryGetProperty("catalogUrl", out var catalogValue) ? catalogValue.GetString() : null;
        var update = json.RootElement.TryGetProperty("updateBaseUrl", out var updateValue) ? updateValue.GetString() : null;
        return (catalog, update);
    }
}
