using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using Wideska.Infrastructure;
using Wideska.Models;

internal static partial class Program
{
    private static async Task TestWindowBoundsAsync(Application app)
    {
        foreach (var area in new[]
        {
            new ScreenPlacement(0, 40, 1920, 1040),
            new ScreenPlacement(-1920, 0, 1920, 1080),
            new ScreenPlacement(100, -1080, 1600, 1040),
            new ScreenPlacement(0, 0, 800, 600)
        })
        foreach (double scale in new[] { 1, 1.25, 1.5, 2 })
        {
            int minimumWidth = (int)Math.Ceiling(280 * scale), minimumHeight = (int)Math.Ceiling(260 * scale);
            var saved = new ScreenPlacement(area.X - 100, area.Y - 200, 2000, 1400);
            var restored = DesktopHost.ConstrainToWorkArea(saved, area, minimumWidth, minimumHeight, true);
            Check(restored.X >= area.X && restored.Y >= area.Y && restored.X + restored.Width <= area.X + area.Width
                && restored.Y + restored.Height <= area.Y + area.Height,
                "Saved geometry must fit the monitor work area across negative monitor coordinates and DPI scales");
            var moved = DesktopHost.ConstrainToWorkArea(saved, area, minimumWidth, minimumHeight, false);
            Check(moved.Y == area.Y && moved.X == saved.X,
                "Dragging must retain access to the top edge while allowing horizontal travel between monitors");
        }
        var tiny = DesktopHost.ConstrainToWorkArea(new(0, -200, 420, 360), new(0, 20, 200, 140), 420, 360, true);
        Check(tiny.Y == 20 && tiny.Width == 420 && tiny.Height == 360,
            "When the screen is smaller than the minimum widget, its top edge must remain accessible");
        var window = new Window
        {
            Width = 500, Height = 400, MinWidth = 280, MinHeight = 260,
            ShowActivated = false, ShowInTaskbar = false, WindowStyle = System.Windows.WindowStyle.None,
            AllowsTransparency = true, Background = Brushes.Transparent
        };
        var host = new DesktopHost(window);
        try
        {
            window.Show();
            foreach (bool attached in new[] { false, true })
            {
                if (attached) host.Attach();
                var area = host.WorkArea();
                host.SetBounds(new(area.X + 20, area.Y - 80, 500, 400));
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Check(host.GetBounds().Y >= host.WorkArea().Y,
                    "Restoring partially visible geometry must keep the header on screen in normal and desktop modes");
                host.Resize("N", 0, -2000);
                Check(host.GetBounds().Y >= host.WorkArea().Y,
                    "Resizing the north edge must not push the title above the screen");
                host.RecoverToScreen();
                var recovered = host.GetBounds();
                var work = host.WorkArea();
                Check(recovered.Y >= work.Y && recovered.Y + recovered.Height <= work.Y + work.Height,
                    "Screen recovery must reduce oversized windows and fully restore their visible bounds");
                if (!attached)
                {
                    window.Top = (work.Y - 1000) / VisualTreeHelper.GetDpi(window).DpiScaleY;
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    Check(host.GetBounds().Y >= host.WorkArea().Y,
                        "Native WPF window movement must also keep the top edge on a monitor");
                }
            }
        }
        finally { host.Dispose(); window.Close(); }
    }
}
