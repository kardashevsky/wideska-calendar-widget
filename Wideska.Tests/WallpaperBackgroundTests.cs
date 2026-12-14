using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wideska.Controls;
using Wideska.Services;

internal static partial class Program
{
    private static void TestWallpaperBackground()
    {
        const int width = 16, height = 8;
        var sharp = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            sharp[(y * width + x) * 4 + 2] = x < width / 2 ? (byte)0 : (byte)255;
            sharp[(y * width + x) * 4 + 3] = 255;
        }
        var blurred = WallpaperBackground.Blur(sharp, width, height, 2);
        Check(blurred[(3 * width + 7) * 4 + 2] is > 0 and < 255 && sharp[(3 * width + 7) * 4 + 2] == 0,
            "Cached blur must soften wallpaper edges without changing the source image");
        Check(Enumerable.Range(0, width * height).All(i => blurred[i * 4 + 3] == 255),
            "Wallpaper blur must avoid translucent seams at monitor borders");
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            try { WallpaperBackground.Blur(sharp, width, height, 2, cancellation.Token); Check(false, "Cancelled wallpaper processing must stop"); }
            catch (OperationCanceledException) { Check(true, "Wallpaper processing must support cancellation"); }
        }
        var monitor = new Rect(-1920, 0, 1920, 1080);
        Check(WallpaperBackground.ImageBounds(new Size(800, 600), monitor, 0) == new Rect(-1360, 240, 800, 600),
            "Centered wallpaper must retain native dimensions on monitors with negative coordinates");
        Check(WallpaperBackground.ImageBounds(new Size(800, 600), monitor, 3) == new Rect(-1680, 0, 1440, 1080),
            "Fit wallpaper must preserve its aspect ratio and letterbox placement");
        Check(WallpaperBackground.ImageBounds(new Size(800, 600), monitor, 4) == new Rect(-1920, -180, 1920, 1440)
            && WallpaperBackground.ImageBounds(new Size(800, 600), monitor, 2) == monitor,
            "Fill and stretch wallpaper must match Windows placement modes");
        var original = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, sharp, width * 4);
        original.Freeze();
        var surface = WallpaperBackground.RenderSurface(new Rect(0, 0, 3840, 2160), new Rect(0, 0, 3840, 2160),
            (original, new Size(width, height)), 4, Colors.Black, CancellationToken.None);
        Check(surface.IsFrozen && surface.PixelWidth <= 1024 && surface.PixelHeight <= 1024,
            "Wallpaper cache must be frozen, shared across threads and bounded independently of screen resolution");
        var red = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, new byte[] { 0, 0, 255, 255 }, 4);
        var blue = BitmapSource.Create(1, 1, 96, 96, PixelFormats.Pbgra32, null, new byte[] { 255, 0, 0, 255 }, 4);
        red.Freeze(); blue.Freeze();
        var scene = new WallpaperScene([new(new Rect(-100, 0, 100, 100), red), new(new Rect(0, 0, 100, 100), blue)]);
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen()) WallpaperBackdrop.Draw(drawing, scene, new Rect(-50, 0, 100, 100), new Size(100, 100), 12);
        var rendered = new RenderTargetBitmap(100, 100, 96, 96, PixelFormats.Pbgra32);
        rendered.Render(visual);
        var pixels = new byte[100 * 100 * 4]; rendered.CopyPixels(pixels, 400, 0);
        Check(pixels[(50 * 100 + 25) * 4 + 2] == 255 && pixels[(50 * 100 + 75) * 4] == 255 && pixels[3] == 0,
            "Backdrop rendering must track screen position across monitors and clip rounded corners");
    }
    private static Thumb? ResizeThumbAt(Window window, Point point)
    {
        var element = window.InputHitTest(point) as DependencyObject;
        while (element is not null && element is not Thumb) element = VisualTreeHelper.GetParent(element);
        return element as Thumb;
    }
}
