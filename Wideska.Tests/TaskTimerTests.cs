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
        static double Luminance(System.Windows.Media.Color color)
        {
            static double Linear(byte v) => v / 255d <= .04045 ? v / 255d / 12.92 : Math.Pow((v / 255d + .055) / 1.055, 2.4);
            return .2126 * Linear(color.R) + .7152 * Linear(color.G) + .0722 * Linear(color.B);
        }
        var designResources = new System.Windows.ResourceDictionary { Source = new Uri("pack://application:,,,/Wideska;component/Resources/Styles.xaml") };
        var ink = ((System.Windows.Media.SolidColorBrush)designResources["OnVividSurface"]).Color;
        var badgeConverter = new Wideska.Converters.TaskUrgencyConverter();
        var contrastClock = DateTimeOffset.UtcNow;
        foreach (var column in board.Columns)
        foreach (bool hover in new[] { false, true })
        foreach (bool badge in new[] { false, true })
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(column.Color);
            if (hover) color = System.Windows.Media.Color.FromRgb((byte)(color.R * .91), (byte)(color.G * .91), (byte)(color.B * .91));
            var textColor = ink;
            if (badge)
            {
                object[] values = [contrastClock.AddHours(24), contrastClock, column.Color];
                color = ((System.Windows.Media.SolidColorBrush)badgeConverter.Convert(values, typeof(System.Windows.Media.Brush), "Background", System.Globalization.CultureInfo.InvariantCulture)).Color;
                textColor = ((System.Windows.Media.SolidColorBrush)badgeConverter.Convert(values, typeof(System.Windows.Media.Brush), "Foreground", System.Globalization.CultureInfo.InvariantCulture)).Color;
            }
            Check((Math.Max(Luminance(color), Luminance(textColor)) + .05) / (Math.Min(Luminance(color), Luminance(textColor)) + .05) >= 4.5,
                "Task text must meet WCAG AA contrast on every priority color, including hovered cards and deadline badges");
        }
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
        Check(overdue.Equals("00:00:00"), "Expired countdowns must stop at zero without displaying negative elapsed time");
        var expiryStore = new LocalStore(Path.Combine(directory, "expired-task-timers"));
        var expiryDeadline = now.AddMinutes(1);
        var expiringTasks = new[] { TaskStage.ImportantNotUrgent, TaskStage.UrgentNotImportant, TaskStage.Neither }
            .Select(stage => new BoardTask(Guid.NewGuid(), stage.ToString(), stage, TimerDeadline: expiryDeadline)).ToList();
        await expiryStore.WriteAsync(TaskBoardViewModel.StorageFile, new TaskBoardSnapshot { Tasks = expiringTasks }, true);
        var expiryBoard = new TaskBoardViewModel(expiryStore);
        await expiryBoard.InitializeAsync();
        await expiryBoard.RefreshTaskTimersAsync(expiryDeadline);
        Check(expiryBoard.Columns[1].Tasks.Count == 3 && expiryBoard.Columns[1].Tasks.All(t => t.TimerDeadline == expiryDeadline)
            && expiryBoard.Columns.Skip(2).Take(3).All(c => c.Tasks.Count == 0),
            "Every expired matrix task must become important and urgent at the deadline without resetting its timer");
        var expiryRestored = new TaskBoardViewModel(expiryStore);
        await expiryRestored.InitializeAsync();
        Check(expiryRestored.Columns[1].Tasks.Select(t => t.Id).ToHashSet().SetEquals(expiringTasks.Select(t => t.Id)),
            "Promotion of expired tasks must survive restarting the widget");
        var blockedExpiry = full.Columns[1].Tasks.Single(t => t.Id == waiting.Id);
        await full.MoveAsync(blockedExpiry.Id, TaskStage.Neither);
        var neitherColumn = full.Columns[4];
        neitherColumn.Tasks[0] = neitherColumn.Tasks[0] with { TimerDeadline = now.AddSeconds(-1) };
        await full.AddAsync("Fill last urgent slot", stage: TaskStage.ImportantUrgent);
        await full.RefreshTaskTimersAsync(now);
        Check(full.Columns[1].Tasks.Count == 5 && neitherColumn.Tasks.Single().Id == waiting.Id && full.Notice.Length > 0,
            "Expired tasks must wait safely when the important and urgent quadrant is full");
        await full.DeleteAsync(urgent[1].Id);
        await full.RefreshTaskTimersAsync(now);
        Check(neitherColumn.Tasks.Count == 0 && full.Columns[1].Tasks.Any(t => t.Id == waiting.Id && t.TimerDeadline < now),
            "Expired tasks must move to important and urgent once capacity becomes available without restarting the timer");
        var countdown = new Wideska.Converters.TaskCountdownConverter();
        foreach (var (duration, expected) in new[]
        {
            (TimeSpan.FromDays(31), "31 " + AppLocalization.Text("days (one)")),
            (TimeSpan.FromHours(72), "3 " + AppLocalization.Text("days (few)")),
            (TimeSpan.FromHours(72).Add(TimeSpan.FromSeconds(1)), "4 " + AppLocalization.Text("days (few)")),
            (TimeSpan.FromHours(72).Subtract(TimeSpan.FromSeconds(1)), "71:59:59"),
            (new TimeSpan(2, 1, 2, 3), "49:02:03"),
            (TimeSpan.FromSeconds(9), "00:00:09"),
            (TimeSpan.Zero, "00:00:00")
        })
            Check(countdown.Convert([now + duration, now], typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture).Equals(expected),
                "Countdowns must show days at or above 72 hours and a clock below that threshold");
        string originalLanguage = AppLocalization.Culture.TwoLetterISOLanguageName;
        try
        {
            foreach (string language in new[] { "ru", "en" })
            {
                AppLocalization.Apply(language);
                foreach (var (days, russianLabel) in new[] { (3, "дня"), (5, "дней"), (11, "дней"), (14, "дней"), (21, "день"), (22, "дня"), (31, "день") })
                    Check(countdown.Convert([now.AddDays(days), now], typeof(string), null!, System.Globalization.CultureInfo.InvariantCulture)
                        .Equals($"{days} {(language == "ru" ? russianLabel : "days")}"),
                        "Day labels must be written in full with the correct Russian plural form and English translation");
            }
        }
        finally { AppLocalization.Apply(originalLanguage); }
        var urgency = new Wideska.Converters.TaskUrgencyConverter();
        System.Windows.Media.SolidColorBrush UrgencyAt(double hours, string part = "Background") =>
            (System.Windows.Media.SolidColorBrush)urgency.Convert([now.AddHours(hours), now], typeof(System.Windows.Media.Brush), part, System.Globalization.CultureInfo.InvariantCulture);
        Check(UrgencyAt(72).Color != UrgencyAt(36).Color && UrgencyAt(36).Color != UrgencyAt(12).Color && UrgencyAt(12).Color != UrgencyAt(-1).Color,
            "Timer emphasis must distinguish distant, approaching, imminent and overdue deadlines");
        Check(UrgencyAt(-1, "Foreground").Color == System.Windows.Media.Colors.White && UrgencyAt(1).IsFrozen,
            "Overdue badges must retain readable contrast and reuse frozen brushes without ongoing animations");
        foreach (var column in board.Columns)
        foreach (int hours in new[] { 72, 36, 12, -1 })
        {
            object[] values = [now.AddHours(hours), now, column.Color];
            var background = ((System.Windows.Media.SolidColorBrush)urgency.Convert(values, typeof(System.Windows.Media.Brush), "Background", System.Globalization.CultureInfo.InvariantCulture)).Color;
            var foreground = ((System.Windows.Media.SolidColorBrush)urgency.Convert(values, typeof(System.Windows.Media.Brush), "Foreground", System.Globalization.CultureInfo.InvariantCulture)).Color;
            var original = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(column.Color);
            Check(Math.Abs(background.R * original.G - background.G * original.R) <= 255 && Math.Abs(background.G * original.B - background.B * original.G) <= 255,
                "Countdown and date badges must retain their task's hue at every urgency level");
            Check((Math.Max(Luminance(background), Luminance(foreground)) + .05) / (Math.Min(Luminance(background), Luminance(foreground)) + .05) >= 4.5,
                "Task-colored deadline badges must keep readable text at every urgency level");
        }
    }
}
