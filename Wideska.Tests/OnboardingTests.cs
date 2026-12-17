using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Wideska.Models;
using Wideska.Providers;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static void SavePreview(FrameworkElement window, string name, bool wallpaper = false)
    {
        if (!savePreviews) return;
        window.UpdateLayout();
        int width = (int)window.ActualWidth;
        int height = (int)window.ActualHeight;
        var image = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        if (wallpaper)
        {
            // Synthetic wallpaper is used only to make glass transparency visible in test previews.
            var background = new DrawingVisual();
            using (var drawing = background.RenderOpen())
            {
                drawing.DrawRectangle(new LinearGradientBrush(Color.FromRgb(29, 48, 74), Color.FromRgb(97, 73, 117), 35), null, new Rect(0, 0, width, height));
                drawing.DrawEllipse(new SolidColorBrush(Color.FromArgb(65, 174, 142, 170)), null, new Point(width * .8, height * .9), width * .7, height * .6);
            }
            image.Render(background);
        }
        image.Render(window);
        var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
        string path = Path.Combine(Directory.GetCurrentDirectory(), "artifacts", name + ".png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path); encoder.Save(stream);
    }
    private static async Task TestOnboardingAsync(Application app, string directory)
    {
        await TestViewSelectorStartupAsync(app, directory);
        bool cancellationReported = false;
        var cancelled = new Wideska.Infrastructure.AsyncCommand(() => Task.FromException(new OperationCanceledException()), _ => cancellationReported = true);
        cancelled.Execute(null);
        Check(cancellationReported && cancelled.CanExecute(null), "Authorization timeouts must report cancellation and allow another attempt");
        var store = new LocalStore(Path.Combine(directory, "onboarding"));
        using (var expired = new MainViewModel(new LocalStore(Path.Combine(directory, "expired")), new FakeProvider { SessionExpired = true }))
        {
            await expired.InitializeAsync();
            Check(expired.ShowAuthorization && !expired.ShowWidget && expired.Calendars.Count == 0, "Expired stored consent must return to authorization before showing the calendar");
            await expired.ShutdownAsync();
        }
        await store.WriteAsync("calendar-cache.bin", new CalendarSnapshot([new("old", "Old account", "#123456")], [], DateTimeOffset.Now), true);
        var provider = new FakeProvider { Connected = false };
        using var vm = new MainViewModel(store, provider);
        Check(vm.ShowAuthorization && !vm.ShowWidget, "No calendar may flash before the initial account check");
        await vm.InitializeAsync();
        Check(vm.ShowAuthorization && !vm.ShowWidget && vm.Calendars.Count == 0 && provider.Requests == 0, "Signed-out launch must not display cached account data or request events");
        var window = new Wideska.MainWindow(vm, false, enableIdleReturn: false) { Width = 480, Height = 740 };
        window.Show();
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(!((UIElement)window.FindName("WidgetRoot")).IsVisible && ((UIElement)window.FindName("AuthorizationRoot")).IsVisible, "Authorization must replace the calendar in the visual tree");
        Check(!((System.Windows.Controls.Expander)window.FindName("AdvancedGoogleConnection")).IsExpanded,
            "Normal Google connection must keep JSON and manual configuration in collapsed advanced settings");
        Check(((System.Windows.Controls.Button)window.FindName("ConnectGoogleButton")).IsEnabled == (GoogleOAuthConfiguration.Bundled is not null),
            "First launch must enable browser sign-in when the build supplies its own client");
        SavePreview(window, "authorization-smoke");
        string config = Path.Combine(directory, "desktop-client.json");
        await File.WriteAllTextAsync(config, """{"web":{"client_id":"test.apps.googleusercontent.com"}}""");
        try { await vm.ImportCredentialsAsync(config); Check(false, "Web clients must be rejected"); }
        catch (InvalidOperationException) { Check(!vm.HasCustomCredentials, "Rejected import must preserve credential configuration"); }
        await File.WriteAllTextAsync(config, """{"installed":{"client_id":"test.apps.googleusercontent.com","client_secret":"synthetic-secret"}}""");
        await vm.ImportCredentialsAsync(config);
        Check(vm.HasCredentials && vm.ClientSecret == "synthetic-secret", "Desktop JSON import must populate client configuration");
        provider.FailAuthorization = true;
        try { await vm.ConnectAsync(); Check(false, "Declined authorization must fail"); }
        catch (CalendarAuthorizationException) { Check(vm.ShowAuthorization && !vm.ShowWidget, "Declining consent must keep the authorization screen"); }
        provider.FailAuthorization = false;
        await vm.ConnectAsync();
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(vm.ShowWidget && !vm.ShowAuthorization && vm.Calendars.Count == 2, "Successful consent must reveal and synchronize the widget");
        var calendarContent = (FrameworkElement)window.FindName("CalendarContent");
        Check(window.FindName("SyncStatus") is null, "Calendar must not display synchronization status or progress overlays");
        double contentHeight = calendarContent.ActualHeight;
        provider.DelayMilliseconds = 250;
        Task pendingSync = vm.RefreshAsync();
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(vm.Busy && contentHeight > 0 && calendarContent.ActualHeight == contentHeight, "Background synchronization must not shift calendar layout");
        await pendingSync;
        provider.DelayMilliseconds = 0;
        vm.View = CalendarView.SingleDay; vm.TodayCommand.Execute(null);
        var selected = vm.Days[0].Events.First(e => e.HasDescription);
        vm.OpenEventCommand.Execute(selected);
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(vm.IsEventOpen && !vm.IsCalendarEnabled && vm.SelectedEvent?.Description == "Weekly planning" && vm.SelectedEvent.Location == "Office", "Opening an event must expose structured details and block the calendar behind it");
        Check(((UIElement)window.FindName("EventDetailsOverlay")).IsVisible, "Event details must render as an in-widget modal overlay");
        SavePreview(window, "event-details", true);
        vm.CloseEventCommand.Execute(null);
        Check(!vm.IsEventOpen && vm.IsCalendarEnabled, "Closing details must restore calendar interaction");
        await TestRichEventDetailsAsync(app, window, vm, provider);
        vm.FitDesktopCommand.Execute(null);
        Check(vm.IsDesktopFilled && !vm.CanMoveWidget && vm.WidgetCornerRadius.TopLeft == 0 && vm.CanEditGeometry, "Desktop fill must square corners and prevent dragging while permitting resize to exit");
        vm.FitDesktopCommand.Execute(null);
        Check(!vm.IsDesktopFilled && vm.CanMoveWidget && vm.WidgetCornerRadius.TopLeft == 24, "Restoring widget size must restore corners and movement");
        vm.FitDesktopCommand.Execute(null);
        ((System.Windows.Controls.Primitives.Thumb)window.FindName("WidthResizeHandle")).RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(-40, 0) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        Check(!vm.IsDesktopFilled && vm.CanMoveWidget && vm.WidgetCornerRadius.TopLeft == 24, "Resizing out of desktop fill must immediately restore movable rounded mode");
        vm.View = CalendarView.Month;
        window.Width = 720; window.Height = 560;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Check(window.AllowsTransparency && window.Opacity == 1 && !window.ShowInTaskbar, "Layered widget must preserve text opacity and stay out of the taskbar");
        vm.BackgroundTintPercent = 37;
        Check(vm.BackgroundOpacity == .37 && vm.BackgroundTintPercent == 37, "Whole percentage changes must map to the persisted opacity fraction");
        vm.BackgroundOpacity = .42;
        Check(vm.BackgroundTintPercent == 42, "Existing opacity settings must display the equivalent percentage");
        vm.BackgroundTintPercent = 100;
        Check(vm.BackgroundTintPercent == 85 && vm.BackgroundOpacity == .85, "Percentage input must retain the existing maximum background tint");
        vm.BackgroundOpacity = 0;
        Check(((SolidColorBrush)app.Resources["WidgetGlass"]).Color.A == 0 && window.Opacity == 1, "Zero tint must make the background fully transparent without fading text");
        // Measure the glass independently of calendar content, including intentional past-day shading.
        calendarContent.Visibility = Visibility.Hidden;
        window.UpdateLayout();
        var alphaProbe = new RenderTargetBitmap(720, 560, 96, 96, PixelFormats.Pbgra32);
        alphaProbe.Render(window);
        var pixel = new byte[4];
        alphaProbe.CopyPixels(new Int32Rect(10, 280, 1, 1), pixel, 4, 0);
        Check(pixel[3] == 0, "Rendered widget background must have zero alpha at zero tint");
        vm.BackgroundOpacity = .14;
        Check(((SolidColorBrush)app.Resources["WidgetGlass"]).Color.A is > 0 and < 255, "Default glass must let the wallpaper show through");
        window.UpdateLayout();
        alphaProbe.Clear(); alphaProbe.Render(window);
        alphaProbe.CopyPixels(new Int32Rect(10, 280, 1, 1), pixel, 4, 0);
        Check(pixel[3] is > 0 and < 255, "Rendered default glass must actually contain translucent pixels");
        calendarContent.Visibility = Visibility.Visible;
        var grip = (System.Windows.Controls.Primitives.Thumb)window.FindName("WidthResizeHandle");
        Check(ReferenceEquals(ResizeThumbAt(window, new Point(window.ActualWidth - 2, window.ActualHeight / 2)), grip),
            "The calendar must accept resize input directly at the outside window edge");
        grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(40, 20) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        Check(window.Width == 760 && window.Height == 560, "The right edge must change only the width of a transparent frameless window");
        var bottomEdge = Descendants(window).OfType<System.Windows.Controls.Primitives.Thumb>().Single(t => Equals(t.Tag, "S"));
        bottomEdge.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(40, 20) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        Check(window.Width == 760 && window.Height == 580, "The bottom edge must change only the window height");
        vm.GeometryLocked = true;
        grip.RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(40, 20) { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
        Check(window.Width == 760 && window.Height == 580 && !vm.CanEditGeometry, "Geometry lock must prevent resize gestures");
        vm.GeometryLocked = false;
        window.Width = 720; window.Height = 560;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "widget-transparent");
        SavePreview(window, "widget-wallpaper", true);
        vm.View = CalendarView.SingleDay;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "day-heading", true);
        await TestStickyHeaderAsync(app, window);
        vm.View = CalendarView.ThreeDays;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "three-days-today", true);
        if (SystemParameters.ClientAreaAnimation)
        {
            var next = (System.Windows.Controls.Button)window.FindName("NextPeriodButton");
            var previous = (System.Windows.Controls.Button)window.FindName("PreviousPeriodButton");
            var outgoing = (System.Windows.Controls.Image)window.FindName("OutgoingCalendar");
            double transitionHeight = calendarContent.ActualHeight;
            next.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, next));
            var captured = (System.Windows.Media.Imaging.BitmapSource)outgoing.Source;
            var snapshotEncoder = new PngBitmapEncoder(); snapshotEncoder.Frames.Add(BitmapFrame.Create(captured));
            if (savePreviews)
                using (var snapshotFile = File.Create("artifacts/outgoing-snapshot.png")) snapshotEncoder.Save(snapshotFile);
            var headerPixel = new byte[4];
            captured.CopyPixels(new Int32Rect((int)(captured.PixelWidth * .5), (int)(8 * captured.DpiY / 96), 1, 1), headerPixel, 4, 0);
            Check(headerPixel[3] > 200, "Outgoing snapshot must start with the pinned date header at its local top, without the widget header offset");
            vm.NextCommand.Execute(null);
            Check(outgoing.Source is not null && outgoing.Visibility == Visibility.Visible, "Navigation must retain the outgoing calendar only during the transition");
            await Task.Delay(40);
            Check(Math.Abs(calendarContent.ActualHeight - transitionHeight) < .5, "Carousel snapshot must not change calendar layout height during navigation");
            previous.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, previous));
            vm.PreviousCommand.Execute(null);
            await Task.Delay(750);
            Check(outgoing.Source is null && outgoing.Visibility == Visibility.Collapsed && Math.Abs(((TranslateTransform)calendarContent.RenderTransform).X) < .01 && Math.Abs(calendarContent.Opacity - 1) < .01,
                "Rapid navigation must finish with a fully visible calendar and release transition snapshots");
        }
        await TestTodayNavigationAsync(app, window);
        await TestCarouselPerformanceAsync(app, window);
        await TestRapidNavigationAsync(app, window);
        vm.View = CalendarView.Month;
        window.Width = 420; window.Height = 360;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "widget-small", true);
        window.Width = 720; window.Height = 560;
        vm.View = CalendarView.Year;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "year-wallpaper", true);
        await TestLocalizationAsync(app, window, directory);
        vm.View = CalendarView.Month;
        vm.DarkTheme = false;
        vm.SettingsOpen = true;
        await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        SavePreview(window, "widget-settings", true);
        vm.DisconnectCommand.Execute(null);
        for (int i = 0; i < 200 && !vm.DisconnectCommand.CanExecute(null); i++) await Task.Delay(10);
        Check(vm.ShowAuthorization && !vm.ShowWidget && vm.Calendars.Count == 0, "Disconnect must immediately return to authorization");
        Check(!File.Exists(Path.Combine(directory, "onboarding", "calendar-cache.bin")), "Disconnect must delete cached event data");
        window.Close();
        await vm.ShutdownAsync();
    }
}
