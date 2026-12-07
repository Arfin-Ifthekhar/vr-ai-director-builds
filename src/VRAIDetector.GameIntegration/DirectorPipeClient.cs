using System.Diagnostics;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;

namespace VRAIDetector.GameIntegration;

public sealed class DirectorPipeClient : IDirectorClient
{
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private NamedPipeClientStream? _pipe;
    private StreamReader? _reader;
    private StreamWriter? _writer;
    private CancellationTokenSource? _listenCts;
    private Task? _listener;
    private bool _disposed;
    public event EventHandler<DirectorTelemetry>? TelemetryChanged;

    /// <summary>How long the first connection waits for the game to answer. A VR game can take well over 20 seconds
    /// to start its scripts, because the headset runtime (Quest Link, SteamVR) starts first.</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>How long the game may stay silent before the app sends a ping.</summary>
    public TimeSpan KeepAliveAfter { get; init; } = TimeSpan.FromMilliseconds(300);

    private const string PingLine = "{\"type\":\"ping\"}";
    private long _lastMessageAt;
    private Task? _keepAlive;

    /// <summary>Games built before 2026-11-22 read commands on one thread and write telemetry on another, on a pipe
    /// opened for synchronous I/O. Windows runs only one synchronous request at a time on such a pipe, so while the game
    /// waits for a command its telemetry can't be sent and the app sees nothing. A short ping whenever the game has been
    /// silent completes that pending read, which lets the waiting telemetry through. Every game link ignores messages
    /// whose type isn't "command".</summary>
    private async Task KeepAliveAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(KeepAliveAfter, ct);
                if (Environment.TickCount64 - Interlocked.Read(ref _lastMessageAt) < KeepAliveAfter.TotalMilliseconds) continue;
                var writer = _writer;
                if (writer is null) continue;
                await _writeGate.WaitAsync(ct);
                try { await writer.WriteLineAsync(PingLine.AsMemory(), ct); }
                catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException) { /* the listener reconnects */ }
                finally { _writeGate.Release(); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
    }

    public async Task ConnectAsync(GameSession session, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (_disposed) throw new ObjectDisposedException(nameof(DirectorPipeClient));
        if (_listenCts is not null) throw new InvalidOperationException("Director client is already connected.");
        if (session.SessionToken.Length != 64 || session.PipeName.Length > 100 || !session.PipeName.All(c => char.IsAsciiLetterOrDigit(c) || c == '-'))
            throw new InvalidDataException("Invalid director session credentials.");
        await EstablishConnectionAsync(session, ConnectTimeout, cancellationToken);
        _listenCts = new CancellationTokenSource();
        _lastMessageAt = Environment.TickCount64;
        _keepAlive = KeepAliveAsync(_listenCts.Token);
        _listener = ListenAndReconnectAsync(session, _listenCts.Token);
    }

    private async Task EstablishConnectionAsync(GameSession session, TimeSpan timeoutDuration, CancellationToken ct)
    {
        // CurrentUserOnly: refuse a pipe server owned by another Windows account, so the session token
        // is only ever sent to a process running as this user.
        var pipe = new NamedPipeClientStream(".", session.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(timeoutDuration);
        try
        {
            await pipe.ConnectAsync(timeout.Token);
            var reader = new StreamReader(pipe, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            var writer = new StreamWriter(pipe, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await writer.WriteLineAsync(JsonSerializer.Serialize(new { type = "hello", token = session.SessionToken }).AsMemory(), timeout.Token);
            var ackLine = await ReadBoundedLineAsync(reader, 4096, timeout.Token);
            if (ackLine is null) throw new InvalidDataException("Director did not acknowledge authentication.");
            using var ack = JsonDocument.Parse(ackLine);
            if (!ack.RootElement.TryGetProperty("type", out var type) || type.GetString() != "hello_ack" ||
                !ack.RootElement.TryGetProperty("accepted", out var accepted) || !accepted.GetBoolean())
                throw new UnauthorizedAccessException("Director rejected session authentication.");
            ct.ThrowIfCancellationRequested();
            _pipe = pipe;
            _reader = reader;
            _writer = writer;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Our own time limit ran out, not a cancel by the player: report it as an error, not a silent cancel.
            pipe.Dispose();
            throw new TimeoutException($"The game didn't answer within {timeoutDuration.TotalSeconds:0} seconds.");
        }
        catch
        {
            pipe.Dispose();
            throw;
        }
    }

    private async Task ListenAndReconnectAsync(GameSession session, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var reader = _reader ?? throw new IOException("Director pipe is unavailable.");
                while (!ct.IsCancellationRequested)
                {
                    var line = await ReadBoundedLineAsync(reader, 8192, ct);
                    if (line is null) break;
                    Interlocked.Exchange(ref _lastMessageAt, Environment.TickCount64);
                    using var document = JsonDocument.Parse(line);
                    var root = document.RootElement;
                    // Malformed messages drop the connection (and trigger re-authentication) instead of faulting the listener.
                    if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String)
                        throw new InvalidDataException("Director sent a malformed protocol message.");
                    if (type.GetString() != "telemetry") continue;
                    if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                        throw new InvalidDataException("Director sent malformed telemetry.");
                    var telemetry = JsonSerializer.Deserialize<DirectorTelemetry>(data.GetRawText(), new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                    if (telemetry is not null) Publish(telemetry with { Connected = true, LocalLatencyMs = null });
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or JsonException or InvalidDataException or KeyNotFoundException or InvalidOperationException or NotSupportedException) { }
            finally
            {
                CloseConnection();
                Publish(new DirectorTelemetry(false, false, "", "", "", 0, 0, 0, 0, null, "Director connection closed"));
            }
            if (ct.IsCancellationRequested || !IsGameRunning(session.ProcessId)) break;
            try
            {
                await Task.Delay(500, ct);
                await EstablishConnectionAsync(session, TimeSpan.FromSeconds(5), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex) when (ex is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException or InvalidDataException or JsonException or InvalidOperationException)
            {
                // A reloading game can recreate its pipe, or answer something unexpected (a non-boolean "accepted").
                // Keep the session disconnected until it authenticates again; the listener itself keeps running.
            }
        }
    }

    private static bool IsGameRunning(int processId)
    {
        if (!OperatingSystem.IsWindows()) return true; // permits cross-platform pipe protocol tests
        try { using var process = Process.GetProcessById(processId); return !process.HasExited; }
        catch (ArgumentException) { return false; }
    }

    private void Publish(DirectorTelemetry telemetry)
    {
        try { TelemetryChanged?.Invoke(this, telemetry); }
        catch (Exception) { /* A UI subscriber cannot stop pipe cleanup or recovery. */ }
    }

    private static async Task<string?> ReadBoundedLineAsync(StreamReader reader, int limit, CancellationToken ct)
    {
        var text = new StringBuilder();
        var one = new char[1];
        while (true)
        {
            var read = await reader.ReadAsync(one.AsMemory(), ct);
            if (read == 0) return text.Length == 0 ? null : throw new InvalidDataException("Director closed a partial protocol message.");
            if (one[0] == '\n') return text.ToString().TrimEnd('\r');
            if (text.Length >= limit) throw new InvalidDataException("Director protocol line exceeded limit.");
            text.Append(one[0]);
        }
    }

    public async Task SendAsync(DirectorCommand command, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        await _writeGate.WaitAsync(cancellationToken);
        try
        {
            var writer = _writer ?? throw new InvalidOperationException("Director is not connected.");
            await writer.WriteLineAsync(CommandJson(command).AsMemory(), cancellationToken);
        }
        finally { _writeGate.Release(); }
    }

    private void CloseConnection()
    {
        try { _pipe?.Dispose(); } catch (ObjectDisposedException) { }
        try { _reader?.Dispose(); } catch (ObjectDisposedException) { }
        try { _writer?.Dispose(); } catch (Exception ex) when (ex is ObjectDisposedException or IOException) { }
        _pipe = null;
        _reader = null;
        _writer = null;
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        _listenCts?.Cancel();
        _pipe?.Dispose();
        try
        {
            if (_listener is not null)
            {
                try { await _listener.WaitAsync(cancellationToken); }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception) { /* a listener that ended with an error is still finished */ }
            }
            if (_keepAlive is not null)
                try { await _keepAlive.WaitAsync(TimeSpan.FromSeconds(2), cancellationToken); } catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested) { }
        }
        finally
        {
            // Always reset, so a failed listener never leaves the client stuck as "already connected".
            CloseConnection();
            _listenCts?.Dispose();
            _listenCts = null;
            _listener = null;
            _keepAlive = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await DisconnectAsync();
        _writeGate.Dispose();
    }

    /// <summary>Unset fields are left out rather than sent as null: the game reads commands with Unity's JsonUtility into
    /// plain string and float fields, and a missing field simply keeps its default.</summary>
    internal static string CommandJson(DirectorCommand command) => JsonSerializer.Serialize(
        new { type = "command", kind = command.Kind.ToString(), value = command.Value, number = command.Number },
        new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });
}
