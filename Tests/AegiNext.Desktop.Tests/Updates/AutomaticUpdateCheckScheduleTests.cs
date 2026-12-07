using AegiNext.Desktop.Updates;

namespace AegiNext.Desktop.Tests.Updates;

public sealed class AutomaticUpdateCheckScheduleTests
{
    [Fact]
    public async Task IndependentInstancesShareOneReservationUntilLocalMidnight()
    {
        using var directory = new TemporaryWorkbenchDirectory();
        var clock = new ManualPlaybackTimeProvider();
        var beforeMidnight = new DateTime(2026, 12, 7, 23, 59, 0);
        clock.Advance(TimeZoneInfo.ConvertTimeToUtc(beforeMidnight, clock.LocalTimeZone) - DateTime.UnixEpoch);

        var attempts = Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => new AutomaticUpdateCheckSchedule(directory.Path, clock).TryReserveToday()));

        Assert.Single(await Task.WhenAll(attempts), reserved => reserved);
        Assert.False(new AutomaticUpdateCheckSchedule(directory.Path, clock).TryReserveToday());

        clock.Advance(TimeSpan.FromMinutes(2));

        Assert.True(new AutomaticUpdateCheckSchedule(directory.Path, clock).TryReserveToday());
        Assert.False(new AutomaticUpdateCheckSchedule(directory.Path, clock).TryReserveToday());
    }
}
