using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Wideska.Services;

internal sealed record WallpaperSurface(Rect Bounds, BitmapSource Image);
internal sealed record WallpaperScene(IReadOnlyList<WallpaperSurface> Surfaces)
{
    public static WallpaperScene Empty { get; } = new([]);
}

// Shares a bounded, preblurred wallpaper image between widgets. No screen capture or frame timer.
internal static class WallpaperBackground
{
    private static event Action? changed;
    private static CancellationTokenSource? loading;
    private static int generation;
    private static bool refreshing, refreshPending;
    internal static WallpaperScene Scene { get; private set; } = WallpaperScene.Empty;
    internal static void Subscribe(Action callback)
    {
        bool first = changed is null;
        changed += callback;
        if (!first) return;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
        Refresh();
    }
    internal static void Unsubscribe(Action callback)
    {
        changed -= callback;
        if (changed is not null) return;
        SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
        SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
        generation++;
        refreshPending = false;
        loading?.Cancel(); loading?.Dispose(); loading = null;
        Scene = WallpaperScene.Empty;
    }
    private static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle) QueueRefresh();
    }
    private static void OnDisplayChanged(object? sender, EventArgs e) => QueueRefresh();
    private static void QueueRefresh()
    {
        if (Application.Current?.Dispatcher is { HasShutdownStarted: false } dispatcher)
            dispatcher.BeginInvoke(() => { if (changed is not null) Refresh(); });
    }
    private static void Refresh()
    {
        refreshPending = true;
        if (refreshing) { loading?.Cancel(); return; }
        RefreshPending();
    }
    private static async void RefreshPending()
    {
        refreshing = true;
        try
        {
            while (refreshPending && changed is not null)
            {
                refreshPending = false;
                loading?.Dispose(); loading = new CancellationTokenSource();
                var token = loading.Token;
                int request = ++generation;
                var completion = new TaskCompletionSource<WallpaperScene>(TaskCreationOptions.RunContinuationsAsynchronously);
                var worker = new Thread(() =>
                {
                    try { completion.TrySetResult(Load(token)); }
                    catch (OperationCanceledException) { completion.TrySetCanceled(token); }
                    catch (Exception ex) { completion.TrySetException(ex); }
                }) { IsBackground = true, Name = "Wideska wallpaper cache" };
                worker.SetApartmentState(ApartmentState.STA);
                worker.Start();
                WallpaperScene scene;
                try { scene = await completion.Task; }
                catch (OperationCanceledException) { continue; }
                catch (Exception) { scene = WallpaperScene.Empty; } // Keep transparency if the wallpaper is unavailable.
                if (request != generation || changed is null) continue;
                Scene = scene;
                changed.Invoke();
            }
        }
        finally { loading?.Dispose(); loading = null; refreshing = false; }
    }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string monitor, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        void GetMonitorDevicePathAt(uint index, [MarshalAs(UnmanagedType.LPWStr)] out string monitor);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitor, out NativeRect bounds);
        void SetBackgroundColor(uint color);
        void GetBackgroundColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
    }
    private static WallpaperScene Load(CancellationToken token)
    {
        var type = Type.GetTypeFromCLSID(new Guid("C2CF3110-460E-4FC1-B9D0-8A1C0C9CC4BD"), true)!;
        var desktop = (IDesktopWallpaper)Activator.CreateInstance(type)!;
        try
        {
            desktop.GetMonitorDevicePathCount(out uint count);
            desktop.GetPosition(out int position);
            desktop.GetBackgroundColor(out uint color);
            var background = Color.FromRgb((byte)color, (byte)(color >> 8), (byte)(color >> 16));
            var monitors = new List<(Rect Bounds, string Path)>();
            for (uint i = 0; i < Math.Min(count, 16); i++)
            {
                token.ThrowIfCancellationRequested();
                desktop.GetMonitorDevicePathAt(i, out string monitor);
                desktop.GetMonitorRECT(monitor, out var rect);
                if (rect.Right <= rect.Left || rect.Bottom <= rect.Top) continue;
                desktop.GetWallpaper(monitor, out string path);
                monitors.Add((new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top), path));
            }
            Rect virtualScreen = Rect.Empty;
            foreach (var monitor in monitors) virtualScreen.Union(monitor.Bounds);
            var images = new Dictionary<string, (BitmapSource Image, Size Original)>(StringComparer.OrdinalIgnoreCase);
            var surfaces = new List<WallpaperSurface>();
            foreach (var monitor in monitors)
            {
                token.ThrowIfCancellationRequested();
                if (!string.IsNullOrWhiteSpace(monitor.Path) && !images.ContainsKey(monitor.Path))
                    images[monitor.Path] = ReadImage(monitor.Path);
                (BitmapSource Image, Size Original)? image = images.TryGetValue(monitor.Path, out var loaded) ? loaded : null;
                surfaces.Add(new(monitor.Bounds, RenderSurface(monitor.Bounds, virtualScreen, image, position, background, token)));
            }
            return new(surfaces);
        }
        finally { Marshal.FinalReleaseComObject(desktop); }
    }
    private static (BitmapSource Image, Size Original) ReadImage(string path)
    {
        using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (stream.Length > 128 * 1024 * 1024) throw new IOException("Wallpaper exceeds the cache input limit.");
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
        var frame = decoder.Frames[0];
        var original = new Size(frame.PixelWidth, frame.PixelHeight);
        stream.Position = 0;
        var image = new BitmapImage();
        image.BeginInit(); image.CacheOption = BitmapCacheOption.OnLoad; image.StreamSource = stream;
        image.DecodePixelWidth = Math.Max(1, (int)Math.Round(original.Width * Math.Min(1, 1536 / Math.Max(original.Width, original.Height))));
        image.EndInit(); image.Freeze();
        return (image, original);
    }
    internal static Rect ImageBounds(Size source, Rect target, int position)
    {
        if (position == 2) return target; // Stretch
        double scale = position == 0 ? 1 : position == 3
            ? Math.Min(target.Width / source.Width, target.Height / source.Height)
            : Math.Max(target.Width / source.Width, target.Height / source.Height);
        double width = source.Width * scale, height = source.Height * scale;
        return new(target.X + (target.Width - width) / 2, target.Y + (target.Height - height) / 2, width, height);
    }
    internal static BitmapSource RenderSurface(Rect monitor, Rect virtualScreen, (BitmapSource Image, Size Original)? image,
        int position, Color background, CancellationToken token)
    {
        double scale = Math.Min(1, 1024 / Math.Max(monitor.Width, monitor.Height));
        int width = Math.Max(1, (int)Math.Ceiling(monitor.Width * scale)), height = Math.Max(1, (int)Math.Ceiling(monitor.Height * scale));
        var visual = new DrawingVisual();
        using (var drawing = visual.RenderOpen())
        {
            drawing.DrawRectangle(new SolidColorBrush(background), null, new Rect(0, 0, width, height));
            drawing.PushTransform(new MatrixTransform(scale, 0, 0, scale, -monitor.X * scale, -monitor.Y * scale));
            drawing.PushClip(new RectangleGeometry(monitor));
            if (image is { } wallpaper)
            {
                if (position == 1)
                {
                    var brush = new ImageBrush(wallpaper.Image) { TileMode = TileMode.Tile, ViewportUnits = BrushMappingMode.Absolute,
                        Viewport = new Rect(virtualScreen.TopLeft, wallpaper.Original), Stretch = Stretch.Fill };
                    drawing.DrawRectangle(brush, null, monitor);
                }
                else drawing.DrawImage(wallpaper.Image, ImageBounds(wallpaper.Original, position == 5 ? virtualScreen : monitor, position));
            }
            drawing.Pop(); drawing.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        int stride = width * 4;
        var pixels = new byte[stride * height]; bitmap.CopyPixels(pixels, stride, 0);
        var blurred = Blur(pixels, width, height, 4, token);
        var result = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, blurred, stride);
        result.Freeze(); return result;
    }
    internal static byte[] Blur(byte[] pixels, int width, int height, int radius, CancellationToken token = default)
    {
        var horizontal = new byte[pixels.Length];
        var result = new byte[pixels.Length];
        for (int pass = 0; pass < 2; pass++)
        {
            var source = pass == 0 ? pixels : horizontal;
            var destination = pass == 0 ? horizontal : result;
            int rows = pass == 0 ? height : width, columns = pass == 0 ? width : height;
            int Index(int row, int column) => pass == 0 ? (row * width + column) * 4 : (column * width + row) * 4;
            for (int row = 0; row < rows; row++)
            {
                token.ThrowIfCancellationRequested();
                for (int channel = 0; channel < 4; channel++)
                {
                    int sum = 0;
                    for (int i = -radius; i <= radius; i++) sum += source[Index(row, Math.Clamp(i, 0, columns - 1)) + channel];
                    for (int column = 0; column < columns; column++)
                    {
                        destination[Index(row, column) + channel] = (byte)(sum / (radius * 2 + 1));
                        sum -= source[Index(row, Math.Clamp(column - radius, 0, columns - 1)) + channel];
                        sum += source[Index(row, Math.Clamp(column + radius + 1, 0, columns - 1)) + channel];
                    }
                }
            }
        }
        return result;
    }
}
