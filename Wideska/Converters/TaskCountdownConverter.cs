using System.Globalization;
using System.Windows.Data;
using Wideska.Services;

namespace Wideska.Converters;

public sealed class TaskCountdownConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not DateTimeOffset deadline || values[1] is not DateTimeOffset now) return "";
        var remaining = deadline - now;
        var duration = remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        if (duration >= TimeSpan.FromHours(72))
        {
            int days = (int)Math.Ceiling(duration.TotalDays);
            string label = days % 100 is >= 11 and <= 14 ? "days" : (days % 10) switch
            {
                1 => "days (one)",
                >= 2 and <= 4 => "days (few)",
                _ => "days"
            };
            return string.Create(CultureInfo.InvariantCulture, $"{days} {AppLocalization.Text(label)}");
        }
        return string.Create(CultureInfo.InvariantCulture, $"{duration.Ticks / TimeSpan.TicksPerHour:00}:{duration.Minutes:00}:{duration.Seconds:00}");
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
