using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

/// <summary>On Windows a game whose link waits for a command on a synchronous pipe can't send telemetry until something
/// arrives. The app pings a silent game, and the ping is not a command, so every game link ignores it.</summary>
public sealed class KeepAliveTests
{
    [Fact]
    public async Task A_silent_game_receives_pings_that_are_not_commands()
    {
        var name = "vd-ka-" + Guid.NewGuid().ToString("N")[..8];
        var token = new string('A', 64);
        using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        var received = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        var serverTask = Task.Run(async () =>
        {
            await server.WaitForConnectionAsync();
            using var reader = new StreamReader(server, Encoding.UTF8, leaveOpen: true);
            using var writer = new StreamWriter(server, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
            await reader.ReadLineAsync();
            await writer.WriteLineAsync("{\"type\":\"hello_ack\",\"accepted\":true}");
            received.TrySetResult((await reader.ReadLineAsync())!); // the game sends nothing: the next line is the app's ping
        });
        await using var client = new DirectorPipeClient { KeepAliveAfter = TimeSpan.FromMilliseconds(100) };
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        await client.ConnectAsync(new GameSession(1, name, token, game));
        var line = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var json = JsonDocument.Parse(line);
        Assert.Equal("ping", json.RootElement.GetProperty("type").GetString());
        Assert.NotEqual("command", json.RootElement.GetProperty("type").GetString());
        await client.DisconnectAsync();
        await serverTask.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
