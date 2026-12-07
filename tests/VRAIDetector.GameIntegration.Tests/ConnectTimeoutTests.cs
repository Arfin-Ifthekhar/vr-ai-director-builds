using VRAIDetector.Core;
using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

/// <summary>A game whose director never opens its pipe: the app's own time limit is an error the player is told
/// about, not a silent cancel (which left the app stuck on "Launching" without capturing the game, 2026-11-20).</summary>
public sealed class ConnectTimeoutTests
{
    [Fact]
    public async Task A_game_that_never_answers_times_out_with_an_error()
    {
        await using var client = new DirectorPipeClient { ConnectTimeout = TimeSpan.FromMilliseconds(300) };
        var game = new PreparedGame("test", "Test", "/tmp/test", "/tmp/test/Game.exe", "test", DateTimeOffset.UtcNow);
        var error = await Assert.ThrowsAsync<TimeoutException>(() => client.ConnectAsync(new GameSession(1, "vd-none-" + Guid.NewGuid().ToString("N")[..8], new string('A', 64), game)));
        Assert.Contains("didn't answer", error.Message);
    }

    [Fact]
    public void The_first_connection_waits_long_enough_for_a_VR_game_to_start()
        => Assert.True(new DirectorPipeClient().ConnectTimeout >= TimeSpan.FromSeconds(60));
}
