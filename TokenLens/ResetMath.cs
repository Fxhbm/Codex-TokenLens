using System;
using static TokenLens.I18n;

namespace TokenLens;

internal sealed record ResetEstimate(double Refill, double Gain, long Next);

internal static class ResetMath
{
    // A quota week is 168 elapsed hours, even across a daylight-saving transition.
    private const long WeekMs = 7L * 24 * 60 * 60 * 1000;

    public static ResetEstimate Estimate(long now, long reset, double used)
    {
        double elapsed = Math.Clamp((now - (reset - WeekMs)) / (double)WeekMs, 0, 1);
        return new ResetEstimate(used, used - 100 * elapsed, now + WeekMs);
    }

    public static bool TryLocal(DateTime date, int hour, int minute, out long unixMs, out string error)
        => TryWallTime(TimeZoneInfo.Local, date, hour, minute, out unixMs, out error);

    internal static bool TryWallTime(TimeZoneInfo zone, DateTime date, int hour, int minute,
        out long unixMs, out string error)
    {
        unixMs = 0;
        if (hour is < 0 or > 23 || minute is < 0 or > 59)
        {
            error = T("小时应为 0–23，分钟应为 0–59。", "Use 0–23 for hours and 0–59 for minutes.");
            return false;
        }

        // A date picker supplies calendar fields. Never let DateTime.Kind shift the selected day.
        var wall = new DateTime(date.Year, date.Month, date.Day, hour, minute, 0, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(wall))
        {
            error = T("当地时钟会跳过这个时间，请选择其他时刻。", "Clocks skip this local time. Choose another time.");
            return false;
        }
        if (zone.IsAmbiguousTime(wall))
        {
            error = T("当地时钟会两次经过这个时间，请选择其他时刻。", "This local time occurs twice. Choose another time.");
            return false;
        }
        try
        {
            unixMs = new DateTimeOffset(wall, zone.GetUtcOffset(wall)).ToUnixTimeMilliseconds();
            error = string.Empty;
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            error = T("所选日期超出可转换的范围。", "That date is outside the supported range.");
            return false;
        }
    }

    public static string Duration(long milliseconds)
    {
        if (milliseconds <= 0) return T("0 秒", "0s");
        long seconds = 1 + (milliseconds - 1) / 1000;
        if (seconds < 60) return seconds + T(" 秒", "s");
        long minutes = seconds / 60;
        if (minutes < 60) return minutes + T(" 分钟", "m") + (seconds % 60 == 0 ? "" : $" {seconds % 60}" + T(" 秒", "s"));
        long hours = minutes / 60;
        string days = hours >= 24 ? hours / 24 + T(" 天", "d") : "";
        string rest = hours % 24 == 0 ? "" : $" {hours % 24}" + T(" 小时", "h");
        if (minutes % 60 != 0) rest += $" {minutes % 60}" + T(" 分钟", "m");
        return (days + rest).TrimStart();
    }
}
