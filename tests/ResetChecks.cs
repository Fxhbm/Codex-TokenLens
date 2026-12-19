using System;

namespace TokenLens;

internal static class ResetChecks
{
    public static void Run(Action<bool, string> verify)
    {
        const long day = 86_400_000L;
        const long week = 7 * day;
        long start = new DateTimeOffset(2025, 1, 6, 14, 15, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
        long reset = start + week;
        void Check(long offset, double used, double gain, string label)
        {
            var estimate = ResetMath.Estimate(start + offset, reset, used);
            verify(estimate.Refill == used && Math.Abs(estimate.Gain - gain) < 1e-8 &&
                   estimate.Next == start + offset + week, label);
        }

        Check(day, 100, 85.7142857143, "reset after 1 day at 100%");
        Check(2 * day, 100, 71.4285714286, "reset after 2 days at 100%");
        Check(3 * day, 100, 57.1428571429, "reset after 3 days at 100%");
        Check(5 * day, 100, 28.5714285714, "reset after 5 days at 100%");
        Check(6 * day, 100, 14.2857142857, "reset after 6 days at 100%");
        Check(6 * day, 50, -35.7142857143, "negative gain is preserved at 50% after 6 days");
        Check(week / 2, 50, 0, "half a week at 50% breaks even");
        Check(-day, 75, 75, "elapsed share clamps before the start");
        Check(0, 25, 25, "start of the cycle");
        Check(week, 100, 0, "end of the cycle");
        Check(week + day, 0, -100, "elapsed share clamps after the end");

        var date = new DateTime(2025, 1, 15, 22, 18, 12, DateTimeKind.Utc);
        var wall = new DateTime(2025, 1, 15, 12, 34, 0, DateTimeKind.Unspecified);
        var expected = new DateTimeOffset(TimeZoneInfo.ConvertTimeToUtc(wall, TimeZoneInfo.Local));
        verify(ResetMath.TryLocal(date, 12, 34, out var ms, out var error) &&
               ms == expected.ToUnixTimeMilliseconds() && error.Length == 0,
               "chosen calendar day and clock fields interpreted in the local zone");
        foreach (var (h, m) in new[] { (-1, 0), (24, 0), (0, -1), (0, 60) })
            verify(!ResetMath.TryLocal(date, h, m, out ms, out error) && ms == 0 && error.Length > 0,
                   $"invalid clock fields {h}, {m}");

        // Fixed transitions exercise both failure paths even on a host that never observes DST.
        var two = new DateTime(1, 1, 1, 2, 0, 0);
        var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(
            new DateTime(2025, 1, 1), new DateTime(2025, 12, 31), TimeSpan.FromHours(1),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(two, 3, 9),
            TimeZoneInfo.TransitionTime.CreateFixedDateRule(two, 11, 2));
        var zone = TimeZoneInfo.CreateCustomTimeZone("Test", TimeSpan.FromHours(-5),
            "Test", "Standard", "Daylight", new[] { rule });
        verify(!ResetMath.TryWallTime(zone, new DateTime(2025, 3, 9), 2, 30, out ms, out error) &&
               ms == 0 && error.Length > 0, "nonexistent spring clock time");
        verify(!ResetMath.TryWallTime(zone, new DateTime(2025, 11, 2), 1, 30, out ms, out error) &&
               ms == 0 && error.Length > 0, "ambiguous autumn clock time");
        verify(ResetMath.TryWallTime(zone, new DateTime(2025, 3, 9), 3, 0, out ms, out error) &&
               ms == new DateTimeOffset(2025, 3, 9, 7, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds(),
               "first valid minute after the spring gap uses the daylight offset");

        verify(ResetMath.Duration(-1) == "0 秒" && ResetMath.Duration(0) == "0 秒" &&
               ResetMath.Duration(1) == "1 秒", "duration near zero");
        verify(ResetMath.Duration(61_000) == "1 分钟 1 秒" && ResetMath.Duration(week) == "7 天" &&
               ResetMath.Duration(day + 3_660_000) == "1 天 1 小时 1 分钟", "readable durations");
    }
}
