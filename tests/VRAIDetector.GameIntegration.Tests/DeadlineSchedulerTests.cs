using VRAIDetector.UnityDirector;
using Xunit;

namespace VRAIDetector.GameIntegration.Tests;

public sealed class DeadlineSchedulerTests
{
    [Theory]
    [InlineData(90, 30)]
    [InlineData(72, 30)]
    [InlineData(24, 24)]
    public void UsesPhaseLockedThirtyHertzDeadlines(int gameFramesPerSecond, int expectedProgramFrames)
    {
        var schedule = new DeadlineScheduler(30);
        var renders = 0;
        for (var frame = 0; frame < gameFramesPerSecond; frame++)
            if (schedule.Due((double)frame / gameFramesPerSecond)) renders++;
        Assert.Equal(expectedProgramFrames, renders);
    }

    [Fact]
    public void SkipsMissedDeadlinesAfterHitchWithoutBursting()
    {
        var schedule = new DeadlineScheduler(30);
        Assert.True(schedule.Due(0));
        Assert.True(schedule.Due(2.0));
        Assert.False(schedule.Due(2.001));
        Assert.False(schedule.Due(2.02));
        Assert.True(schedule.Due(2.034));
    }
}
