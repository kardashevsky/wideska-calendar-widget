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
        bool overdue = remaining < TimeSpan.Zero;
        var duration = remaining.Duration();
        string time = duration.TotalDays >= 1 ? $"{(int)duration.TotalDays}{AppLocalization.Text("d")} {duration.Hours:00}{AppLocalization.Text("h")}"
            : $"{(int)duration.TotalHours:00}:{duration.Minutes:00}";
        return overdue ? "−" + time : time;
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
