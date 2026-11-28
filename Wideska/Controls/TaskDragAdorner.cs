using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;

namespace Wideska.Controls;

internal sealed class TaskDragAdorner : Adorner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPoint point);
    private readonly ImageSource image;
    private readonly Size size;
    private readonly Point grabOffset;
    private Point position;
    private static readonly DependencyProperty LiftProperty = DependencyProperty.Register("Lift", typeof(double), typeof(TaskDragAdorner), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));

    public TaskDragAdorner(UIElement surface, FrameworkElement card, Point grabOffset) : base(surface)
    {
        IsHitTestVisible = false;
        this.grabOffset = grabOffset;
        size = new(card.ActualWidth, card.ActualHeight);
        var dpi = VisualTreeHelper.GetDpi(card);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(card);
        bitmap.Freeze();
        image = bitmap;
    }
    public void UpdatePosition()
    {
        if (!GetCursorPos(out var cursor)) return;
        var point = AdornedElement.PointFromScreen(new(cursor.X, cursor.Y));
        var next = new Point(point.X - grabOffset.X, point.Y - grabOffset.Y);
        if (next == position) return;
        position = next;
        InvalidateVisual();
    }
    public void Lift()
    {
        if (SystemParameters.ClientAreaAnimation)
            BeginAnimation(LiftProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    protected override void OnRender(DrawingContext drawingContext)
    {
        double lift = (double)GetValue(LiftProperty);
        var anchor = new Point(position.X + grabOffset.X, position.Y + grabOffset.Y);
        drawingContext.PushTransform(new ScaleTransform(1 + .025 * lift, 1 + .025 * lift, anchor.X, anchor.Y));
        drawingContext.PushTransform(new RotateTransform(-1.1 * lift, anchor.X, anchor.Y));
        drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(35 * lift), 0, 0, 0)), null,
            new Rect(position.X + 3, position.Y + 6, size.Width, size.Height), 10, 10);
        drawingContext.PushOpacity(.94);
        drawingContext.DrawImage(image, new Rect(position, size));
        drawingContext.Pop();
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
