using Wideska.Models;

namespace Wideska.Services;

public static class CalendarTime
{
    public static TimeZoneInfo Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return TimeZoneInfo.Local;
        try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            if (TimeZoneInfo.TryConvertIanaIdToWindowsId(id, out var windows)) return TimeZoneInfo.FindSystemTimeZoneById(windows);
            return TimeZoneInfo.Local;
        }
    }
    public static DateTime Local(DateTimeOffset instant, string? id) => TimeZoneInfo.ConvertTime(instant, Resolve(id)).DateTime;
    public static string OffsetLabel(DateTimeOffset instant, string? id)
    {
        var offset = TimeZoneInfo.ConvertTime(instant, Resolve(id)).Offset;
        if (offset == TimeSpan.Zero) return "UTC";
        var absolute = offset.Duration();
        string hours = absolute.Hours.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string minutes = absolute.Minutes == 0 ? "" : ":" + absolute.Minutes.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
        return "UTC" + (offset < TimeSpan.Zero ? "-" : "+") + hours + minutes;
    }
    public static double? IndicatorMinutes(DateTime day, DateTimeOffset now, string? id)
    {
        var local = Local(now, id);
        return day.Date == local.Date ? local.Hour * 60 + local.Minute : null;
    }
    public static DateTimeOffset Midnight(DateTime date, string? id)
    {
        var zone = Resolve(id); var local = DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(30);
        return new(local, zone.GetUtcOffset(local));
    }
    public static DateTimeOffset FromLocal(DateTime value, string? id)
    {
        var zone = Resolve(id);
        var local = DateTime.SpecifyKind(value, DateTimeKind.Unspecified);
        if (zone.IsInvalidTime(local)) throw new InvalidOperationException("This slot does not exist because of a daylight-saving time change.");
        return new(local, zone.GetUtcOffset(local));
    }
}

