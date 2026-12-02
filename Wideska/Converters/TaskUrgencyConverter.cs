using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Wideska.Converters;

public sealed class TaskUrgencyConverter : IMultiValueConverter
{
    private static readonly SolidColorBrush Quiet = Brush(Color.FromArgb(24, 20, 33, 42));
    private static readonly SolidColorBrush Overdue = Brush(Color.FromRgb(142, 32, 59));
    private static readonly SolidColorBrush Ink = Brush(Color.FromRgb(20, 33, 42));
    private static readonly SolidColorBrush[] Due = Enumerable.Range(0, 49).Select(hour =>
    {
        var from = hour > 24 ? Color.FromRgb(255, 202, 114) : Color.FromRgb(255, 115, 133);
        var to = hour > 24 ? Color.FromRgb(255, 228, 178) : Color.FromRgb(255, 202, 114);
        double progress = (hour > 24 ? hour - 24 : hour) / 24d;
        return Brush(Color.FromRgb((byte)(from.R + (to.R - from.R) * progress),
            (byte)(from.G + (to.G - from.G) * progress), (byte)(from.B + (to.B - from.B) * progress)));
    }).ToArray();
    private static SolidColorBrush Brush(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var remaining = values.Length >= 2 && values[0] is DateTimeOffset deadline && values[1] is DateTimeOffset now
            ? deadline - now : TimeSpan.MaxValue;
        bool overdue = remaining <= TimeSpan.Zero;
        if (parameter as string == "Foreground") return overdue ? Brushes.White : Ink;
        return overdue ? Overdue : remaining.TotalHours > 48 ? Quiet : Due[Math.Clamp((int)Math.Ceiling(remaining.TotalHours), 0, 48)];
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
