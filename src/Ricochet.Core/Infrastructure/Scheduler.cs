using Ricochet.Core.Model;

namespace Ricochet.Core.Infrastructure;

/// <summary>Whether the queue is allowed to run at a given moment.</summary>
public static class Scheduler
{
    public static bool IsOpen(ScheduleSettings schedule, DateTime now)
    {
        if (!schedule.Enabled) return true;
        var time = now.TimeOfDay;

        if (schedule.Start == schedule.Stop) return schedule.Days.Contains(now.DayOfWeek);

        if (schedule.Start < schedule.Stop)
        {
            return schedule.Days.Contains(now.DayOfWeek) && time >= schedule.Start && time < schedule.Stop;
        }

        // Overnight: 23:00 to 07:00 belongs to the day it started on.
        if (time >= schedule.Start) return schedule.Days.Contains(now.DayOfWeek);
        if (time < schedule.Stop) return schedule.Days.Contains(now.AddDays(-1).DayOfWeek);
        return false;
    }

    /// <summary>When the window next opens, for the scheduler page.</summary>
    public static DateTime? NextOpening(ScheduleSettings schedule, DateTime now)
    {
        if (!schedule.Enabled || schedule.Days.Count == 0) return null;
        for (var day = 0; day <= 7; day++)
        {
            var date = now.Date.AddDays(day);
            if (!schedule.Days.Contains(date.DayOfWeek)) continue;
            var start = date + schedule.Start;
            if (start > now) return start;
        }
        return null;
    }
}
