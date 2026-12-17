using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
    private static async Task RunTaskBoardSuiteAsync(Application app)
    {
        string directory = Path.Combine(Path.GetTempPath(), "Wideska-tasks-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try { await TestTaskBoardAsync(app, directory, true); await TestCalendarSchedulingAsync(directory); }
        finally { Directory.Delete(directory, true); }
    }
    private static async Task TestTaskBoardAsync(Application app, string directory, bool includeUi)
    {
        await TestTaskTimersAsync(directory);
        var store = new LocalStore(Path.Combine(directory, "task-board"));
        var board = new TaskBoardViewModel(store);
        await Task.WhenAll(board.InitializeAsync(), board.InitializeAsync(), board.InitializeAsync());
        Check(board.IsLoaded && board.Columns.Count == 6 && board.Columns.All(c => c.Tasks.Count == 0), "A new board must have six empty destinations, without sample or calendar data");
        await board.AddAsync("   ");
        Check(board.Columns[0].Tasks.Count == 0, "Blank tasks must be rejected");
        await board.AddAsync("  Prepare quarterly plan  ");
        var task = board.Columns[0].Tasks.Single();
        Check(task.Title == "Prepare quarterly plan" && task.Id != Guid.Empty, "New tasks must start in backlog with trimmed text and stable identity");
        foreach (var stage in Enum.GetValues<TaskStage>())
        {
            await board.MoveAsync(task.Id, stage);
            Check(board.Columns.Sum(c => c.Tasks.Count) == 1 && board.Columns.Single(c => c.Stage == stage).Tasks.Single().Id == task.Id,
                "Moving a task must preserve identity without duplicates across every quadrant and Done");
        }
        await board.MoveAsync(task.Id, TaskStage.Done);
        await board.MoveAsync(task.Id, TaskStage.Backlog);
        await board.MoveAsync(Guid.NewGuid(), TaskStage.Done);
        await board.MoveAsync(task.Id, (TaskStage)999);
        Check(board.Columns[0].Tasks.Single().Id == task.Id, "Done must be reversible and unrelated or invalid drag payloads must not change the board");
        await board.RenameAsync(task.Id, "Revised quarterly plan");
        board.Placement = new(-200, 100, 980, 620);
        board.BacklogPlacement = new(-550, 100, 320, 420);
        board.CompletedPlacement = new(-550, 540, 320, 360);
        await board.SaveAsync();
        var restored = new TaskBoardViewModel(store);
        await Task.WhenAll(restored.InitializeAsync(), restored.InitializeAsync(), restored.InitializeAsync());
        await restored.InitializeAsync();
        Check(restored.Columns[0].Tasks.Single() == new BoardTask(task.Id, "Revised quarterly plan", TaskStage.Backlog)
            && restored.Placement == board.Placement && restored.BacklogPlacement == board.BacklogPlacement && restored.CompletedPlacement == board.CompletedPlacement,
            "Tasks and each window's independent geometry must survive restart without duplicate initialization");
        var bytes = await File.ReadAllBytesAsync(Path.Combine(directory, "task-board", TaskBoardViewModel.StorageFile));
        Check(!System.Text.Encoding.UTF8.GetString(bytes).Contains("Revised quarterly plan"), "Personal tasks must use encrypted local storage");
        foreach (var stage in Enum.GetValues<TaskStage>())
        {
            await board.AddAsync("Delete this temporary task");
            var temporaryTask = board.Columns[0].Tasks.Last();
            await board.MoveAsync(temporaryTask.Id, stage);
            await board.DeleteAsync(temporaryTask.Id);
            var afterDeletion = new TaskBoardViewModel(store);
            await afterDeletion.InitializeAsync();
            Check(afterDeletion.Columns.SelectMany(c => c.Tasks).Select(t => t.Id).SequenceEqual(new[] { task.Id }),
                "Deleting from Backlog, any quadrant or Done must persist without deleting unrelated tasks");
        }
        await board.DeleteAsync(Guid.NewGuid());
        Check(board.Columns.Sum(c => c.Tasks.Count) == 1, "Deleting an unknown task must be harmless");
        for (int i = 0; i < 2; i++)
        {
            await board.AddAsync("Completed task to clear");
            await board.MoveAsync(board.Columns[0].Tasks.Last().Id, TaskStage.Done);
        }
        await board.ClearCompletedAsync();
        await board.ClearCompletedAsync();
        var cleared = new TaskBoardViewModel(store);
        await cleared.InitializeAsync();
        Check(cleared.Columns[5].Tasks.Count == 0 && cleared.Columns[0].Tasks.Single().Id == task.Id,
            "Clearing completed tasks must persist, preserve active tasks and allow an empty list");
        string blocked = Path.Combine(directory, "blocked-task-store");
        var failing = new TaskBoardViewModel(new LocalStore(blocked));
        await failing.InitializeAsync();
        await File.WriteAllTextAsync(blocked, "not a directory");
        await failing.AddAsync("Keep this unsaved task");
        Check(failing.Error.Length > 0 && failing.Columns[0].Tasks.Count == 1, "Write errors must remain visible without dropping the unsaved task");
        File.Delete(blocked);
        await failing.SaveAsync();
        Check(failing.Error.Length == 0, "Retry must persist pending tasks after the storage failure is resolved");
        string language = AppLocalization.Culture.TwoLetterISOLanguageName;
        try
        {
            AppLocalization.Apply("ru");
            Check(board.Columns[1].Title == "Важные и Срочные" && board.Columns[1].Hint == "1–2 дня"
                && board.Columns[3].Hint == "2–3 дня" && board.Columns[4].Hint == "7–31 день",
                "Task priorities and planning horizons must have intact Russian translations");
        }
        finally { AppLocalization.Apply(language == "ru" ? "ru" : "en"); }
        await TestTaskDetailsAndLimitsAsync(app, directory, includeUi);
        if (!includeUi) return;
        await board.AddAsync("A longer task title that should wrap naturally inside a narrow backlog column");
        await board.AddAsync("Review priorities");
        await board.MoveAsync(task.Id, TaskStage.ImportantUrgent);
        await board.AddAsync("Completed milestone");
        var completedId = board.Columns[0].Tasks.Last().Id;
        await board.MoveAsync(completedId, TaskStage.Done);
        if (!app.Resources.Contains("Caption")) app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Wideska;component/Resources/Styles.xaml") });
        var window = new Wideska.Views.TaskBoardWindow(board, attachToDesktop: false);
        var backlogWindow = new Wideska.Views.TaskBoardWindow(board, false, Wideska.Views.TaskWidgetKind.Backlog);
        var completedWindow = new Wideska.Views.TaskBoardWindow(board, false, Wideska.Views.TaskWidgetKind.Completed);
        window.Show(); backlogWindow.Show(); completedWindow.Show();
        try
        {
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            window.UpdateLayout();
            var columns = Descendants(window).OfType<ContentControl>().Where(c => c.Content is TaskColumn).ToList();
            Check(columns.Count == 4 && columns.All(c => c.ActualWidth > 100 && c.ActualHeight > 80), "The matrix window must render only its four quadrants");
            var dropTargets = Descendants(window).OfType<Border>().Where(b => b.Name == "DropZone" && b.AllowDrop).ToList();
            Check(dropTargets.Count == 4 && dropTargets.All(b => b.DataContext is TaskColumn), "All four quadrants must accept drag and drop");
            foreach (var zone in dropTargets)
            {
                var surface = zone.Background;
                var outline = zone.BorderBrush;
                for (int pass = 0; pass < 2; pass++)
                {
                    Wideska.Views.TaskBoardWindow.SetDropHighlight(zone, true);
                    Wideska.Views.TaskBoardWindow.SetDropHighlight(zone, false);
                }
                Check(surface is SolidColorBrush { Color.A: > 0 } && ReferenceEquals(surface, zone.Background)
                    && ReferenceEquals(outline, zone.BorderBrush) && zone.ReadLocalValue(Border.BackgroundProperty) == DependencyProperty.UnsetValue,
                    "Repeated drag feedback must preserve each quadrant's visible, theme-controlled surface");
            }
            Check(backlogWindow.IsVisible && completedWindow.IsVisible && ReferenceEquals(window.DataContext, backlogWindow.DataContext)
                && ReferenceEquals(window.DataContext, completedWindow.DataContext), "All three task windows must share one live board model");
            foreach (var taskWindow in new[] { window, backlogWindow, completedWindow })
                Check(Equals(ResizeThumbAt(taskWindow, new Point(taskWindow.ActualWidth - 2, taskWindow.ActualHeight / 2))?.Tag, "E")
                    && Equals(ResizeThumbAt(taskWindow, new Point(taskWindow.ActualWidth / 2, 2))?.Tag, "N")
                    && ResizeThumbAt(taskWindow, new Point(taskWindow.ActualWidth - 12, taskWindow.ActualHeight / 2)) is null,
                    "Resize input must target the outermost task window edges instead of inner panel borders");
            var backlogTarget = Descendants(backlogWindow).OfType<Border>().Single(b => b.Name == "DropZone");
            var doneTarget = Descendants(completedWindow).OfType<Border>().Single(b => b.Name == "DropZone");
            var clearCompletedButton = (Button)completedWindow.FindName("ClearCompletedButton");
            Check(Descendants(clearCompletedButton).OfType<System.Windows.Shapes.Path>().Any(p => p.IsVisible && p.ActualWidth > 0 && p.ActualHeight > 0)
                && !Descendants(clearCompletedButton).OfType<TextBlock>().Any(t => t.Text.Contains("System.Windows")),
                "The trash button must render its vector icon instead of the Path object's type name");
            Check(clearCompletedButton.IsVisible && clearCompletedButton.IsEnabled
                && !((Button)backlogWindow.FindName("ClearCompletedButton")).IsVisible,
                "Only the completed widget must expose the clear button when completed tasks exist");
            Check(backlogTarget.AllowDrop && backlogTarget.DataContext is TaskColumn { Stage: TaskStage.Backlog }
                && doneTarget.AllowDrop && doneTarget.DataContext is TaskColumn { Stage: TaskStage.Done }, "Backlog and completed tasks must be independent drop destinations");
            Check(backlogWindow.DropColumnAt(new Point(12, 12))?.Stage == TaskStage.Backlog
                && completedWindow.DropColumnAt(new Point(12, 12))?.Stage == TaskStage.Done,
                "Backlog and completed windows must accept tasks over their headings as well as their lists");
            var matrixGrid = (Grid)window.FindName("MatrixContent");
            foreach (var row in new[] { -1, 1 }) foreach (var column in new[] { -1, 1 })
            {
                var point = matrixGrid.TranslatePoint(new Point(matrixGrid.ActualWidth / 2 + column, matrixGrid.ActualHeight / 2 + row), window);
                var stage = row < 0 ? column < 0 ? TaskStage.ImportantUrgent : TaskStage.ImportantNotUrgent
                    : column < 0 ? TaskStage.UrgentNotImportant : TaskStage.Neither;
                Check(window.DropColumnAt(point)?.Stage == stage, "The gaps between quadrants must resolve to the nearest destination instead of rejecting drops");
            }
            if (savePreviews)
            {
            window.Left = 20; window.Top = 20;
            backlogWindow.Left = 650; backlogWindow.Top = 20;
            completedWindow.Left = 650; completedWindow.Top = 500;
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var dragCard = Descendants(backlogWindow).OfType<Border>().First(b => b.DataContext is BoardTask && ReferenceEquals(b.Style, backlogWindow.FindResource("BoardCard")));
            var dragTask = (BoardTask)dragCard.DataContext;
            var sourcePoint = dragCard.PointToScreen(new Point(dragCard.ActualWidth / 2, dragCard.ActualHeight / 2));
            var destinationPoint = completedWindow.PointToScreen(new Point(12, 12));
            var priorCursor = Wideska.Controls.TaskDragPreview.ScreenCursorPosition();
            backlogWindow.Topmost = true;
            completedWindow.Topmost = true;
            int sourcePresses = 0, targetDragEvents = 0; string targetFeedback = "";
            backlogWindow.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, new System.Windows.Input.MouseButtonEventHandler((_, _) => sourcePresses++), true);
            completedWindow.AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler((_, e) => { targetDragEvents++; targetFeedback = e.Effects + " at " + e.GetPosition(completedWindow); }), true);
            try
            {
                await Task.Run(async () =>
                {
                    SetCursorPos((int)sourcePoint.X, (int)sourcePoint.Y);
                    mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                    try
                    {
                        await Task.Delay(100);
                        SetCursorPos((int)destinationPoint.X, (int)destinationPoint.Y);
                        await Task.Delay(120);
                        SetCursorPos((int)destinationPoint.X, (int)destinationPoint.Y);
                        await Task.Delay(160);
                    }
                    finally { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); }
                });
                for (int wait = 0; wait < 50 && !board.Columns[5].Tasks.Any(t => t.Id == dragTask.Id); wait++) await Task.Delay(20);
                Console.WriteLine($"Cross-window drag: presses={sourcePresses}, target events={targetDragEvents}, source={sourcePoint}, target={destinationPoint}, feedback={targetFeedback}");
                Check(board.Columns[5].Tasks.Any(t => t.Id == dragTask.Id), "A real mouse drag across windows must complete a task when released over the Done heading");
                await board.MoveAsync(dragTask.Id, TaskStage.Backlog);
            }
            finally
            {
                mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
                backlogWindow.Topmost = false;
                completedWindow.Topmost = false;
                if (priorCursor is { } oldCursor) SetCursorPos((int)oldCursor.X, (int)oldCursor.Y);
            }
            }
            var transferTask = board.Columns[0].Tasks.First();
            await board.MoveAsync(transferTask.Id, TaskStage.Done);
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(!board.Columns[0].Tasks.Any(t => t.Id == transferTask.Id)
                && Descendants(completedWindow).OfType<Border>().Any(b => b.DataContext is BoardTask item && item.Id == transferTask.Id),
                "Moving a task to Done must update the other window without copying it");
            await board.MoveAsync(transferTask.Id, TaskStage.Backlog);
            var activeIds = board.Columns.Take(5).SelectMany(c => c.Tasks).Select(t => t.Id).ToHashSet();
            clearCompletedButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await board.SaveAsync();
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(board.Columns[5].Tasks.Count == 0 && !clearCompletedButton.IsEnabled
                && activeIds.SetEquals(board.Columns.Take(5).SelectMany(c => c.Tasks).Select(t => t.Id)),
                "The trash button must clear only completed tasks and disable itself when empty");
            Check(!clearCompletedButton.IsHitTestVisible, "The empty trash action must stop accepting clicks immediately");
            for (int i = 0; i < 30 && clearCompletedButton.IsVisible; i++) await Task.Delay(10);
            Check(!clearCompletedButton.IsVisible, "Clearing Done must hide the trash action");
            var outgoing = Descendants(doneTarget).OfType<Image>().Single(i => i.Name == "OutgoingTasks");
            for (int i = 0; i < 30 && outgoing.Source is not null; i++) await Task.Delay(10);
            Check(!outgoing.IsVisible && outgoing.Source is null, "Clearing Done must release the outgoing viewport after fading");
            await board.MoveAsync(transferTask.Id, TaskStage.Done);
            await board.MoveAsync(transferTask.Id, TaskStage.Backlog);
            await board.MoveAsync(transferTask.Id, TaskStage.Done);
            await Task.Delay(220);
            Check(clearCompletedButton.IsVisible && clearCompletedButton.IsHitTestVisible && clearCompletedButton.Opacity == 1,
                "A reversed fade must leave the trash action visible and clickable for the first completed task");
            await board.MoveAsync(transferTask.Id, TaskStage.Backlog);
            for (int i = 0; i < 30 && clearCompletedButton.IsVisible; i++) await Task.Delay(10);
            Check(!clearCompletedButton.IsVisible, "Moving the last task out of Done must also hide the trash action");
            SavePreview(backlogWindow, "backlog-widget");
            SavePreview(completedWindow, "completed-widget");
            Check(!window.ShowInTaskbar && !window.ShowActivated, "The task board must retain widget presentation without initial activation");
            var taskMenuButton = Descendants(window).OfType<Button>().First(b => b.DataContext is BoardTask);
            taskMenuButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            Check(taskMenuButton.ContextMenu?.Items.OfType<MenuItem>().Select(i => i.Header as string)
                .SequenceEqual(new[] { AppLocalization.Text("Edit task"), AppLocalization.Text("Delete task") }) == true,
                "The task menu must offer editing and deletion without status choices");
            taskMenuButton.ContextMenu!.IsOpen = false;
            var taskCard = Descendants(window).OfType<Border>().First(b => b.DataContext is BoardTask && ReferenceEquals(b.Style, window.FindResource("BoardCard")));
            var originalCardTransform = taskCard.RenderTransform;
            var snapshot = Wideska.Controls.TaskDragPreview.CaptureCardSnapshot(taskCard);
            Check(snapshot.IsFrozen && ReferenceEquals(taskCard.RenderTransform, originalCardTransform),
                "A drag snapshot must be immutable and must preserve the live card's hover transform");
            var edgePixel = new byte[4];
            snapshot.CopyPixels(new Int32Rect(2, snapshot.PixelHeight / 2, 1, 1), edgePixel, 4, 0);
            Check(edgePixel[3] == 255, "The snapshot must retain the full left edge without the live card's margin or hover clipping");
            using (var preview = new Wideska.Controls.TaskDragPreview(taskCard, new Point(12, 12)))
            {
                preview.ShowFloating();
                preview.UpdatePosition();
                preview.Lift();
                preview.SetDestinationColor(Color.FromRgb(101, 201, 239));
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                Check(System.Windows.PresentationSource.FromVisual(preview) is System.Windows.Interop.HwndSource { Handle: var handle } && handle != IntPtr.Zero && !preview.IsHitTestVisible,
                    "The held-card preview must have its own noninteractive surface so it can follow a task between windows");
                await Task.Delay(240);
                var dpi = VisualTreeHelper.GetDpi(preview);
                var previewImage = new System.Windows.Media.Imaging.RenderTargetBitmap((int)Math.Ceiling(preview.ActualWidth * dpi.DpiScaleX),
                    (int)Math.Ceiling(preview.ActualHeight * dpi.DpiScaleY), dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
                previewImage.Render(preview);
                var pixels = new byte[previewImage.PixelWidth * previewImage.PixelHeight * 4];
                previewImage.CopyPixels(pixels, previewImage.PixelWidth * 4, 0);
                Check(Enumerable.Range(0, pixels.Length / 4).Count(i => pixels[i * 4 + 3] > 200 && pixels[i * 4] > 180
                    && pixels[i * 4 + 1] > 150 && pixels[i * 4 + 2] < 130) > previewImage.PixelWidth * previewImage.PixelHeight / 3,
                    "The held card's background must adopt the destination color without tinting its text bitmap");
                Check(ReferenceEquals(taskCard.RenderTransform, originalCardTransform)
                    && taskCard.DataContext is BoardTask { Stage: TaskStage.ImportantUrgent }, "Hovering another destination must not change the source task before a drop");
                Check(Enumerable.Range(0, previewImage.PixelWidth).All(x => pixels[x * 4 + 3] == 0
                    && pixels[((previewImage.PixelHeight - 1) * previewImage.PixelWidth + x) * 4 + 3] == 0)
                    && Enumerable.Range(0, previewImage.PixelHeight).All(y => pixels[(y * previewImage.PixelWidth) * 4 + 3] == 0
                    && pixels[(y * previewImage.PixelWidth + previewImage.PixelWidth - 1) * 4 + 3] == 0),
                    "The lifted and tilted preview must fit inside its surface without clipped edges");
                SavePreview(preview, "held-task-card");
            }
            Check(Wideska.Controls.TaskDragPreview.Active is null, "Ending a drag preview must release the shared cross-window feedback reference");
            bool detailsOpened = false;
            _ = app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                var modal = app.Windows.OfType<Wideska.Views.TaskDetailsWindow>().FirstOrDefault();
                detailsOpened = modal?.IsVisible == true;
                if (modal is not null) modal.DialogResult = false;
            }));
            taskMenuButton.ContextMenu!.Items.OfType<MenuItem>().First().RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Check(detailsOpened, "Editing a task must open its details; cancelling must leave its data intact");
            window.Close();
            Check(!window.IsVisible && ReferenceEquals(window.DataContext, board), "Closing the task board must hide it while retaining its tasks for restoration");
            window.ShowWidget();
            Check(window.IsVisible && !window.ShowActivated, "The tray action must restore the task board without requesting activation");
            SavePreview(window, "task-board-prototype");
            window.Width = window.MinWidth; window.Height = window.MinHeight;
            await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Check(columns.All(c => c.ActualWidth > 100 && c.ActualHeight > 80), "The matrix must remain usable at minimum widget dimensions");
            SavePreview(window, "task-board-compact");
            double previousWidth = window.Width, previousHeight = window.Height;
            var resizeEdges = Descendants(window).OfType<System.Windows.Controls.Primitives.Thumb>().Where(t => t.Tag is string).ToList();
            resizeEdges.Single(t => Equals(t.Tag, "E")).RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(30, 40)
                { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
            Check(window.Width == previousWidth + 30 && window.Height == previousHeight,
                "A task widget's right edge must resize its width independently without a corner grip");
            resizeEdges.Single(t => Equals(t.Tag, "S")).RaiseEvent(new System.Windows.Controls.Primitives.DragDeltaEventArgs(30, 40)
                { RoutedEvent = System.Windows.Controls.Primitives.Thumb.DragDeltaEvent });
            Check(window.Width == previousWidth + 30 && window.Height == previousHeight + 40,
                "A task widget's bottom edge must resize its height independently");
        }
        finally { await window.SaveAndCloseAsync(); await backlogWindow.SaveAndCloseAsync(); await completedWindow.SaveAndCloseAsync(); }
        if (savePreviews)
        {
            // Validate the actual desktop surface as well as offscreen WPF rendering.
            board.Placement = new(20, 20, 1080, 620);
            var desktopWindow = new Wideska.Views.TaskBoardWindow(board);
            desktopWindow.ShowWidget();
            try
            {
                await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                await Task.Delay(150);
                using var inspection = new Wideska.Infrastructure.DesktopHost(desktopWindow);
                CaptureDesktopWidget(inspection.GetBounds());
            }
            finally { await desktopWindow.SaveAndCloseAsync(); }
        }
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject parent)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
