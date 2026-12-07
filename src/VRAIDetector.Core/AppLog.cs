using System.Globalization;
using System.Text;

namespace VRAIDetector.Core;

public enum LogLevel { Info, Warning, Error }

public sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Area, string Message)
{
    public string ToLine() => $"{Time.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture)}  {Level.ToString().ToUpperInvariant(),-7}  {Area}: {Message}";
}

/// <summary>The app's log history: what the app did and what went wrong (launches, the AI director connection, window
/// capture, the video engine, streaming, updates). Shown under Settings → Log history so the player, and whoever helps
/// them, can see the exact cause of a problem. Saved to logs/app-log.txt in the app's data folder (the previous file is
/// kept as app-log.1.txt), so it survives restarts. Values registered as secrets, such as the stream key, are replaced
/// with [REDACTED] before anything is kept.</summary>
/// <summary>The previous run ended without closing normally: when it started and its last log entries, oldest first.</summary>
public sealed record UncleanExit(DateTimeOffset? StartedAt, IReadOnlyList<LogEntry> LastEntries);

public sealed class AppLog
{
    public const long MaxFileBytes = 512 * 1024;
    private const int MaxMemoryEntries = 1000;
    private const int MaxMessageLength = 2000;

    private readonly object _gate = new();
    private readonly List<LogEntry> _entries = [];
    private readonly List<string> _secrets = [];
    private readonly Func<DateTimeOffset> _clock;

    /// <summary>The log file, or null for a log that is kept in memory only.</summary>
    public string? FilePath { get; }
    public string? StartupDiagnosticsPath => FilePath is null ? null : Path.Combine(Path.GetDirectoryName(FilePath)!, "libobs-startup.txt");
    public string? PreviousFilePath => FilePath is null ? null : Path.Combine(Path.GetDirectoryName(FilePath)!, "app-log.1.txt");

    public event EventHandler<LogEntry>? Added;

    /// <summary>Exists while the app runs; a clean close deletes it. Found at the next start, it means the app was
    /// killed or crashed (a native crash in the video engine never reaches the managed crash handler).</summary>
    public string? RunMarkerPath => FilePath is null ? null : Path.Combine(Path.GetDirectoryName(FilePath)!, "running.txt");

    public AppLog(string? dataDirectory, Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.Now);
        if (dataDirectory is null) return;
        try
        {
            var folder = Path.Combine(dataDirectory, "logs");
            Directory.CreateDirectory(folder);
            FilePath = Path.Combine(folder, "app-log.txt");
            LoadExisting();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { FilePath = null; }
    }

    /// <summary>A value that must never appear in the log (for example a stream key).</summary>
    public void AddSecret(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length < 6) return;
        lock (_gate) if (!_secrets.Contains(value)) _secrets.Add(value);
    }

    public void Info(string area, string message) => Write(LogLevel.Info, area, message);
    public void Warning(string area, string message) => Write(LogLevel.Warning, area, message);
    public void Error(string area, string message) => Write(LogLevel.Error, area, message);

    public void Write(LogLevel level, string area, string message)
    {
        LogEntry entry;
        lock (_gate)
        {
            // Secrets are removed before the message is cut to length, so a secret that crosses the cut can't survive in part.
            entry = new LogEntry(_clock(), level, Clean(Redact(area)), Clean(Redact(message)));
            _entries.Add(entry);
            if (_entries.Count > MaxMemoryEntries) _entries.RemoveRange(0, _entries.Count - MaxMemoryEntries);
            Append(entry);
        }
        try { Added?.Invoke(this, entry); }
        catch (Exception) { /* a listener can't stop logging */ }
    }

    /// <summary>Marks this run as started. When the previous run never reached <see cref="EndRun"/> (and its process
    /// isn't still running, as a second copy of the app would be), returns that run's last log entries, oldest first.</summary>
    public UncleanExit? BeginRun(int processId, Func<int, bool> isAppProcessRunning, int lastEntries = 30)
    {
        if (RunMarkerPath is not { } marker) return null;
        UncleanExit? unclean = null;
        try
        {
            if (File.Exists(marker))
            {
                var parts = File.ReadAllText(marker).Split('\t');
                var previousId = parts.Length > 0 && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : 0;
                DateTimeOffset? startedAt = parts.Length > 1 && DateTimeOffset.TryParse(parts[1], CultureInfo.InvariantCulture, DateTimeStyles.None, out var at) ? at : null;
                if (previousId == processId || previousId == 0 || !isAppProcessRunning(previousId))
                    lock (_gate) unclean = new UncleanExit(startedAt, _entries.Skip(Math.Max(0, _entries.Count - lastEntries)).ToArray());
            }
            File.WriteAllText(marker, processId.ToString(CultureInfo.InvariantCulture) + "\t" + _clock().ToString("o", CultureInfo.InvariantCulture));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        return unclean;
    }

    /// <summary>The app is closing normally.</summary>
    public void EndRun()
    {
        try { if (RunMarkerPath is { } marker) File.Delete(marker); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The newest entries first.</summary>
    public IReadOnlyList<LogEntry> Recent(int max = 500)
    {
        lock (_gate) return _entries.AsEnumerable().Reverse().Take(max).ToArray();
    }

    /// <summary>The whole history as text, oldest first, with a short header that helps whoever reads it.</summary>
    public string Export(string? header = null)
    {
        var text = new StringBuilder();
        if (header is not null) text.AppendLine(header).AppendLine();
        lock (_gate) foreach (var entry in _entries) text.AppendLine(entry.ToLine());
        return text.ToString();
    }

    public async Task<string> ExportStartupDiagnosticsAsync(string header, IEnumerable<string> messages)
    {
        var text = new StringBuilder(header).AppendLine().AppendLine("System health");
        foreach (var message in messages) text.AppendLine(message);
        text.AppendLine().AppendLine("Video engine startup");
        try
        {
            if (StartupDiagnosticsPath is { } path)
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream);
                text.Append(await reader.ReadToEndAsync());
            }
            else text.AppendLine("Startup trace unavailable.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            text.AppendLine($"Startup trace unavailable ({ex.GetType().Name}).");
        }
        return RedactKnownSecrets(text.ToString());
    }

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            if (FilePath is null) return;
            try
            {
                File.Delete(FilePath);
                if (PreviousFilePath is { } previous) File.Delete(previous);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    public string RedactKnownSecrets(string value)
    {
        lock (_gate) return Redact(value);
    }

    private string Redact(string? value)
    {
        var text = value ?? "";
        foreach (var secret in _secrets) text = text.Replace(secret, "[REDACTED]", StringComparison.Ordinal);
        return text;
    }

    private static string Clean(string? value)
    {
        var text = (value ?? "").ReplaceLineEndings(" ⏎ ").Replace('\t', ' ').Trim();
        return text.Length > MaxMessageLength ? text[..MaxMessageLength] + "…" : text;
    }

    private void Append(LogEntry entry)
    {
        if (FilePath is null) return;
        try
        {
            if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxFileBytes)
                File.Move(FilePath, PreviousFilePath!, overwrite: true);
            File.AppendAllText(FilePath, Serialize(entry) + Environment.NewLine, Encoding.UTF8);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* the in-memory history still works */ }
    }

    private static string Serialize(LogEntry entry) =>
        string.Join('\t', entry.Time.ToString("O", CultureInfo.InvariantCulture), entry.Level, entry.Area, entry.Message);

    private void LoadExisting()
    {
        foreach (var path in new[] { PreviousFilePath!, FilePath! })
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 4 * MaxFileBytes) continue;
            foreach (var line in File.ReadLines(path))
            {
                var parts = line.Split('\t', 4);
                if (parts.Length == 4 && DateTimeOffset.TryParse(parts[0], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var time)
                    && Enum.TryParse<LogLevel>(parts[1], out var level))
                    _entries.Add(new LogEntry(time, level, parts[2], parts[3]));
            }
        }
        if (_entries.Count > MaxMemoryEntries) _entries.RemoveRange(0, _entries.Count - MaxMemoryEntries);
    }
}
