using System.Windows;
using System.Windows.Media;

namespace Wideska.Controls;

public sealed partial class DayTimeline
{
    private readonly DrawingVisual schedulingPreview = new();
    private Rect schedulingBounds = Rect.Empty;
    internal bool TryGetDropSlot(Point point, out DateTime localTime, out Rect bounds, double durationMinutes = 60)
    {
        localTime = default; bounds = Rect.Empty;
        var days = Days?.ToArray() ?? [];
        double bodyHeight = ActualHeight - headerHeight - TimelineBottomPadding;
        if (days.Length == 0 || bodyHeight <= 0 || ActualWidth <= TimeGutterWidth || point.X < TimeGutterWidth || point.X >= ActualWidth) return false;
        if (scrollOwner is { ViewportHeight: > 0 } viewer && (point.Y - viewer.VerticalOffset < 0 || point.Y - viewer.VerticalOffset >= viewer.ViewportHeight
            || point.X - viewer.HorizontalOffset < 0 || point.X - viewer.HorizontalOffset >= viewer.ViewportWidth)) return false;
        point.Y += DisplayedVerticalOffset - (scrollOwner?.VerticalOffset ?? 0);
        if (point.Y < DisplayedVerticalOffset + headerHeight || point.Y >= ActualHeight - TimelineBottomPadding) return false;
        double columnWidth = (ActualWidth - TimeGutterWidth) / days.Length;
        int column = Math.Clamp((int)((point.X - TimeGutterWidth) / columnWidth), 0, days.Length - 1);
        int minutes = Math.Clamp((int)Math.Floor((point.Y - headerHeight) / bodyHeight * 1440 / 60) * 60, 0, 1380);
        localTime = days[column].Date.Date.AddMinutes(minutes);
        bounds = new Rect(TimeGutterWidth + column * columnWidth, headerHeight + minutes / 1440d * bodyHeight, columnWidth,
            Math.Min(Math.Max(1, durationMinutes), 1440 - minutes) / 1440 * bodyHeight);
        return true;
    }
    internal void ShowSchedulingPreview(Rect bounds)
    {
        if (bounds == schedulingBounds) return;
        schedulingBounds = bounds;
        using var drawing = schedulingPreview.RenderOpen();
        if (bounds.IsEmpty) return;
        drawing.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(90, 101, 201, 239)), new Pen(AccentBrush, 2),
            new Rect(bounds.X + 2, bounds.Y + 1, Math.Max(0, bounds.Width - 4), Math.Max(0, bounds.Height - 2)), 6, 6);
    }
}
