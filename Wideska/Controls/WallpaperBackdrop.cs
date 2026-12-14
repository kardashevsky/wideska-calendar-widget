using System.Windows;
using System.Windows.Media;
using Wideska.Services;

namespace Wideska.Controls;

public sealed class WallpaperBackdrop : FrameworkElement
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.Register(nameof(Enabled), typeof(bool), typeof(WallpaperBackdrop),
        new PropertyMetadata(false, (d, _) => ((WallpaperBackdrop)d).UpdateSubscription()));
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.Register(nameof(CornerRadius), typeof(double), typeof(WallpaperBackdrop),
        new FrameworkPropertyMetadata(24d, FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty TintBrushProperty = DependencyProperty.Register(nameof(TintBrush), typeof(Brush), typeof(WallpaperBackdrop),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((WallpaperBackdrop)d).UpdateSubscription()));
    public bool Enabled { get => (bool)GetValue(EnabledProperty); set => SetValue(EnabledProperty, value); }
    public double CornerRadius { get => (double)GetValue(CornerRadiusProperty); set => SetValue(CornerRadiusProperty, value); }
    public Brush? TintBrush { get => (Brush?)GetValue(TintBrushProperty); set => SetValue(TintBrushProperty, value); }
    private double BlurStrength => TintBrush is SolidColorBrush brush ? Math.Clamp(brush.Color.A / 36d, 0, 1) : 0;
    private Window? window;
    private bool subscribed;
    public WallpaperBackdrop()
    {
        IsHitTestVisible = false;
        Loaded += (_, _) =>
        {
            window = Window.GetWindow(this);
            if (window is not null) { window.LocationChanged += OnWindowMoved; window.SizeChanged += OnWindowSized; }
            UpdateSubscription();
        };
        Unloaded += (_, _) =>
        {
            if (window is not null) { window.LocationChanged -= OnWindowMoved; window.SizeChanged -= OnWindowSized; }
            window = null;
            UpdateSubscription();
        };
        IsVisibleChanged += (_, _) => UpdateSubscription();
    }
    private void OnWindowMoved(object? sender, EventArgs e) => InvalidateVisual();
    private void OnWindowSized(object sender, SizeChangedEventArgs e) => InvalidateVisual();
    private void UpdateSubscription()
    {
        bool active = Enabled && IsLoaded && IsVisible && BlurStrength > 0;
        if (active == subscribed) return;
        subscribed = active;
        if (active) WallpaperBackground.Subscribe(OnWallpaperChanged);
        else WallpaperBackground.Unsubscribe(OnWallpaperChanged);
        InvalidateVisual();
    }
    private void OnWallpaperChanged() => InvalidateVisual();
    protected override void OnRender(DrawingContext drawing)
    {
        if (!subscribed || ActualWidth <= 0 || ActualHeight <= 0) return;
        Point start = PointToScreen(new Point());
        Point end = PointToScreen(new Point(ActualWidth, ActualHeight));
        drawing.PushOpacity(BlurStrength);
        Draw(drawing, WallpaperBackground.Scene, new Rect(start, end), RenderSize, CornerRadius);
        drawing.Pop();
    }
    internal static void Draw(DrawingContext drawing, WallpaperScene scene, Rect screen, Size local, double radius)
    {
        if (screen.Width <= 0 || screen.Height <= 0 || local.Width <= 0 || local.Height <= 0) return;
        double x = local.Width / screen.Width, y = local.Height / screen.Height;
        drawing.PushClip(new RectangleGeometry(new Rect(local), radius, radius));
        foreach (var surface in scene.Surfaces)
        {
            var overlap = Rect.Intersect(screen, surface.Bounds);
            if (overlap.IsEmpty) continue;
            drawing.PushClip(new RectangleGeometry(new Rect((overlap.X - screen.X) * x, (overlap.Y - screen.Y) * y, overlap.Width * x, overlap.Height * y)));
            drawing.DrawImage(surface.Image, new Rect((surface.Bounds.X - screen.X) * x, (surface.Bounds.Y - screen.Y) * y, surface.Bounds.Width * x, surface.Bounds.Height * y));
            drawing.Pop();
        }
        drawing.Pop();
    }
}
