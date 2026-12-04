using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Wideska.ViewModels;

namespace Wideska.Controls;

public sealed partial class DayTimeline
{
    private sealed record ResizeGesture(EventItem Item, Rect Bounds, DateTime Day);
    private ResizeGesture? eventResize;
    private double resizeEndMinute;
    internal Func<EventItem, DateTime, bool>? CanResizeEvent { get; set; }
    internal event Action<EventItem, DateTime>? EventResizeRequested;
    private Point TimelinePosition(Point point)
    {
        point.Y += DisplayedVerticalOffset - (scrollOwner?.VerticalOffset ?? 0);
        return point;
    }
    private DateTime DayAt(double x)
    {
        var days = Days?.ToArray() ?? [];
        if (days.Length == 0) return default;
        double width = (ActualWidth - TimeGutterWidth) / days.Length;
        return days[Math.Clamp((int)((x - TimeGutterWidth) / Math.Max(1, width)), 0, days.Length - 1)].Date.Date;
    }
    private bool IsResizeHandle(Point point, EventItem? item, Rect bounds) => item is { AllDay: false, EventId.Length: > 0 }
        && TimelinePosition(point).Y >= DisplayedVerticalOffset + headerHeight
        && bounds.Contains(TimelinePosition(point)) && bounds.Bottom - TimelinePosition(point).Y <= Math.Min(6, bounds.Height / 3)
        && CanResizeEvent?.Invoke(item, DayAt(bounds.Left)) != false;
    internal bool TryBeginEventResize(Point point)
    {
        var hit = ItemAt(point);
        if (!IsResizeHandle(point, hit.Event, hit.Bounds)) return false;
        var gesture = new ResizeGesture(hit.Event!, hit.Bounds, DayAt(hit.Bounds.Left));
        resizeEndMinute = hit.Event!.EndMinute;
        if (!CaptureMouse()) return false;
        eventResize = gesture;
        eventDragConsumed = true;
        ClearHover(); Cursor = Cursors.SizeNS;
        DrawEventResizePreview(gesture);
        InvalidateVisual();
        return true;
    }
    internal double ResizeEndMinuteAt(EventItem item, Point point)
    {
        double height = ActualHeight - headerHeight - TimelineBottomPadding;
        double minutes = (TimelinePosition(point).Y - headerHeight) / Math.Max(1, height) * 1440;
        double snapped = Math.Round(minutes / 15, MidpointRounding.AwayFromZero) * 15;
        return Math.Clamp(snapped, Math.Min(1440, item.StartMinute + 15), 1440);
    }
    internal void UpdateEventResize(Point point)
    {
        if (eventResize is not { } resize) return;
        Cursor = Cursors.SizeNS;
        double end = ResizeEndMinuteAt(resize.Item, point);
        if (end == resizeEndMinute) return;
        resizeEndMinute = end;
        DrawEventResizePreview(resize);
    }
    private void DrawEventResizePreview(ResizeGesture resize)
    {
        double height = (resizeEndMinute - resize.Item.StartMinute) / 1440 * (ActualHeight - headerHeight - TimelineBottomPadding);
        var bounds = new Rect(resize.Bounds.X, resize.Bounds.Y, resize.Bounds.Width, Math.Max(2, height - 4));
        schedulingBounds = bounds;
        using var drawing = schedulingPreview.RenderOpen();
        drawing.PushClip(new RectangleGeometry(bounds));
        drawing.DrawRoundedRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(resize.Item.Color)), new Pen(AccentBrush, 2), bounds, 7, 7);
        var text = new FormattedText(resize.Item.Title + "\n" + TimeSpan.FromMinutes(resize.Item.StartMinute).ToString(@"hh\:mm")
            + " – " + (resizeEndMinute == 1440 ? "00:00" : TimeSpan.FromMinutes(resizeEndMinute).ToString(@"hh\:mm")), CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, Converters.EventColorConverter.TextBrush((Color)ColorConverter.ConvertFromString(resize.Item.Color)), VisualTreeHelper.GetDpi(this).PixelsPerDip)
            { MaxTextWidth = Math.Max(1, bounds.Width - 16), MaxTextHeight = Math.Max(1, bounds.Height - 8), Trimming = TextTrimming.CharacterEllipsis };
        drawing.DrawText(text, new Point(bounds.Left + 8, bounds.Top + 4));
        drawing.Pop();
    }
    internal bool FinishEventResize(bool commit)
    {
        if (eventResize is not { } resize) return false;
        eventResize = null;
        ShowSchedulingPreview(Rect.Empty);
        InvalidateVisual();
        ReleaseMouseCapture(); Cursor = Cursors.Arrow;
        if (commit && resizeEndMinute != resize.Item.EndMinute)
            EventResizeRequested?.Invoke(resize.Item, resize.Day.AddMinutes(resizeEndMinute));
        return true;
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        FinishEventResize(false);
        base.OnLostMouseCapture(e);
    }
    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && FinishEventResize(false)) e.Handled = true;
        base.OnPreviewKeyDown(e);
    }
}
