using System.Text;
using System.Text.RegularExpressions;

namespace VRAIDetector.Media;

/// <summary>A best-effort, startup-only diagnostic file. Every value is redacted before it reaches the writer.</summary>
internal sealed class StartupDiagnostics : IDisposable
{
    private readonly object _gate = new();
    private readonly string _path;
    private readonly Func<string?> _knownSecret;
    private StreamWriter? _writer;

    internal StartupDiagnostics(string path, Func<string?> knownSecret)
    {
        _path = path;
        _knownSecret = knownSecret;
    }

    internal void Begin()
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                _writer = new StreamWriter(new FileStream(_path, FileMode.Create, FileAccess.Write, FileShare.Read), new UTF8Encoding(false));
            }
            catch (Exception)
            {
                _writer = null;
            }
        }
    }

    internal void Write(string line)
    {
        lock (_gate)
        {
            if (_writer is null) return;
            try
            {
                // Remove control characters so one synthetic or native event cannot forge another event.
                string safe = Redact(line, _knownSecret()).Replace('\r', ' ').Replace('\n', ' ');
                _writer.WriteLine(safe);
                _writer.Flush();
            }
            catch (Exception)
            {
                try { _writer.Dispose(); } catch (Exception) { }
                _writer = null;
            }
        }
    }

    internal static string Redact(string value, string? knownSecret = null)
    {
        if (!string.IsNullOrEmpty(knownSecret)) value = value.Replace(knownSecret, "[REDACTED]", StringComparison.Ordinal);
        // URL paths and queries may themselves be credentials. Do not try to identify only known services.
        value = Url.Replace(value, "[REDACTED URL]");
        value = Authorization.Replace(value, "$1[REDACTED]");
        value = Bearer.Replace(value, "$1[REDACTED]");
        return Credential.Replace(value, "$1[REDACTED]");
    }

    private static readonly Regex Url = new("""\b[a-z][a-z0-9+.-]*://[^\s<>"']+""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Authorization = new("""\b(Authorization["']?\s*[:=]\s*)(?:"[^"]*"|'[^']*'|(?:Basic|Bearer)\s+[^\s,;]+|[^\s,;]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Bearer = new(@"\b(Authorization\s*[:=]\s*Bearer\s+|Bearer\s+)[^\s,;]+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex Credential = new("""\b((?:stream[_ -]?key|api[_ -]?key|access[_ -]?token|refresh[_ -]?token|password|passwd|secret|credential|token|key)["']?\s*[:=]\s*)(?:"[^"]*"|'[^']*'|[^\s,;]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public void Dispose()
    {
        lock (_gate)
        {
            try { _writer?.Dispose(); }
            catch (Exception) { /* diagnostic I/O cannot fail engine cleanup */ }
            finally { _writer = null; }
        }
    }
}
