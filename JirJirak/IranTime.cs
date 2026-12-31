namespace JirJirak;

internal static class IranTime
{
    internal static readonly TimeZoneInfo Zone = Resolve(TimeZoneInfo.FindSystemTimeZoneById);

    internal static TimeZoneInfo Resolve(Func<string, TimeZoneInfo> find)
    {
        foreach (var id in new[] { "Iran Standard Time", "Asia/Tehran" })
        {
            try { return find(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }

        // Iran has used UTC+03:30 year-round since 2023. Keep current scheduling
        // and log rotation available even on hosts without time-zone data.
        return TimeZoneInfo.CreateCustomTimeZone("Iran fallback", TimeSpan.FromMinutes(210), "Iran", "Iran");
    }
}
