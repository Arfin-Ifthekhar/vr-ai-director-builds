using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public async Task AuthenticatesReceivesActualTelemetryAndSendsCommand()
    {
        var name = "vd-" + Guid.NewGuid().ToString("N")[..8];
        var token = new string('A', 64);
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            var hello = JsonDocument.Parse((await reader.ReadLineAsync())!);
            Assert.Equal("hello", hello.RootElement.GetProperty("type").GetString());
            Assert.Equal(token, hello.RootElement.GetProperty("token").GetString());
            await writer.WriteLineAsync("{\"type\":\"hello_ack\",\"accepted\":true}");
            await writer.WriteLineAsync("{\"type\":\"telemetry\",\"data\":{\"Connected\":true,\"Ready\":true,\"Scene\":\"Arena\",\"Shot\":\"Wide\",\"Style\":\"Balanced\",\"FrameId\":7,\"ProgramFps\":30.0,\"Width\":1280,\"Height\":720,\"LocalLatencyMs\":123.0,\"Warning\":null}}");
            var command = JsonDocument.Parse((await reader.ReadLineAsync())!);
            Assert.Equal("LockShot", command.RootElement.GetProperty("kind").GetString());
            Assert.Equal("Wide", command.RootElement.GetProperty("value").GetString());
        });
        await using var client = new DirectorPipeClient();
        var received = new TaskCompletionSource<DirectorTelemetry>(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TelemetryChanged += (_, telemetry) => { if (telemetry.Ready) received.TrySetResult(telemetry); };
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await client.ConnectAsync(new GameSession(1, name, token, game));
        var actual = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(7, actual.FrameId);
        Assert.Null(actual.LocalLatencyMs);
        await client.SendAsync(new(DirectorCommandKind.LockShot, "Wide"));
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RejectedHandshakeNeverReportsReady()
    {
        var name = "vd-" + Guid.NewGuid().ToString("N")[..8];
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await reader.ReadLineAsync();
            await writer.WriteLineAsync("{\"type\":\"hello_ack\",\"accepted\":false}");
        });
        await using var client = new DirectorPipeClient();
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => client.ConnectAsync(new GameSession(1, name, new string('B', 64), game)));
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task RejectsOversizedHandshakeBeforeReadingWholeLine()
    {
        var name = "vd-" + Guid.NewGuid().ToString("N")[..8];
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await reader.ReadLineAsync();
            try { await writer.WriteLineAsync(new string('X', 10_000)); }
            catch (IOException) { }
            try { writer.Dispose(); } catch (IOException) { }
        });
        await using var client = new DirectorPipeClient();
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await Assert.ThrowsAsync<InvalidDataException>(() => client.ConnectAsync(new GameSession(1, name, new string('B', 64), game)));
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task ReauthenticatesAfterPipeRestart()
    {
        var name = "vd-" + Guid.NewGuid().ToString("N")[..8];
        var token = new string('C', 64);
        async Task ServeOnce(long frameId)
        {
            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            var hello = JsonDocument.Parse((await reader.ReadLineAsync())!);
            Assert.Equal(token, hello.RootElement.GetProperty("token").GetString());
            await writer.WriteLineAsync("{\"type\":\"hello_ack\",\"accepted\":true}");
            await writer.WriteLineAsync($"{{\"type\":\"telemetry\",\"data\":{{\"Connected\":true,\"Ready\":true,\"Scene\":\"Arena\",\"Shot\":\"Wide\",\"Style\":\"Balanced\",\"FrameId\":{frameId},\"ProgramFps\":30,\"Width\":1280,\"Height\":720}}}}");
            await Task.Delay(100);
        }
        var first = ServeOnce(1);
        await using var client = new DirectorPipeClient();
        var secondReceived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TelemetryChanged += (_, telemetry) => { if (telemetry.FrameId == 2) secondReceived.TrySetResult(); };
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await client.ConnectAsync(new GameSession(1, name, token, game));
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        var second = ServeOnce(2);
        await secondReceived.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [InlineData("{\"type\":5}")]
    [InlineData("[1,2,3]")]
    [InlineData("{\"type\":\"telemetry\",\"data\":\"not an object\"}")]
    public async Task MalformedTelemetryDropsConnectionAndRecovers(string malformed)
    {
        var name = "vd-" + Guid.NewGuid().ToString("N")[..8];
        var token = new string('D', 64);
        async Task Serve(string firstLine, long frameId)
        {
            using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await reader.ReadLineAsync();
            await writer.WriteLineAsync("{\"type\":\"hello_ack\",\"accepted\":true}");
            await writer.WriteLineAsync(firstLine);
            await writer.WriteLineAsync($"{{\"type\":\"telemetry\",\"data\":{{\"Connected\":true,\"Ready\":true,\"Scene\":\"Arena\",\"Shot\":\"Wide\",\"Style\":\"Balanced\",\"FrameId\":{frameId},\"ProgramFps\":30,\"Width\":1280,\"Height\":720}}}}");
            await Task.Delay(200);
        }
        var first = Serve(malformed, 1);
        await using var client = new DirectorPipeClient();
        var disconnected = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var recovered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.TelemetryChanged += (_, telemetry) =>
        {
            if (!telemetry.Connected) disconnected.TrySetResult();
            if (telemetry.FrameId == 2) recovered.TrySetResult();
        };
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await client.ConnectAsync(new GameSession(1, name, token, game));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await first.WaitAsync(TimeSpan.FromSeconds(5));
        var second = Serve("{\"type\":\"noop\"}", 2);
        await recovered.Task.WaitAsync(TimeSpan.FromSeconds(10));
        await second.WaitAsync(TimeSpan.FromSeconds(5));
        await client.DisconnectAsync().WaitAsync(TimeSpan.FromSeconds(5));
    }
}
