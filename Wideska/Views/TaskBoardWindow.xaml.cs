using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

namespace Wideska.Views;

public partial class TaskBoardWindow : Window
{
    private const string DragFormat = "Wideska.TaskId";
    private readonly TaskBoardViewModel model;
    private readonly bool attachToDesktop;
    private DesktopHost? host;
    private Point? dragStart;
    private Point? headerStart;
    private bool loaded;
    private bool closing;
    private bool editing;
    private Border? activeDropZone;
    public TaskBoardWindow(TaskBoardViewModel model, bool attachToDesktop = true)
    {
        AppLocalization.EnsureInitialized();
        InitializeComponent();
        this.model = model;
        this.attachToDesktop = attachToDesktop;
        DataContext = model;
        Loaded += OnLoaded;
        Closing += OnClosing;
        Closed += (_, _) => { host?.Dispose(); DataContext = null; };
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        await model.InitializeAsync();
        // Let WPF present the initial layered surface before converting the HWND to a desktop child.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (closing) return;
        if (attachToDesktop)
        {
            try
            {
                host = new DesktopHost(this);
                host.Attach();
                if (model.Placement is { Width: > 0, Height: > 0 } saved) host.SetBounds(saved);
                else
                {
                    var area = host.WorkArea();
                    host.SetBounds(new(area.X + 20, area.Y + 20, Math.Min(area.Width, 1080), Math.Min(area.Height, 620)));
                }
                host.RecoverToScreen();
                host.RaiseWithinDesktop();
                host.RefreshSurface();
            }
            catch (Exception ex) { host?.Dispose(); host = null; MessageBox.Show(ex.Message, "Wideska Widget", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
    }
    private void CapturePlacement()
    {
        if (host?.IsAttached == true) model.Placement = host.GetBounds();
    }
    public void RefreshLanguage()
    {
        foreach (var column in model.Columns) column.RefreshLabels();
    }
    public void ShowWidget()
    {
        RefreshLanguage();
        Show();
        if (host?.IsAttached == true)
        {
            host.RecoverToScreen();
            host.RaiseWithinDesktop();
            host.RefreshSurface();
        }
    }
    private async void OnClosing(object? sender, CancelEventArgs e)
    {
        if (closing) return;
        e.Cancel = true;
        Hide();
        CapturePlacement();
        await model.SaveAsync();
    }
    public async Task<bool> SaveAndCloseAsync()
    {
        CapturePlacement();
        await model.SaveAsync();
        if (!string.IsNullOrEmpty(model.Error)) { Show(); return false; }
        closing = true;
        Close();
        return true;
    }
    private async void OnRetry(object sender, RoutedEventArgs e)
    {
        if (!model.IsLoaded) await model.InitializeAsync();
        else await model.SaveAsync();
    }
    private async void OnAddTask(object sender, RoutedEventArgs e)
    {
        if (!model.IsLoaded || editing) return;
        var title = EditTitle("");
        if (title is not null) await model.AddAsync(title);
    }
    private string? EditTitle(string initial)
    {
        editing = true;
        try
        {
            // A normal dialog accepts keyboard focus while the desktop widget remains nonactivating.
            var input = new TextBox { Text = initial, MaxLength = 1000, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            var save = new Button { Content = AppLocalization.Text("Save task"), IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 12, 0, 0) };
            var content = new StackPanel { Margin = new(20) };
            content.Children.Add(new TextBlock { Text = AppLocalization.Text("Task title"), Margin = new(0, 0, 0, 8) });
            content.Children.Add(input); content.Children.Add(save);
            var dialog = new Window { Title = AppLocalization.Text("Task title"), Content = content, Width = 440, SizeToContent = SizeToContent.Height,
                ResizeMode = ResizeMode.NoResize, WindowStartupLocation = WindowStartupLocation.CenterScreen, ShowInTaskbar = false, Background = (Brush)FindResource("Surface"), Icon = Icon };
            save.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(input.Text)) dialog.DialogResult = true; };
            dialog.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) dialog.DialogResult = false; };
            dialog.Loaded += (_, _) => { input.Focus(); input.CaretIndex = input.Text.Length; };
            return dialog.ShowDialog() == true ? input.Text : null;
        }
        finally { editing = false; }
    }
    private void OnTaskMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FindButton(e.OriginalSource as DependencyObject) is not null) return;
        dragStart = e.GetPosition(this);
        if (e.ClickCount == 2 && sender is FrameworkElement { DataContext: BoardTask task })
        {
            dragStart = null;
            ShowTaskMenu((FrameworkElement)sender, task);
            e.Handled = true;
        }
    }
    private static Button? FindButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button button) return button;
            source = source is Visual ? VisualTreeHelper.GetParent(source) : null;
        }
        return null;
    }
    private void OnTaskMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed) { dragStart = null; return; }
        if (dragStart is not { } start || sender is not FrameworkElement { DataContext: BoardTask task } card) return;
        var delta = e.GetPosition(this) - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        dragStart = null;
        var layer = AdornerLayer.GetAdornerLayer(BoardSurface);
        var preview = new Controls.TaskDragAdorner(BoardSurface, card, TranslatePoint(start, card));
        double originalOpacity = card.Opacity;
        GiveFeedbackEventHandler feedback = (_, _) => preview.UpdatePosition();
        try
        {
            layer?.Add(preview);
            preview.UpdatePosition();
            preview.Lift();
            card.BeginAnimation(OpacityProperty, null);
            card.Opacity = .3;
            card.GiveFeedback += feedback;
            DragDrop.DoDragDrop(card, new DataObject(DragFormat, task.Id.ToString()), DragDropEffects.Move);
        }
        finally
        {
            card.GiveFeedback -= feedback;
            card.Opacity = originalOpacity;
            layer?.Remove(preview);
            ResetDropZone(activeDropZone);
            activeDropZone = null;
        }
    }
    private bool TryTask(DragEventArgs e, out Guid id)
    {
        id = Guid.Empty;
        if (!e.Data.GetDataPresent(DragFormat) || !Guid.TryParse(e.Data.GetData(DragFormat) as string, out var parsed)) return false;
        id = parsed;
        return model.Columns.Any(c => c.Tasks.Any(t => t.Id == parsed));
    }
    private void OnDragOver(object sender, DragEventArgs e)
    {
        e.Effects = TryTask(e, out _) ? DragDropEffects.Move : DragDropEffects.None;
        if (activeDropZone != sender)
        {
            ResetDropZone(activeDropZone);
            activeDropZone = e.Effects == DragDropEffects.Move ? (Border)sender : null;
            if (activeDropZone?.DataContext is TaskColumn column)
            {
                var color = (Color)ColorConverter.ConvertFromString(column.Color);
                AnimateBrush(activeDropZone, Border.BorderBrushProperty, color, 220);
                color.A = 28;
                AnimateBrush(activeDropZone, Border.BackgroundProperty, color, 220);
            }
        }
        e.Handled = true;
    }
    private static void AnimateBrush(Border border, DependencyProperty property, Color target, int milliseconds)
    {
        var brush = border.GetValue(property) as SolidColorBrush;
        if (brush is null || brush.IsFrozen)
        {
            brush = new SolidColorBrush(brush?.Color ?? Colors.Transparent);
            border.SetValue(property, brush);
        }
        var from = brush.Color;
        if (from.A == 0) from = Color.FromArgb(0, target.R, target.G, target.B);
        brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
        brush.Color = target;
        if (SystemParameters.ClientAreaAnimation && from != target)
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(from, target, TimeSpan.FromMilliseconds(milliseconds))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    private static void ResetDropZone(Border? border)
    {
        if (border is null) return;
        var fill = (border.Background as SolidColorBrush)?.Color ?? Colors.Transparent;
        AnimateBrush(border, Border.BackgroundProperty, Color.FromArgb(0, fill.R, fill.G, fill.B), 300);
        var outline = (border.TryFindResource("Line") as SolidColorBrush)?.Color ?? Colors.Transparent;
        AnimateBrush(border, Border.BorderBrushProperty, outline, 300);
    }
    private void OnDragLeave(object sender, DragEventArgs e)
    {
        ResetDropZone((Border)sender);
        if (activeDropZone == sender) activeDropZone = null;
    }
    private async void OnDrop(object sender, DragEventArgs e)
    {
        ResetDropZone((Border)sender);
        if (sender is FrameworkElement { DataContext: TaskColumn column } && TryTask(e, out var id))
        {
            e.Handled = true;
            await model.MoveAsync(id, column.Stage);
        }
    }
    private void OnTaskMenu(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: BoardTask task } element) ShowTaskMenu(element, task);
        e.Handled = true;
    }
    private void OnTaskContextMenu(object sender, ContextMenuEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: BoardTask task } element) ShowTaskMenu(element, task);
    }
    private void ShowTaskMenu(FrameworkElement element, BoardTask task)
    {
        var menu = new ContextMenu { PlacementTarget = element, Placement = PlacementMode.Bottom };
        menu.SetResourceReference(StyleProperty, "TrayContextMenu");
        var edit = new MenuItem { Header = AppLocalization.Text("Edit task") };
        edit.SetResourceReference(StyleProperty, "TrayMenuItem");
        edit.Click += async (_, _) => { var title = EditTitle(task.Title); if (title is not null) await model.RenameAsync(task.Id, title); };
        menu.Items.Add(edit);
        var delete = new MenuItem { Header = AppLocalization.Text("Delete task"), Foreground = new SolidColorBrush(Color.FromRgb(255, 115, 133)) };
        delete.SetResourceReference(StyleProperty, "TrayMenuItem");
        delete.Click += async (_, _) => await model.DeleteAsync(task.Id);
        menu.Items.Add(delete);
        element.ContextMenu = menu;
        menu.IsOpen = true;
    }
    private void AnimateCardAppearance(Border card, bool hovered, bool entering = false)
    {
        if (card.RenderTransform is not ScaleTransform transform) return;
        if (transform.IsFrozen)
        {
            transform = transform.Clone();
            card.RenderTransform = transform;
        }
        // Reserve the surrounding margin: even tall cards expand by at most six pixels.
        double x = hovered ? 1 + Math.Min(.015, 6 / Math.Max(1, card.ActualWidth)) : 1;
        double y = hovered ? 1 + Math.Min(.015, 6 / Math.Max(1, card.ActualHeight)) : 1;
        AnimateScale(transform, ScaleTransform.ScaleXProperty, x, entering);
        AnimateScale(transform, ScaleTransform.ScaleYProperty, y, entering);
        if (card.DataContext is BoardTask task)
        {
            var color = (Color)ColorConverter.ConvertFromString(model.Columns.Single(c => c.Stage == task.Stage).Color);
            if (hovered) color = Color.FromRgb((byte)(color.R * .91), (byte)(color.G * .91), (byte)(color.B * .91));
            AnimateBrush(card, Border.BackgroundProperty, color, 180);
        }
    }
    private static void AnimateScale(ScaleTransform transform, DependencyProperty property, double target, bool entering)
    {
        double from = entering ? .985 : (double)transform.GetValue(property);
        transform.BeginAnimation(property, null);
        transform.SetValue(property, target);
        if (SystemParameters.ClientAreaAnimation)
            transform.BeginAnimation(property, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(180))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    private void OnCardMouseEnter(object sender, MouseEventArgs e) => AnimateCardAppearance((Border)sender, true);
    private void OnCardMouseLeave(object sender, MouseEventArgs e) => AnimateCardAppearance((Border)sender, false);
    private void OnCardLoaded(object sender, RoutedEventArgs e)
    {
        var card = (Border)sender;
        AnimateCardAppearance(card, card.IsMouseOver, entering: true);
    }
    private void OnHeaderDown(object sender, MouseButtonEventArgs e)
    {
        if (FindButton(e.OriginalSource as DependencyObject) is not null) return;
        if (host?.IsAttached != true) { DragMove(); return; }
        headerStart = PointToScreen(e.GetPosition(this));
        Mouse.Capture((IInputElement)sender);
    }
    private void OnHeaderMove(object sender, MouseEventArgs e)
    {
        if (headerStart is not { } start || e.LeftButton != MouseButtonState.Pressed || host?.IsAttached != true) return;
        var point = PointToScreen(e.GetPosition(this));
        var b = host.GetBounds();
        host.SetBounds(b with { X = b.X + (int)(point.X - start.X), Y = b.Y + (int)(point.Y - start.Y) });
        headerStart = point;
    }
    private async void OnHeaderUp(object sender, MouseButtonEventArgs e)
    {
        if (headerStart is null) return;
        headerStart = null; Mouse.Capture(null);
        CapturePlacement(); await model.SaveAsync();
    }
    private async void OnResizeCompleted(object sender, DragCompletedEventArgs e)
    {
        CapturePlacement();
        await model.SaveAsync();
    }
    private void OnResize(object sender, DragDeltaEventArgs e)
    {
        if (host?.IsAttached == true) host.Resize("SE", e.HorizontalChange, e.VerticalChange);
        else { Width = Math.Max(MinWidth, Width + e.HorizontalChange); Height = Math.Max(MinHeight, Height + e.VerticalChange); }
    }
}
