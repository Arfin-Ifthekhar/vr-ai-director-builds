using VRAIDetector.Services;
var temporary = Path.Combine(Path.GetTempPath(), "vraid-live-smoke-" + Guid.NewGuid().ToString("N"));
try
{
    var settings = new LocalSettingsStore(temporary, "https://download.vr-ai-director.workers.dev");
    var catalog = new CatalogService(settings);
    var snapshot = await catalog.GetCatalogAsync();
    if (snapshot.IsCached) throw new Exception("Live endpoint unexpectedly used cache.");
    Console.WriteLine($"Real desktop CatalogService HTTPS load succeeded: {snapshot.Games.Length} game entries, cache={snapshot.IsCached}.");
}
finally { if (Directory.Exists(temporary)) Directory.Delete(temporary, true); }
