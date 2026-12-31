using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Controls.Primitives;
using Microsoft.Win32;
using Wideska.Models;
using Wideska.Services;

namespace Wideska.Infrastructure;
public sealed class DesktopIntegration : IDisposable
{
    private readonly Window window;
    private readonly HwndSource source;
    private NotifyIconData icon;
    private const int CallbackMessage = 0x8001;
    private bool desktop;
    private bool disposed;
    public event Action? QuitRequested;
    public event Action? SettingsRequested;
    public event Action? SyncRequested;
    public event Action? TaskBoardRequested;
    public ContextMenu TrayMenu { get; }
    public DesktopHost Host { get; }
    public event Action<bool>? GeometryLockChanged;
    public event Action? FitDesktopRequested;
    private readonly MenuItem lockItem;
    private readonly MenuItem fitItem;
    private bool geometryLocked;
    private bool isDesktopFilled;
    public bool IsDesktopFilled { get => isDesktopFilled; set { isDesktopFilled = value; fitItem.SetResourceReference(HeaderedItemsControl.HeaderProperty, AppLocalization.Key(value ? "Restore widget size" : "Fill desktop work area")); } }
    public bool GeometryLocked
    {
        get => geometryLocked;
        set { geometryLocked = value; lockItem.IsChecked = value; fitItem.IsEnabled = !value; }
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size; public IntPtr Window; public uint Id; public uint Flags; public uint Callback; public IntPtr Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State; public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Timeout;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string Title;
        public uint InfoFlags; public Guid Guid; public IntPtr BalloonIcon;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(IntPtr handle);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr handle, uint flags);
    [DllImport("user32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool PostMessage(IntPtr handle, uint message, IntPtr wParam, IntPtr lParam);
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly uint showRequested = RegisterWindowMessage("Wideska.ShowWidget");
    public static void ShowRunningInstance() => PostMessage(new IntPtr(0xffff), RegisterWindowMessage("Wideska.ShowWidget"), IntPtr.Zero, IntPtr.Zero);
    public DesktopIntegration(Window window)
    {
        this.window = window;
        TrayMenu = new ContextMenu { Placement = PlacementMode.MousePoint };
        TrayMenu.SetResourceReference(FrameworkElement.StyleProperty, "TrayContextMenu");
        AddMenuItem("Show widget", Show);
        AddMenuItem("Task matrix", () => TaskBoardRequested?.Invoke());
        AddMenuItem("Hide widget (keep running)", window.Hide);
        TrayMenu.Items.Add(new Separator());
        AddMenuItem("Settings / Google sign-in", () => { Show(); SettingsRequested?.Invoke(); });
        AddMenuItem("Sync calendars", () => SyncRequested?.Invoke());
        AddMenuItem("Move to visible screen", () => { CenterOnScreen(); Show(); });
        lockItem = AddMenuItem("Lock position and size", () => { GeometryLocked = !GeometryLocked; GeometryLockChanged?.Invoke(GeometryLocked); });
        lockItem.IsCheckable = true;
        fitItem = AddMenuItem("Fill desktop work area", () => { if (!GeometryLocked) FitDesktopRequested?.Invoke(); });
        TrayMenu.Items.Add(new Separator());
        AddMenuItem("Exit Wideska", () => QuitRequested?.Invoke());
        var handle = new WindowInteropHelper(window).EnsureHandle();
        source = HwndSource.FromHwnd(handle)!;
        source.AddHook(Hook);
        Host = new DesktopHost(window);
        try
        {
            icon = new() { Size = Marshal.SizeOf<NotifyIconData>(), Window = handle, Id = 1, Flags = 7, Callback = CallbackMessage, Icon = ApplicationIcon.LoadTrayIcon(handle), Tip = "Wideska Widget", Info = "", Title = "" };
            if (!Shell_NotifyIcon(0, ref icon)) throw new InvalidOperationException("Unable to create the system tray icon.");
        }
        catch
        {
            Host.Dispose();
            if (icon.Icon != IntPtr.Zero) ApplicationIcon.DestroyIcon(icon.Icon);
            source.RemoveHook(Hook);
            throw;
        }
    }
    private MenuItem AddMenuItem(string title, Action action)
    {
        var item = new MenuItem { Tag = title };
        item.SetResourceReference(HeaderedItemsControl.HeaderProperty, AppLocalization.Key(title));
        item.SetResourceReference(FrameworkElement.StyleProperty, "TrayMenuItem");
        item.Click += (_, _) => { TrayMenu.IsOpen = false; action(); };
        TrayMenu.Items.Add(item);
        return item;
    }
    public void Apply(WindowBehavior behavior)
    {
        desktop = behavior == WindowBehavior.Desktop;
        window.Topmost = false;
        window.ShowInTaskbar = false;
        if (desktop) Host.Attach(); else Host.Detach();
    }
    public void Show()
    {
        window.ShowActivated = !Host.IsAttached;
        window.Show();
        Host.RecoverToScreen();
        if (Host.IsAttached) { Host.RaiseWithinDesktop(); }
        else { window.WindowState = WindowState.Normal; if (MonitorFromWindow(icon.Window, 0) == IntPtr.Zero) CenterOnScreen(); window.Activate(); SetForegroundWindow(icon.Window); }
    }
    public void CenterOnScreen()
    {
        if (Host.IsAttached)
        {
            if (GeometryLocked || IsDesktopFilled) return;
            var b = Host.GetBounds(); var desktopArea = Host.WorkArea();
            Host.SetBounds(b with { X = desktopArea.X + Math.Max(0, (desktopArea.Width - b.Width) / 2), Y = desktopArea.Y + Math.Max(0, (desktopArea.Height - b.Height) / 2) });
            return;
        }
        window.WindowState = WindowState.Normal;
        var work = SystemParameters.WorkArea;
        window.Left = work.Left + Math.Max(0, (work.Width - window.Width) / 2);
        window.Top = work.Top + Math.Max(0, (work.Height - window.Height) / 2);
    }
    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if ((uint)message == showRequested) { Show(); handled = true; return IntPtr.Zero; }
        if ((uint)message == taskbarCreated) Shell_NotifyIcon(0, ref icon);
        if (message != CallbackMessage) return IntPtr.Zero;
        if (lParam.ToInt32() is 0x0202 or 0x0203 or 0x0400 or 0x0401) { Show(); handled = true; }
        if (lParam.ToInt32() is 0x0205 or 0x007B)
        {
            SetForegroundWindow(hwnd);
            TrayMenu.IsOpen = true; handled = true;
        }
        return IntPtr.Zero;
    }
    internal static string StartupCommand(string executable, string installed, string? registered)
    {
        if (System.IO.Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Start Wideska.exe directly to configure Windows startup.");

        // A temporary build must not take over a working per-user installation.
        string stableCommand = "\"" + installed + "\"";
        if (string.Equals(registered, stableCommand, StringComparison.OrdinalIgnoreCase) && System.IO.File.Exists(installed))
            return stableCommand;
        return "\"" + executable + "\"";
    }

    public static void SetStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
        if (enabled)
        {
            string executable = Environment.ProcessPath ?? throw new InvalidOperationException("Cannot determine the application path.");
            string installed = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Wideska", "Wideska.exe");
            string? registered = key.GetValue("Wideska") as string;
            string command = StartupCommand(executable, installed, registered);
            if (!string.Equals(command, registered, StringComparison.OrdinalIgnoreCase))
                key.SetValue("Wideska", command);
        }
        else key.DeleteValue("Wideska", false);
    }
    public void Dispose()
    {
        if (disposed) return;
        disposed = true; TrayMenu.IsOpen = false;
        Host.Dispose();
        Shell_NotifyIcon(2, ref icon); source.RemoveHook(Hook);
        ApplicationIcon.DestroyIcon(icon.Icon);
    }
}
