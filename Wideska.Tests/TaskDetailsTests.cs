using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static async Task TestTaskDetailsAndLimitsAsync(Application app, string directory, bool includeUi)
    {
        var store = new LocalStore(Path.Combine(directory, "task-details"));
        var legacyId = Guid.NewGuid();
        await store.WriteAsync(TaskBoardViewModel.StorageFile, new { Tasks = new[] { new { Id = legacyId, Title = "Legacy task", Stage = TaskStage.Backlog } } }, true);
        var board = new TaskBoardViewModel(store);
        await board.InitializeAsync();
        var legacy = board.Columns[0].Tasks.Single();
        Check(legacy.Description == "" && legacy.Deadline is null, "Tasks saved before details were introduced must still load");
        var date = new DateTime(2026, 12, 15);
        await board.UpdateAsync(legacyId, "Detailed task", "First paragraph\n\nSecond paragraph", date.AddHours(12));
        await board.RenameAsync(legacyId, "Renamed detailed task");
        var restored = new TaskBoardViewModel(store);
        await restored.InitializeAsync();
        var detailed = restored.Columns[0].Tasks.Single();
        Check(detailed.Description == "First paragraph\n\nSecond paragraph" && detailed.Deadline == date && detailed.Title == "Renamed detailed task",
            "Details, paragraphs and date-only deadlines must persist and survive renaming");
        await board.UpdateAsync(legacyId, detailed.Title, detailed.Description, null);
        restored = new TaskBoardViewModel(store);
        await restored.InitializeAsync();
        Check(restored.Columns[0].Tasks.Single().Deadline is null, "An optional deadline must be removable");
        var overLimitStore = new LocalStore(Path.Combine(directory, "existing-over-limit"));
        await overLimitStore.WriteAsync(TaskBoardViewModel.StorageFile, new TaskBoardSnapshot
            { Tasks = Enumerable.Range(0, 6).Select(i => new BoardTask(Guid.NewGuid(), "Existing task " + i, TaskStage.ImportantUrgent)).ToList() }, true);
        var overLimitBoard = new TaskBoardViewModel(overLimitStore);
        await overLimitBoard.InitializeAsync();
        Check(overLimitBoard.Columns[1].Tasks.Count == 6, "Introducing a limit must never discard existing tasks above that limit");
        foreach (var stage in new[] { TaskStage.ImportantUrgent, TaskStage.ImportantNotUrgent, TaskStage.UrgentNotImportant, TaskStage.Neither })
        {
            var ids = new List<Guid>();
            for (int i = 0; i < 6; i++)
            {
                await board.AddAsync("Capacity task " + i, "Description", date);
                ids.Add(board.Columns[0].Tasks.Last().Id);
                await board.MoveAsync(ids.Last(), stage);
            }
            var target = board.Columns.Single(c => c.Stage == stage);
            Check(target.Tasks.Count == 5 && board.Columns[0].Tasks.Any(t => t.Id == ids[5]) && !board.CanMoveTo(ids[5], stage) && board.Notice.Length > 0,
                "Every quadrant must reject a sixth task without removing it from Backlog");
            Check(board.CanMoveTo(ids[0], stage), "An existing task in a full quadrant must not be rejected as a new arrival");
            await board.MoveAsync(ids[0], TaskStage.Done);
            await board.MoveAsync(ids[5], stage);
            Check(target.Tasks.Count == 5 && target.Tasks.Any(t => t.Id == ids[5]) && board.Notice == "", "Freeing a slot must allow the next task to enter");
        }
        for (int i = 0; i < 7; i++) await board.AddAsync("Unscheduled task " + i);
        Check(board.Columns[0].Tasks.Count > 5, "Backlog must remain unlimited");
        foreach (var task in board.Columns[0].Tasks.ToArray()) await board.MoveAsync(task.Id, TaskStage.Done);
        Check(board.Columns[^1].Tasks.Count > 5, "Done must remain unlimited");
        var editor = new TaskDetailsViewModel(detailed);
        editor.Title = "   ";
        Check(!editor.CanSave && detailed.Title == "Renamed detailed task", "Blank titles must be invalid and editor changes must not mutate the original task before saving");
        if (!includeUi) return;
        if (!app.Resources.Contains("Caption")) app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/Wideska;component/Resources/Styles.xaml") });
        editor.Title = "Edited in modal";
        var dialog = new Wideska.Views.TaskDetailsWindow(editor);
        Exception? failure = null;
        _ = app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                var inputs = Descendants(dialog).OfType<TextBox>().Where(t => t.MaxLength is 1000 or 10000).ToList();
                Check(inputs.Count == 2 && inputs.All(t => t.ActualWidth > 100), "The modal must display separate usable title and description fields");
                inputs.Single(t => t.MaxLength == 10000).Text = "Edited description\nwith another line";
                var picker = Descendants(dialog).OfType<DatePicker>().Single();
                var saveButton = Descendants(dialog).OfType<Button>().Single(b => b.IsDefault);
                picker.Text = "not-a-date";
                saveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(dialog.IsVisible, "Invalid deadline text must keep the editor open without crashing or saving");
                picker.SelectedDate = null;
                picker.SelectedDate = date;
                picker.Text = date.ToString("d", AppLocalization.Culture);
                SavePreview(dialog, "task-details");
                saveButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            }
            catch (Exception ex) { failure = ex; if (dialog.IsVisible) dialog.DialogResult = false; }
        }));
        bool? result = dialog.ShowDialog();
        if (failure is not null) throw failure;
        Check(result == true && editor.Deadline == date && editor.Description == "Edited description\nwith another line", "Saving the real modal must commit the entered description and deadline");
    }
}
