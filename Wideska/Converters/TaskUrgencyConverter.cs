using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace Wideska.Converters;

public sealed class TaskUrgencyConverter : IMultiValueConverter
{
    private readonly Dictionary<Color, SolidColorBrush[]> palettes = [];
    private SolidColorBrush[] Palette(Color source)
    {
        if (palettes.TryGetValue(source, out var cached)) return cached;
        if (palettes.Count >= 16) palettes.Clear();
        var brushes = Enumerable.Range(0, 51).Select(index =>
        {
            double factor = index == 0 ? .35 : index == 50 ? .9 : .65 + .22 * (index - 1) / 48;
            var brush = new SolidColorBrush(Color.FromRgb((byte)(source.R * factor), (byte)(source.G * factor), (byte)(source.B * factor)));
            brush.Freeze();
            return brush;
        }).ToArray();
        palettes[source] = brushes;
        return brushes;
    }
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        var remaining = values.Length >= 2 && values[0] is DateTimeOffset deadline && values[1] is DateTimeOffset now
            ? deadline - now : TimeSpan.MaxValue;
        Color source = Color.FromRgb(148, 191, 255);
        if (values.Length > 2 && values[2] is string color)
        {
            try { source = (Color)ColorConverter.ConvertFromString(color); }
            catch (Exception ex) when (ex is FormatException or NotSupportedException or ArgumentException) { }
        }
        int index = remaining <= TimeSpan.Zero ? 0 : remaining.TotalHours > 48 ? 50 : Math.Clamp((int)Math.Ceiling(remaining.TotalHours), 1, 48) + 1;
        var background = Palette(source)[index];
        return parameter as string == "Foreground" ? EventColorConverter.TextBrush(background.Color) : background;
    }
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}