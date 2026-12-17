using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

namespace Wideska.Views;

public enum TaskWidgetKind { Matrix, Backlog, Completed }

public partial class TaskBoardWindow : Window
{
    private const string DragFormat = "Wideska.TaskId";
    private readonly TaskBoardViewModel model;
    private readonly bool attachToDesktop;
    public TaskWidgetKind Kind { get; }
    private DesktopHost? host;
    private Point? dragStart;
    private FrameworkElement? pressedTaskCard;
    private Point? headerStart;
    private bool loaded;
    private bool closing;
    private bool editing;
    private bool taskClockStarted;
    private Border? activeDropZone;
    public TaskBoardWindow(TaskBoardViewModel model, bool attachToDesktop = true, TaskWidgetKind kind = TaskWidgetKind.Matrix)
    {
        AppLocalization.EnsureInitialized();
        InitializeComponent();
        BoardSurface.SizeChanged += (_, _) =>
        {
            double radius = BoardSurface.CornerRadius.TopLeft;
            BoardSurface.Clip = new RectangleGeometry(new Rect(0, 0, BoardSurface.ActualWidth, BoardSurface.ActualHeight), radius, radius);
        };
        this.model = model;
        this.attachToDesktop = attachToDesktop;
        WallpaperBackgroundLayer.Enabled = attachToDesktop;
        Kind = kind;
        if (kind == TaskWidgetKind.Matrix)
        {
            Width = 760; Height = 600; MinWidth = 500; MinHeight = 400;
        }
        else
        {
            BoardSurface.BorderThickness = new Thickness(0);
            MatrixContent.Visibility = Visibility.Collapsed;
            SingleColumnContent.Content = model.Columns[kind == TaskWidgetKind.Backlog ? 0 : 5];
            SingleColumnContent.Visibility = Visibility.Visible;
            Width = 320; Height = kind == TaskWidgetKind.Backlog ? 420 : 360;
            MinWidth = 280; MinHeight = 260;
            WidgetHeading.SetResourceReference(TextBlock.TextProperty, AppLocalization.Key(kind == TaskWidgetKind.Backlog ? "Backlog" : "Completed tasks"));
            if (kind == TaskWidgetKind.Completed) CompletedActions.Visibility = Visibility.Visible;
        }
        Title = "Wideska Widget - " + kind;
        DataContext = model;
        AddHandler(DragDrop.PreviewDragEnterEvent, new DragEventHandler(OnWindowDragOver), true);
        AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler(OnWindowDragOver), true);
        AddHandler(DragDrop.PreviewDragLeaveEvent, new DragEventHandler(OnWindowDragLeave), true);
        AddHandler(DragDrop.PreviewDropEvent, new DragEventHandler(OnWindowDrop), true);
        IsVisibleChanged += (_, _) => { if (!IsVisible) CancelTaskPress(); };
        Loaded += OnLoaded;
        PreviewKeyDown += (_, e) =>
        {
            if (Kind != TaskWidgetKind.Backlog || editing || e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
            e.Handled = true;
            OnAddTask(this, new RoutedEventArgs());
        };
        Closing += OnClosing;
        Closed += (_, _) => { if (taskClockStarted) model.StopTaskClock(); host?.Dispose(); DataContext = null; };
    }
    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (loaded) return;
        loaded = true;
        await model.InitializeAsync();
        // Let WPF present the initial layered surface before converting the HWND to a desktop child.
        await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        if (closing) return;
        model.StartTaskClock(); taskClockStarted = true;
        if (attachToDesktop)
        {
            try
            {
                host = new DesktopHost(this);
                host.Attach();
                var saved = Kind switch
                {
                    TaskWidgetKind.Backlog => model.BacklogPlacement,
                    TaskWidgetKind.Completed => model.CompletedPlacement,
                    _ => model.Placement
                };
                if (saved is { Width: > 0, Height: > 0 }) host.SetBounds(saved);
                else host.SetBounds(DefaultPlacement(host.WorkArea()));
                var area = host.WorkArea();
                var bounds = host.GetBounds();
                int width = Math.Min(bounds.Width, area.Width), height = Math.Min(bounds.Height, area.Height);
                host.SetBounds(bounds with { Width = width, Height = height,
                    X = Math.Clamp(bounds.X, area.X, Math.Max(area.X, area.X + area.Width - width)),
                    Y = Math.Clamp(bounds.Y, area.Y, Math.Max(area.Y, area.Y + area.Height - height)) });
                host.RecoverToScreen();
                host.RaiseWithinDesktop();
                host.RefreshSurface();
            }
            catch (Exception ex) { host?.Dispose(); host = null; MessageBox.Show(ex.Message, "Wideska Widget", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }
    }
    private void CapturePlacement()
    {
        if (host?.IsAttached != true) return;
        var bounds = host.GetBounds();
        switch (Kind)
        {
            case TaskWidgetKind.Backlog: model.BacklogPlacement = bounds; break;
            case TaskWidgetKind.Completed: model.CompletedPlacement = bounds; break;
            default: model.Placement = bounds; break;
        }
    }
    private ScreenPlacement DefaultPlacement(ScreenPlacement area)
    {
        var matrix = model.Placement ?? new ScreenPlacement(area.X + 20, area.Y + 20, Math.Min(760, area.Width - 40), Math.Min(600, area.Height - 40));
        if (Kind == TaskWidgetKind.Matrix) return matrix;
        int x = matrix.X + matrix.Width + 16;
        int y = matrix.Y;
        if (x + 320 > area.X + area.Width)
        {
            x = area.X + 20;
            y = matrix.Y + matrix.Height + 16;
        }
        var backlog = model.BacklogPlacement ?? new ScreenPlacement(x, y, 320, 420);
        if (Kind == TaskWidgetKind.Completed) { x = backlog.X; y = backlog.Y + backlog.Height + 16; }
        int height = Kind == TaskWidgetKind.Backlog ? 420 : 360;
        return new ScreenPlacement(Math.Clamp(x, area.X, Math.Max(area.X, area.X + area.Width - 320)),
            Math.Clamp(y, area.Y, Math.Max(area.Y, area.Y + area.Height - height)), 320, height);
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
    private async void OnClearCompleted(object sender, RoutedEventArgs e)
    {
        if (Kind != TaskWidgetKind.Completed || model.Columns[5].Tasks.Count == 0) return;
        FadeOutgoingTasks(model.Columns[5]);
        await model.ClearCompletedAsync();
    }

    private void FadeOutgoingTasks(TaskColumn column)
    {
        if (!AppearanceAnimation.CanAnimate || !IsVisible || FindDropZone(BoardSurface, column)?.Child is not Grid grid
            || grid.Children.OfType<ScrollViewer>().FirstOrDefault() is not { IsVisible: true, ActualWidth: > 0, ActualHeight: > 0 } list
            || grid.Children.OfType<Canvas>().FirstOrDefault()?.Children.OfType<Image>().FirstOrDefault() is not { } overlay) return;

        // Only retain the viewport, never the entire scrollable task history.
        System.Windows.Media.Imaging.BitmapSource snapshot;
        try { snapshot = AppearanceAnimation.Capture(list); }
        catch (Exception ex) when (ex is InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // A transient rendering failure must never block the requested deletion.
            return;
        }
        overlay.Source = snapshot;
        overlay.Width = list.ActualWidth;
        overlay.Height = list.ActualHeight;
        overlay.Visibility = Visibility.Visible;
        var fade = AppearanceAnimation.CreateFade(1, 0);
        fade.Completed += (_, _) =>
        {
            if (overlay.Source != snapshot) return;
            overlay.Visibility = Visibility.Collapsed;
            overlay.Source = null;
            overlay.BeginAnimation(OpacityProperty, null);
        };
        overlay.BeginAnimation(OpacityProperty, fade);
    }
    private async void OnAddTask(object sender, RoutedEventArgs e)
    {
        if (!model.IsLoaded || editing) return;
        var stage = (sender as FrameworkElement)?.Tag is TaskStage priority ? priority : TaskStage.ImportantUrgent;
        var details = EditTask(null, stage);
        if (details is not null) await model.AddAsync(details.Title, details.Description, details.Deadline, details.Stage, details.TimerDeadline);
    }
    private TaskDetailsViewModel? EditTask(BoardTask? task, TaskStage initialStage = TaskStage.ImportantUrgent)
    {
        if (editing) return null;
        editing = true;
        try
        {
            // A focused modal editor leaves the desktop widget itself nonactivating.
            var details = new TaskDetailsViewModel(task, model.Columns);
            if (task is null) details.Stage = initialStage;
            var dialog = new TaskDetailsWindow(details);
            return dialog.ShowDialog() == true ? details : null;
        }
        finally { editing = false; }
    }
    private async Task OpenTaskAsync(BoardTask task)
    {
        var details = EditTask(task);
        if (details is not null) await model.UpdateAsync(task.Id, details.Title, details.Description, details.Deadline, details.Stage, details.TimerDeadline);
    }
    private void CancelTaskPress()
    {
        var card = pressedTaskCard;
        pressedTaskCard = null;
        dragStart = null;
        if (card?.IsMouseCaptured == true) card.ReleaseMouseCapture();
    }
    private void OnTaskLostMouseCapture(object sender, MouseEventArgs e)
    {
        if (ReferenceEquals(sender, pressedTaskCard)) CancelTaskPress();
    }
    private void OnTaskMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (FindButton(e.OriginalSource as DependencyObject) is not null) return;
        CancelTaskPress();
        dragStart = Controls.TaskDragPreview.ScreenCursorPosition();
        pressedTaskCard = (FrameworkElement)sender;
        // Keep receiving movement even when a quick gesture leaves the card before drag starts.
        if (e.ButtonState == MouseButtonState.Pressed) pressedTaskCard.CaptureMouse();
        e.Handled = true;
    }
    private async void OnTaskMouseUp(object sender, MouseButtonEventArgs e)
    {
        var cursor = Controls.TaskDragPreview.ScreenCursorPosition();
        bool clicked = dragStart is not null && ReferenceEquals(sender, pressedTaskCard) && cursor is { } point
            && new Rect(pressedTaskCard.RenderSize).Contains(pressedTaskCard.PointFromScreen(point));
        CancelTaskPress();
        if (!clicked || FindButton(e.OriginalSource as DependencyObject) is not null) return;
        if (sender is FrameworkElement { DataContext: BoardTask task })
        {
            e.Handled = true;
            await OpenTaskAsync(task);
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
        if (e.LeftButton != MouseButtonState.Pressed) { CancelTaskPress(); return; }
        if (dragStart is not { } start || sender is not FrameworkElement { DataContext: BoardTask task } card) return;
        var cursor = Controls.TaskDragPreview.ScreenCursorPosition();
        if (cursor is not { } point) return;
        var delta = point - start;
        var dpi = VisualTreeHelper.GetDpi(card);
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance * dpi.DpiScaleX
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance * dpi.DpiScaleY) return;
        CancelTaskPress();
        var preview = new Controls.TaskDragPreview(card, card.PointFromScreen(start));
        double originalOpacity = (double)card.GetAnimationBaseValue(OpacityProperty);
        GiveFeedbackEventHandler feedback = (_, _) => preview.UpdatePosition();
        try
        {
            preview.ShowFloating();
            preview.UpdatePosition();
            preview.Lift();
            FadeDragSource(card, .3);
            card.GiveFeedback += feedback;
            DragDrop.DoDragDrop(card, new DataObject(DragFormat, task.Id.ToString()), DragDropEffects.Move | DragDropEffects.Copy);
        }
        finally
        {
            card.GiveFeedback -= feedback;
            FadeDragSource(card, originalOpacity);
            preview.Dispose();
            SetDropHighlight(activeDropZone, false);
            activeDropZone = null;
        }
    }
    private static void FadeDragSource(FrameworkElement card, double opacity)
    {
        double from = card.Opacity;
        card.Opacity = opacity;
        card.BeginAnimation(OpacityProperty, AppearanceAnimation.CanAnimate && card.IsVisible
            ? AppearanceAnimation.CreateFade(from, opacity) : null);
    }
    private bool TryTask(DragEventArgs e, out Guid id)
    {
        id = Guid.Empty;
        if (!e.Data.GetDataPresent(DragFormat) || !Guid.TryParse(e.Data.GetData(DragFormat) as string, out var parsed)) return false;
        id = parsed;
        return model.Columns.Any(c => c.Tasks.Any(t => t.Id == parsed));
    }
    internal TaskColumn? DropColumnAt(Point point)
    {
        if (!new Rect(new Size(ActualWidth, ActualHeight)).Contains(point)) return null;
        if (Kind == TaskWidgetKind.Backlog) return model.Columns[0];
        if (Kind == TaskWidgetKind.Completed) return model.Columns[5];
        var local = TranslatePoint(point, MatrixContent);
        if (local.Y < -8 || MatrixContent.ActualWidth <= 0 || MatrixContent.ActualHeight <= 0) return null;
        int index = (local.Y < MatrixContent.ActualHeight / 2 ? 0 : 2) + (local.X < MatrixContent.ActualWidth / 2 ? 0 : 1);
        return model.Columns[index + 1];
    }
    private static Border? FindDropZone(DependencyObject root, TaskColumn column)
    {
        if (root is Border { Name: "DropZone" } border && ReferenceEquals(border.DataContext, column)) return border;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindDropZone(VisualTreeHelper.GetChild(root, i), column) is { } found) return found;
        return null;
    }
    private void OnWindowDragOver(object sender, DragEventArgs e)
    {
        var cursor = Controls.TaskDragPreview.ScreenCursorPosition();
        var target = DropColumnAt(cursor is { } point ? PointFromScreen(point) : e.GetPosition(this));
        bool importing = e.Data.GetData("Wideska.CalendarEvent") is EventItem;
        e.Effects = target is not null && (importing ? model.CanImportTo(target.Stage) : TryTask(e, out var taskId) && model.CanMoveTo(taskId, target.Stage))
            ? (importing ? DragDropEffects.Copy : DragDropEffects.Move) : DragDropEffects.None;
        if (e.Effects == DragDropEffects.None) target = null;
        Controls.TaskDragPreview.Active?.SetDestinationColor(target is null ? null : (Color)ColorConverter.ConvertFromString(target.Color));
        if (!ReferenceEquals(activeDropZone?.DataContext, target))
        {
            SetDropHighlight(activeDropZone, false);
            activeDropZone = target is null ? null : FindDropZone(BoardSurface, target);
            SetDropHighlight(activeDropZone, true);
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
    internal static void SetDropHighlight(Border? zone, bool active)
    {
        // Keep the theme's resting surface intact, even when a fade is interrupted.
        if (zone?.Child is not Grid grid) return;
        foreach (var layer in grid.Children.OfType<Border>())
        {
            double opacity = layer.Name switch
            {
                "DropTint" => .16,
                "DropWash" => .85,
                "DropHighlight" => 1,
                _ => 0
            };
            if (opacity > 0) AnimateDropOpacity(layer, active ? opacity : 0);
        }
    }
    private static void AnimateDropOpacity(Border ring, double target)
    {
        double from = ring.Opacity;
        ring.BeginAnimation(OpacityProperty, null);
        ring.Opacity = target;
        if (SystemParameters.ClientAreaAnimation)
            ring.BeginAnimation(OpacityProperty, new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(target > 0 ? 160 : 280))
                { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, FillBehavior = FillBehavior.Stop });
    }
    private void OnWindowDragLeave(object sender, DragEventArgs e)
    {
        var cursor = Controls.TaskDragPreview.ScreenCursorPosition();
        if (cursor is { } point && new Rect(new Size(ActualWidth, ActualHeight)).Contains(PointFromScreen(point))) return;
        Controls.TaskDragPreview.Active?.SetDestinationColor(null);
        SetDropHighlight(activeDropZone, false);
        activeDropZone = null;
    }
    private async void OnWindowDrop(object sender, DragEventArgs e)
    {
        var cursor = Controls.TaskDragPreview.ScreenCursorPosition();
        var column = DropColumnAt(cursor is { } point ? PointFromScreen(point) : e.GetPosition(this));
        SetDropHighlight(activeDropZone, false);
        activeDropZone = null;
        e.Handled = true;
        e.Effects = DragDropEffects.None;
        if (column is not null && e.Data.GetData("Wideska.CalendarEvent") is EventItem item && model.CanImportTo(column.Stage))
        {
            e.Effects = DragDropEffects.Copy;
            await model.ImportEventAsync(item, column.Stage);
        }
        else if (column is not null && TryTask(e, out var id) && model.CanMoveTo(id, column.Stage))
        {
            e.Effects = DragDropEffects.Move;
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
        edit.Click += async (_, _) => await OpenTaskAsync(task);
        menu.Items.Add(edit);
        var delete = new MenuItem { Header = AppLocalization.Text("Delete task"), Foreground = new SolidColorBrush(Color.FromRgb(255, 115, 133)) };
        delete.SetResourceReference(StyleProperty, "TrayMenuItem");
        delete.Click += async (_, _) =>
        {
            var column = model.Columns.FirstOrDefault(c => c.Tasks.Any(t => t.Id == task.Id));
            if (column is not null) FadeOutgoingTasks(column);
            await model.DeleteAsync(task.Id);
        };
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
        string edge = (sender as FrameworkElement)?.Tag as string ?? "E";
        if (host?.IsAttached == true) { host.Resize(edge, e.HorizontalChange, e.VerticalChange); return; }
        double width = Math.Max(MinWidth, Width + (edge == "W" ? -e.HorizontalChange : edge == "E" ? e.HorizontalChange : 0));
        double height = Math.Max(MinHeight, Height + (edge == "N" ? -e.VerticalChange : edge == "S" ? e.VerticalChange : 0));
        if (edge == "W") Left += Width - width;
        if (edge == "N") Top += Height - height;
        Width = width; Height = height;
    }
}
