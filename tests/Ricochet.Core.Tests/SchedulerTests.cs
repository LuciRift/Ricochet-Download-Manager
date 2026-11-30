using Ricochet.Core.Infrastructure;
using Ricochet.Core.Model;

namespace Ricochet.Core.Tests;

public sealed class SchedulerTests
{
    private static readonly DateTime Monday = new(2026, 11, 30);

    [Fact]
    public void Disabled_schedule_is_always_open() =>
        Assert.True(Scheduler.IsOpen(new ScheduleSettings { Enabled = false }, Monday.AddHours(12)));

    [Fact]
    public void Daytime_window()
    {
        var s = new ScheduleSettings { Enabled = true, Start = TimeSpan.FromHours(9), Stop = TimeSpan.FromHours(17) };
        Assert.False(Scheduler.IsOpen(s, Monday.AddHours(8.9)));
        Assert.True(Scheduler.IsOpen(s, Monday.AddHours(9)));
        Assert.False(Scheduler.IsOpen(s, Monday.AddHours(17)));
    }

    [Fact]
    public void Overnight_window_belongs_to_the_day_it_starts()
    {
        var s = new ScheduleSettings { Enabled = true, Days = [DayOfWeek.Monday], Start = TimeSpan.FromHours(23), Stop = TimeSpan.FromHours(7) };
        Assert.True(Scheduler.IsOpen(s, Monday.AddHours(23.5)));
        Assert.True(Scheduler.IsOpen(s, Monday.AddDays(1).AddHours(3)));   // Tuesday 03:00
        Assert.False(Scheduler.IsOpen(s, Monday.AddHours(3)));             // Monday 03:00 is Sunday's night
        Assert.False(Scheduler.IsOpen(s, Monday.AddHours(12)));
    }

    [Fact]
    public void Next_opening_skips_days_off()
    {
        var s = new ScheduleSettings { Enabled = true, Days = [DayOfWeek.Wednesday], Start = TimeSpan.FromHours(2), Stop = TimeSpan.FromHours(6) };
        Assert.Equal(Monday.AddDays(2).AddHours(2), Scheduler.NextOpening(s, Monday.AddHours(10)));
    }
}
