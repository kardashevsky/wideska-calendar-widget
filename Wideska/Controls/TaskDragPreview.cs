using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using System.Windows.Controls;

namespace Wideska.Controls;

internal sealed class TaskDragPreview : FrameworkElement, IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool EnableWindow(IntPtr window, bool enabled);
    private readonly ImageSource image;
    private readonly SolidColorBrush backgroundBrush;
    private readonly Color sourceColor;
    private readonly double cornerRadius;
    private Color targetColor;
    internal static TaskDragPreview? Active { get; private set; }
    private readonly Size size;
    private Point position;
    private Popup? popup;
    private IntPtr popupHandle;
    private readonly Size physicalSize;
    private readonly Vector physicalGrab;
    private Size renderSize;
    private Point renderGrab;
    private static readonly DependencyProperty LiftProperty = DependencyProperty.Register("Lift", typeof(double), typeof(TaskDragPreview), new FrameworkPropertyMetadata(1d, FrameworkPropertyMetadataOptions.AffectsRender));
    private static readonly Pen Outline = CreateOutline();
    private static Pen CreateOutline()
    {
        var pen = new Pen(new SolidColorBrush(Color.FromArgb(215, 12, 25, 35)), 1.5);
        pen.Freeze();
        return pen;
    }

    public TaskDragPreview(FrameworkElement card, Point grabOffset)
    {
        IsHitTestVisible = false;
        size = new(card.ActualWidth, card.ActualHeight);
        var border = card as Border;
        sourceColor = (border?.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
        targetColor = sourceColor;
        backgroundBrush = new SolidColorBrush(sourceColor);
        cornerRadius = border?.CornerRadius.TopLeft ?? 0;
        renderSize = size;
        renderGrab = grabOffset;
        var originalTransform = card.RenderTransform;
        try
        {
            // Capture local content without the live hover transform or its visual offset.
            card.SetCurrentValue(RenderTransformProperty, Transform.Identity);
            var origin = card.PointToScreen(new Point());
            var bottomRight = card.PointToScreen(new Point(size.Width, size.Height));
            physicalSize = new(Math.Abs(bottomRight.X - origin.X), Math.Abs(bottomRight.Y - origin.Y));
            physicalGrab = card.PointToScreen(grabOffset) - origin;
            image = CaptureForegroundSnapshot(card);
        }
        finally { card.SetCurrentValue(RenderTransformProperty, originalTransform); }
        UpdateGeometry();
    }
    public TaskDragPreview(FrameworkElement host, string title, string color, Size eventSize, Point grabOffset)
    {
        IsHitTestVisible = false;
        size = new Size(Math.Max(1, eventSize.Width), Math.Max(1, eventSize.Height)); renderSize = size; renderGrab = grabOffset;
        var dpi = VisualTreeHelper.GetDpi(host);
        physicalSize = new Size(size.Width * dpi.DpiScaleX, size.Height * dpi.DpiScaleY);
        physicalGrab = new Vector(grabOffset.X * dpi.DpiScaleX, grabOffset.Y * dpi.DpiScaleY);
        sourceColor = (Color)ColorConverter.ConvertFromString(color);
        targetColor = sourceColor; backgroundBrush = new SolidColorBrush(sourceColor); cornerRadius = 8;
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            var text = new FormattedText(title, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface("Segoe UI"), 13, Brushes.Black, dpi.PixelsPerDip) { MaxTextWidth = Math.Max(1, size.Width - 24), MaxTextHeight = Math.Max(1, size.Height - 16), Trimming = TextTrimming.CharacterEllipsis };
            context.DrawText(text, new Point(12, 8));
        }
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(size.Width * dpi.DpiScaleX)), Math.Max(1, (int)Math.Ceiling(size.Height * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32); bitmap.Render(drawing); bitmap.Freeze(); image = bitmap;
        UpdateGeometry();
    }
    private static BitmapSource CaptureForegroundSnapshot(FrameworkElement card)
    {
        var drawing = new DrawingVisual();
        using (var context = drawing.RenderOpen())
        {
            if (card is Border { Child: FrameworkElement content })
            {
                var bounds = VisualTreeHelper.GetDescendantBounds(content);
                if (!bounds.IsEmpty)
                {
                    var offset = content.TranslatePoint(new Point(), card);
                    context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.Fill }, null,
                        new Rect(offset.X + bounds.X, offset.Y + bounds.Y, bounds.Width, bounds.Height));
                }
            }
            else context.DrawRectangle(new VisualBrush(card), null, new Rect(0, 0, card.ActualWidth, card.ActualHeight));
        }
        var dpi = VisualTreeHelper.GetDpi(card);
        var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(card.ActualWidth * dpi.DpiScaleX)),
            Math.Max(1, (int)Math.Ceiling(card.ActualHeight * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(drawing);
        bitmap.Freeze();
        return bitmap;
    }
    internal static BitmapSource CaptureCardSnapshot(FrameworkElement card)
    {
        var originalTransform = card.RenderTransform;
        try
        {
            card.SetCurrentValue(RenderTransformProperty, Transform.Identity);
            var bounds = new Rect(0, 0, card.ActualWidth, card.ActualHeight);
            var drawing = new DrawingVisual();
            using (var context = drawing.RenderOpen())
            {
                var brush = new VisualBrush(card) { Stretch = Stretch.Fill, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top };
                context.DrawRectangle(brush, null, bounds);
            }
            var dpi = VisualTreeHelper.GetDpi(card);
            var bitmap = new RenderTargetBitmap(Math.Max(1, (int)Math.Ceiling(bounds.Width * dpi.DpiScaleX)),
                Math.Max(1, (int)Math.Ceiling(bounds.Height * dpi.DpiScaleY)), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(drawing);
            bitmap.Freeze();
            return bitmap;
        }
        finally { card.SetCurrentValue(RenderTransformProperty, originalTransform); }
    }
    private void UpdateGeometry()
    {
        var fullLift = Matrix.Identity;
        fullLift.ScaleAt(1.025, 1.025, renderGrab.X, renderGrab.Y);
        fullLift.RotateAt(-1.1, renderGrab.X, renderGrab.Y);
        var transform = new MatrixTransform(fullLift);
        var bounds = new Rect(new Point(), renderSize);
        bounds.Union(transform.TransformBounds(bounds));
        bounds.Union(transform.TransformBounds(new Rect(4, 8, renderSize.Width, renderSize.Height)));
        position = new(Math.Ceiling(Math.Max(0, -bounds.Left)) + 4, Math.Ceiling(Math.Max(0, -bounds.Top)) + 4);
        Width = Math.Ceiling(bounds.Right + position.X) + 4;
        Height = Math.Ceiling(bounds.Bottom + position.Y) + 4;
    }
    public void ShowFloating()
    {
        Active = this;
        UpdateGeometry();
        popup = new Popup { Child = this, AllowsTransparency = true, StaysOpen = true,
            Placement = PlacementMode.AbsolutePoint, IsHitTestVisible = false, Focusable = false };
        popup.Opened += OnPopupOpened;
        popup.IsOpen = true;
    }
    private void OnPopupOpened(object? sender, EventArgs e)
    {
        popupHandle = (PresentationSource.FromVisual(this) as HwndSource)?.Handle ?? IntPtr.Zero;
        if (popupHandle == IntPtr.Zero) return;
        // A floating drag image must never intercept OLE drop targets in other windows.
        long style = GetWindowLongPtr(popupHandle, -20).ToInt64();
        SetWindowLongPtr(popupHandle, -20, new IntPtr(style | 0x20 | 0x08000000 | 0x80));
        EnableWindow(popupHandle, false);
        UpdatePosition();
    }
    public void Dispose()
    {
        if (ReferenceEquals(Active, this)) Active = null;
        backgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        if (popup is null) return;
        popup.Opened -= OnPopupOpened;
        popup.IsOpen = false;
        popup.Child = null;
        popup = null;
        popupHandle = IntPtr.Zero;
    }
    public void UpdatePosition()
    {
        if (!GetCursorPos(out var cursor)) return;
        if (popup is not null)
        {
            if (popupHandle == IntPtr.Zero) return;
            var dpi = VisualTreeHelper.GetDpi(this);
            var nextSize = new Size(physicalSize.Width / dpi.DpiScaleX, physicalSize.Height / dpi.DpiScaleY);
            if (nextSize != renderSize)
            {
                renderSize = nextSize;
                renderGrab = new(physicalGrab.X / dpi.DpiScaleX, physicalGrab.Y / dpi.DpiScaleY);
                UpdateGeometry();
            }
            SetWindowPos(popupHandle, IntPtr.Zero, cursor.X - (int)Math.Round(physicalGrab.X + position.X * dpi.DpiScaleX),
                cursor.Y - (int)Math.Round(physicalGrab.Y + position.Y * dpi.DpiScaleY), 0, 0, 0x15);
            return;
        }
    }
    internal static Point? ScreenCursorPosition() => GetCursorPos(out var cursor) ? new Point(cursor.X, cursor.Y) : null;
    public void SetDestinationColor(Color? destination)
    {
        var color = destination is { } target
            ? Color.FromRgb((byte)(target.R + (255 - target.R) * .18), (byte)(target.G + (255 - target.G) * .18), (byte)(target.B + (255 - target.B) * .18))
            : sourceColor;
        if (color == targetColor) return;
        targetColor = color;
        var from = backgroundBrush.Color;
        backgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        backgroundBrush.Color = color;
        if (SystemParameters.ClientAreaAnimation)
            backgroundBrush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, color, TimeSpan.FromMilliseconds(200))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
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
        var anchor = new Point(position.X + renderGrab.X, position.Y + renderGrab.Y);
        drawingContext.PushTransform(new ScaleTransform(1 + .025 * lift, 1 + .025 * lift, anchor.X, anchor.Y));
        drawingContext.PushTransform(new RotateTransform(-1.1 * lift, anchor.X, anchor.Y));
        drawingContext.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb((byte)(95 * lift), 0, 0, 0)), null,
            new Rect(position.X + 4, position.Y + 8, renderSize.Width, renderSize.Height), 10, 10);
        drawingContext.DrawRoundedRectangle(backgroundBrush, Outline, new Rect(position, renderSize),
            cornerRadius * renderSize.Width / size.Width, cornerRadius * renderSize.Height / size.Height);
        drawingContext.DrawImage(image, new Rect(position, renderSize));
        drawingContext.Pop();
        drawingContext.Pop();
    }
}
