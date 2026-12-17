using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Animation;

namespace Wideska.Infrastructure;

public static class AppearanceAnimation
{
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(AppearanceAnimation), new PropertyMetadata(false, OnEnabledChanged));
    public static bool GetEnabled(DependencyObject element) => (bool)element.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject element, bool value) => element.SetValue(EnabledProperty, value);

    // Shown owns visibility so the visual can finish fading before it leaves layout.
    public static readonly DependencyProperty ShownProperty = DependencyProperty.RegisterAttached(
        "Shown", typeof(bool?), typeof(AppearanceAnimation), new PropertyMetadata(null, OnShownChanged));
    public static bool? GetShown(DependencyObject element) => (bool?)element.GetValue(ShownProperty);
    public static void SetShown(DependencyObject element, bool? value) => element.SetValue(ShownProperty, value);

    internal static bool CanAnimate => SystemParameters.ClientAreaAnimation && RenderCapability.Tier != 0;

    private static void OnShownChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not bool show) return;
        double from = element.IsVisible ? element.Opacity : 0;
        if (show) element.Visibility = Visibility.Visible;

        if (!element.IsLoaded || !element.IsVisible || !CanAnimate || from == (show ? 1 : 0))
        {
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            return;
        }
        var fade = CreateFade(from, show ? 1 : 0);
        if (!show)
            fade.Completed += (_, _) =>
            {
                if (GetShown(element) == false) element.Visibility = Visibility.Collapsed;
            };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    internal static DoubleAnimation CreateFade(double from, double to) =>
        new(from, to, TimeSpan.FromMilliseconds(to > from ? 140 : 110))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        };

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;
        element.IsVisibleChanged -= OnVisibilityChanged;
        element.BeginAnimation(UIElement.OpacityProperty, null);
        if ((bool)e.NewValue) element.IsVisibleChanged += OnVisibilityChanged;
    }

    private static void OnVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        var element = (FrameworkElement)sender;
        element.BeginAnimation(UIElement.OpacityProperty, (bool)e.NewValue && CanAnimate ? CreateFade(0, 1) : null);
    }

    internal static BitmapSource Capture(FrameworkElement source)
    {
        var dpi = VisualTreeHelper.GetDpi(source);
        double captureScale = Math.Min(1, 2048 / Math.Max(source.ActualWidth * dpi.DpiScaleX, source.ActualHeight * dpi.DpiScaleY));
        var snapshot = new RenderTargetBitmap(
            (int)Math.Ceiling(source.ActualWidth * dpi.DpiScaleX * captureScale),
            (int)Math.Ceiling(source.ActualHeight * dpi.DpiScaleY * captureScale),
            dpi.PixelsPerInchX * captureScale, dpi.PixelsPerInchY * captureScale, PixelFormats.Pbgra32);
        var bounds = new Rect(0, 0, source.ActualWidth, source.ActualHeight);
        var capture = new DrawingVisual();
        using (var drawing = capture.RenderOpen())
        {
            // Capture local content coordinates; rendering the element directly includes its layout offset.
            Vector layoutOffset = VisualTreeHelper.GetOffset(source);
            var brush = new VisualBrush(source)
            {
                ViewboxUnits = BrushMappingMode.Absolute,
                Viewbox = new Rect(layoutOffset.X, layoutOffset.Y, bounds.Width, bounds.Height),
                Stretch = Stretch.Fill,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
            drawing.DrawRectangle(brush, null, bounds);
        }
        snapshot.Render(capture);
        snapshot.Freeze();
        return snapshot;
    }
}
