using System.IO;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static async Task TestTaskTimersAsync(string directory)
    {
        var store = new LocalStore(Path.Combine(directory, "task-timers"));
        var board = new TaskBoardViewModel(store);
        await board.InitializeAsync();
        foreach (var (stage, days) in new[] { (TaskStage.ImportantUrgent, 2), (TaskStage.UrgentNotImportant, 3), (TaskStage.ImportantNotUrgent, 7), (TaskStage.Neither, 31) })
        {
            await board.AddAsync(stage.ToString());
            var task = board.Columns[0].Tasks.Single();
            var before = DateTimeOffset.UtcNow;
            await board.MoveAsync(task.Id, stage);
            var scheduled = board.Columns.Single(c => c.Stage == stage).Tasks.Single();
            Check(scheduled.HasTimer && scheduled.TimerDeadline >= before.AddDays(days)
                && scheduled.TimerDeadline <= DateTimeOffset.UtcNow.AddDays(days), "Each quadrant must use its maximum planning horizon");
        }
        var important = board.Columns[2].Tasks.Single();
        var deadline = important.TimerDeadline!.Value;
        await board.RefreshTaskTimersAsync(deadline.AddDays(-2).AddSeconds(-1));
        Check(board.Columns[2].Tasks.Single().Id == important.Id, "A nonurgent task must remain in place before the two-day threshold");
        await board.RefreshTaskTimersAsync(deadline.AddDays(-2));
        var promoted = board.Columns[1].Tasks.Single(t => t.Id == important.Id);
        Check(promoted.TimerDeadline == deadline && promoted.Stage == TaskStage.ImportantUrgent,
            "Promotion at exactly two days must preserve the original deadline and importance");
        var neither = board.Columns[4].Tasks.Single();
        await board.RefreshTaskTimersAsync(neither.TimerDeadline!.Value.AddDays(-2));
        Check(board.Columns[3].Tasks.Any(t => t.Id == neither.Id && t.TimerDeadline == neither.TimerDeadline),
            "Neither tasks must become urgent without becoming important");
        var reopened = new TaskBoardViewModel(store);
        await reopened.InitializeAsync();
        Check(reopened.Columns[1].Tasks.Single(t => t.Id == important.Id).TimerDeadline == deadline,
            "Restarting must restore the absolute deadline without resetting the countdown");
        await reopened.MoveAsync(important.Id, TaskStage.Done);
        Check(!reopened.Columns[5].Tasks.Single().HasTimer, "Completed tasks must stop displaying their timer");

        var capacityStore = new LocalStore(Path.Combine(directory, "full-urgent-timers"));
        var now = DateTimeOffset.UtcNow;
        var waiting = new BoardTask(Guid.NewGuid(), "Waiting", TaskStage.ImportantNotUrgent, TimerDeadline: now.AddHours(12));
        var urgent = Enumerable.Range(0, 5).Select(i => new BoardTask(Guid.NewGuid(), "Urgent " + i, TaskStage.ImportantUrgent, TimerDeadline: now.AddDays(1))).ToList();
        await capacityStore.WriteAsync(TaskBoardViewModel.StorageFile, new TaskBoardSnapshot { Tasks = [.. urgent, waiting] }, true);
        var full = new TaskBoardViewModel(capacityStore);
        await full.InitializeAsync();
        Check(full.Columns[1].Tasks.Count == 5 && full.Columns[2].Tasks.Single().Id == waiting.Id && full.Notice.Length > 0,
            "Automatic promotion must respect capacity and retain blocked tasks with a notice");
        await full.DeleteAsync(urgent[0].Id);
        await full.RefreshTaskTimersAsync(now.AddMinutes(1));
        Check(full.Columns[1].Tasks.Any(t => t.Id == waiting.Id) && full.Columns[2].Tasks.Count == 0 && full.Notice.Length == 0,
            "Blocked tasks must be promoted on the next timer check after a slot becomes available");
        var overdue = new Wideska.Converters.TaskCountdownConverter().Convert([now.AddMinutes(-65), now], typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture);
        Check(overdue.Equals("−01:05"), "Overdue countdowns must remain visible with the elapsed overdue time");
        var urgency = new Wideska.Converters.TaskUrgencyConverter();
        System.Windows.Media.SolidColorBrush UrgencyAt(double hours, string part = "Background") =>
            (System.Windows.Media.SolidColorBrush)urgency.Convert([now.AddHours(hours), now], typeof(System.Windows.Media.Brush), part, System.Globalization.CultureInfo.InvariantCulture);
        Check(UrgencyAt(72).Color.A < UrgencyAt(36).Color.A && UrgencyAt(36).Color != UrgencyAt(12).Color && UrgencyAt(12).Color != UrgencyAt(-1).Color,
            "Timer emphasis must distinguish distant, approaching, imminent and overdue deadlines");
        Check(UrgencyAt(-1, "Foreground").Color == System.Windows.Media.Colors.White && UrgencyAt(1).IsFrozen,
            "Overdue badges must retain readable contrast and reuse frozen brushes without ongoing animations");
    }
}
