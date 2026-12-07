using VRAIDetector.GameIntegration;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

/// <summary>Games open as a 1280×720 window, so the app stays visible beside the game during play.</summary>
public sealed class WindowedLaunchTests
{
    [Fact]
    public void Unity_games_are_asked_for_a_stream_sized_window()
    {
        Assert.Equal(["-screen-fullscreen", "0", "-screen-width", "1280", "-screen-height", "720"], GameLaunchService.WindowedArguments);
    }
}
