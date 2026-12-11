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
        var direct = new TaskBoardViewModel(new LocalStore(Path.Combine(directory, "direct-quadrant-creation")));
        await direct.InitializeAsync();
        foreach (var column in direct.Columns.Where(c => c.HasLimit))
        {
            int updates = 0;
            column.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TaskColumn.CanAddTask)) updates++; };
            for (int i = 0; i < 6; i++) await direct.AddAsync("Direct task " + i, "Description", stage: column.Stage);
            Check(column.Tasks.Count == 5 && !column.CanAddTask && updates == 5
                && column.Tasks.All(t => t.Stage == column.Stage && t.HasTimer) && direct.Columns[0].Tasks.Count == 0,
                "Direct creation must start the quadrant timer, bypass Backlog and hide Add New Task at capacity");
            await direct.DeleteAsync(column.Tasks[0].Id);
            Check(column.CanAddTask && updates == 6, "Freeing a quadrant slot must notify the UI to show its add button again");
        }
        Check(direct.Columns[0].CanAddTask && !direct.Columns[5].CanAddTask, "Backlog must allow creation while Completed must not offer it");
        foreach (var (priority, hours) in new[]
        {
            (TaskStage.ImportantUrgent, 48), (TaskStage.UrgentNotImportant, 72),
            (TaskStage.ImportantNotUrgent, 168), (TaskStage.Neither, 744)
        })
        {
            var before = DateTimeOffset.UtcNow;
            var draft = new TaskDetailsViewModel(columns: direct.Columns) { Stage = priority };
            Check(draft.TimerDeadline >= before.AddHours(hours) && draft.TimerDeadline <= DateTimeOffset.UtcNow.AddHours(hours)
                && draft.Deadline == draft.TimerDeadline?.LocalDateTime.Date,
                "Selecting a priority must fill the date and preserve its exact planning duration");
            Check(draft.IsImportant != draft.IsNotImportant && draft.IsUrgent != draft.IsNotUrgent,
                "Importance and urgency must each have exactly one selected state");
        }
        foreach (var (days, expectedStage) in new[]
        {
            (1, TaskStage.ImportantUrgent), (2, TaskStage.UrgentNotImportant),
            (4, TaskStage.ImportantNotUrgent), (12, TaskStage.Neither)
        })
        {
            var draft = new TaskDetailsViewModel(columns: direct.Columns) { Deadline = DateTime.Today.AddDays(days) };
            Check(draft.Stage == expectedStage && draft.IsImportant != draft.IsNotImportant && draft.IsUrgent != draft.IsNotUrgent
                && draft.TimerDeadline == new DateTimeOffset(DateTime.Today.AddDays(days + 1)),
                "Choosing a deadline date must select its priority using the end of that local day");
        }
        var syncStore = new LocalStore(Path.Combine(directory, "deadline-priority-sync"));
        var syncBoard = new TaskBoardViewModel(syncStore);
        await syncBoard.InitializeAsync();
        var precise = new TaskDetailsViewModel(columns: syncBoard.Columns) { Title = "Exact 48 hours", Stage = TaskStage.ImportantUrgent };
        await syncBoard.AddAsync(precise.Title, precise.Description, precise.Deadline, precise.Stage, precise.TimerDeadline);
        var preciseTask = syncBoard.Columns[1].Tasks.Single();
        var edit = new TaskDetailsViewModel(preciseTask, syncBoard.Columns) { Title = "Renamed without resetting timer" };
        await syncBoard.UpdateAsync(preciseTask.Id, edit.Title, edit.Description, edit.Deadline, edit.Stage, edit.TimerDeadline);
        Check(syncBoard.Columns[1].Tasks.Single().TimerDeadline == precise.TimerDeadline,
            "Editing only the task text must retain the exact automatic deadline");
        edit.Deadline = DateTime.Today.AddDays(4);
        await syncBoard.UpdateAsync(preciseTask.Id, edit.Title, edit.Description, edit.Deadline, edit.Stage, edit.TimerDeadline);
        var syncRestored = new TaskBoardViewModel(syncStore);
        await syncRestored.InitializeAsync();
        Check(syncRestored.Columns[2].Tasks.Single().Id == preciseTask.Id
            && syncRestored.Columns[2].Tasks.Single().TimerDeadline == edit.TimerDeadline,
            "Editing the deadline must move the task to its new priority and persist the exact timer across restart");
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
                picker.IsDropDownOpen = true;
                picker.ApplyTemplate();
                var popup = (Popup)picker.Template.FindName("PART_Popup", picker);
                var calendar = (Calendar)popup.Child;
                calendar.ApplyTemplate();
                calendar.UpdateLayout();
                Check(popup.IsOpen && Descendants(calendar).OfType<System.Windows.Controls.Primitives.CalendarDayButton>().Count() == 42,
                    "The styled date picker must open a complete six-week calendar");
                var calendarItem = (System.Windows.Controls.Primitives.CalendarItem)calendar.Template.FindName("PART_CalendarItem", calendar);
                var monthGrid = (Grid)calendarItem.Template.FindName("PART_MonthView", calendarItem);
                var weekdayLabels = monthGrid.Children.OfType<FrameworkElement>().Where(c => Grid.GetRow(c) == 0).ToList();
                Check(weekdayLabels.Count == 7 && weekdayLabels.All(c => c is TextBlock label && !string.IsNullOrWhiteSpace(label.Text)
                    || Descendants(c).OfType<TextBlock>().Any(t => !string.IsNullOrWhiteSpace(t.Text))),
                    "The date picker must show readable weekday headings above its day grid");
                var next = (Button)calendarItem.Template.FindName("PART_NextButton", calendarItem);
                int originalMonth = calendar.DisplayDate.Month;
                next.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(calendar.DisplayDate.Month == (originalMonth % 12) + 1, "Styled calendar navigation must change the displayed month");
                ((Button)calendarItem.Template.FindName("PART_PreviousButton", calendarItem)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                calendar.UpdateLayout();
                ((Button)calendarItem.Template.FindName("PART_HeaderButton", calendarItem)).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                Check(calendar.DisplayMode == CalendarMode.Year && ((Grid)calendarItem.Template.FindName("PART_YearView", calendarItem)).IsVisible,
                    "Clicking the calendar heading must open the month selector");
                calendar.DisplayMode = CalendarMode.Month;
                calendar.UpdateLayout();
                SavePreview(calendar, "task-date-picker");
                picker.IsDropDownOpen = false;
                SavePreview(dialog, "task-details");
                Check(dialog.HandleShortcut(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control),
                    "Ctrl+Enter must save the editor even when the description contains line breaks");
            }
            catch (Exception ex) { failure = ex; foreach (var picker in Descendants(dialog).OfType<DatePicker>()) picker.IsDropDownOpen = false; if (dialog.IsVisible) dialog.DialogResult = false; }
        }));
        bool? result = dialog.ShowDialog();
        if (failure is not null) throw failure;
        Check(result == true && editor.Deadline == date && editor.Description == "Edited description\nwith another line", "Saving the real modal must commit the entered description and deadline");
        foreach (bool save in new[] { true, false })
        {
            var draft = new TaskDetailsViewModel();
            var shortcutDialog = new Wideska.Views.TaskDetailsWindow(draft);
            _ = app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
            {
                try
                {
                    var title = (TextBox)shortcutDialog.FindName("TitleInput");
                    Check(title.IsKeyboardFocusWithin, "Opening the task editor must focus its title without a manual click");
                    title.Text = "Keyboard task";
                    Check(shortcutDialog.HandleShortcut(save ? System.Windows.Input.Key.Enter : System.Windows.Input.Key.Escape, System.Windows.Input.ModifierKeys.None),
                        "Title Enter and Escape must be handled without adding text or requiring a pointer");
                }
                catch (Exception ex) { failure = ex; shortcutDialog.DialogResult = false; }
            }));
            Check(shortcutDialog.ShowDialog() == save && (save ? draft.Title == "Keyboard task" : true),
                "Enter must save the title while Escape cancels the draft");
            if (save)
            {
                await syncBoard.AddAsync(draft.Title, draft.Description, draft.Deadline, draft.Stage, draft.TimerDeadline);
                Check(syncBoard.Columns[1].Tasks.Single().TimerDeadline == draft.TimerDeadline
                    && draft.TimerDeadline > DateTimeOffset.UtcNow.AddHours(48).AddMinutes(-1),
                    "Entering only a title and pressing Enter must create an important and urgent task with a 48-hour timer");
            }
            if (failure is not null) throw failure;
        }
        await direct.AddAsync("Fill urgent quadrant", stage: TaskStage.ImportantUrgent);
        Check(new TaskDetailsViewModel(direct.Columns[1].Tasks[0], direct.Columns).CanUseSelectedPriority,
            "An existing task must remain editable in its own full quadrant");
        var unselected = new TaskDetailsViewModel(columns: direct.Columns);
        Check(unselected.Stage == TaskStage.ImportantUrgent && unselected.IsImportant && unselected.IsUrgent
            && !unselected.IsNotImportant && !unselected.IsNotUrgent && unselected.TimerDeadline is not null,
            "New task drafts must default to important and urgent with a timer before selecting switches");
        var creation = new TaskDetailsViewModel(columns: direct.Columns) { Title = "Choose priority", Stage = TaskStage.ImportantUrgent };
        var priorityDialog = new Wideska.Views.TaskDetailsWindow(creation);
        _ = app.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(() =>
        {
            try
            {
                var buttons = Descendants(priorityDialog).OfType<RadioButton>().ToList();
                Check(buttons.Count == 4 && creation.ShowPriority && buttons.GroupBy(b => b.GroupName).Count() == 2
                    && buttons.GroupBy(b => b.GroupName).All(group => group.Count(b => b.IsChecked == true) == 1),
                    "New tasks must show two independent mutually exclusive pairs for importance and urgency");
                priorityDialog.HandleShortcut(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control);
                Check(priorityDialog.IsVisible, "A full selected quadrant must keep the draft open instead of losing the new task");
                ((RadioButton)priorityDialog.FindName("NotImportantChoice")).IsChecked = true;
                Check(creation.Stage == TaskStage.UrgentNotImportant && creation.IsUrgent && !creation.IsImportant,
                    "Changing importance must preserve urgency and select the 72-hour priority");
                ((RadioButton)priorityDialog.FindName("NotUrgentChoice")).IsChecked = true;
                Check(creation.Stage == TaskStage.Neither && creation.IsNotImportant && creation.IsNotUrgent,
                    "Selecting neither important nor urgent must select the 31-day priority");
                ((RadioButton)priorityDialog.FindName("ImportantChoice")).IsChecked = true;
                Check(creation.Stage == TaskStage.ImportantNotUrgent && creation.IsNotUrgent,
                    "Changing importance must preserve nonurgency and select the 7-day priority");
                ((RadioButton)priorityDialog.FindName("NotImportantChoice")).IsChecked = true;
                var automaticDeadline = creation.TimerDeadline;
                priorityDialog.HandleShortcut(System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Control);
                Check(creation.TimerDeadline == automaticDeadline && creation.Deadline == automaticDeadline?.LocalDateTime.Date,
                    "Saving the date picker must not replace the exact generated deadline with an end-of-day value");
            }
            catch (Exception ex) { failure = ex; priorityDialog.DialogResult = false; }
        }));
        bool? priorityResult = priorityDialog.ShowDialog();
        if (failure is not null) throw failure;
        Check(priorityResult == true && creation.Stage == TaskStage.Neither,
            "The editor must return the selected priority after allowing a full quadrant to be corrected");
    }
}
