using System.Windows.Threading;
using Wideska.Models;
using Wideska.Services;

namespace Wideska.ViewModels;

public sealed partial class TaskBoardViewModel
{
    private DispatcherTimer? taskTimer;
    private int clockUsers;
    private bool refreshingTimers;
    private DateTimeOffset taskClock = DateTimeOffset.UtcNow;
    public DateTimeOffset TaskClock { get => taskClock; private set => Set(ref taskClock, value); }
    internal static int PlanningDays(TaskStage stage) => stage switch
    {
        TaskStage.ImportantUrgent => 2,
        TaskStage.UrgentNotImportant => 3,
        TaskStage.ImportantNotUrgent => 7,
        TaskStage.Neither => 31,
        _ => 0
    };
    private static BoardTask StartTaskTimer(BoardTask task, TaskStage stage, DateTimeOffset now)
    {
        int days = PlanningDays(stage);
        DateTimeOffset? deadline = days == 0 ? null : task.Deadline is { } date
            ? new DateTimeOffset(date.Date.AddDays(1)) : now.AddDays(days);
        return task with { Stage = stage, TimerDeadline = deadline };
    }
    public void StartTaskClock()
    {
        if (++clockUsers != 1) return;
        taskTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        taskTimer.Tick += OnTaskClockTick;
        taskTimer.Start();
    }
    public void StopTaskClock()
    {
        if (clockUsers == 0 || --clockUsers != 0 || taskTimer is null) return;
        taskTimer.Stop(); taskTimer.Tick -= OnTaskClockTick; taskTimer = null;
    }
    private async void OnTaskClockTick(object? sender, EventArgs e) => await RefreshTaskTimersAsync(DateTimeOffset.UtcNow);
    internal static TaskStage StageForRemainingTime(DateTimeOffset deadline, DateTimeOffset now)
    {
        var remaining = deadline - now;
        return remaining <= TimeSpan.FromHours(48) ? TaskStage.ImportantUrgent
            : remaining <= TimeSpan.FromHours(72) ? TaskStage.UrgentNotImportant
            : remaining <= TimeSpan.FromDays(7) ? TaskStage.ImportantNotUrgent
            : TaskStage.Neither;
    }
    private bool SortUrgentTasks()
    {
        var tasks = Columns.Single(c => c.Stage == TaskStage.ImportantUrgent).Tasks;
        var ordered = tasks.OrderBy(t => t.TimerDeadline ?? DateTimeOffset.MaxValue).ToArray();
        bool changed = false;
        for (int i = 0; i < ordered.Length; i++)
        {
            int current = tasks.IndexOf(ordered[i]);
            if (current == i) continue;
            tasks.Move(current, i);
            changed = true;
        }
        return changed;
    }
    internal async Task RefreshTaskTimersAsync(DateTimeOffset now)
    {
        if (!IsLoaded || refreshingTimers) return;
        refreshingTimers = true;
        try
        {
            TaskClock = now;
            bool changed = false, blocked = false;
            foreach (var column in Columns.Where(c => c.HasLimit))
            foreach (var task in column.Tasks.ToArray())
            {
                var timed = task.TimerDeadline is null ? StartTaskTimer(task, task.Stage, now) : task;
                if (!ReferenceEquals(timed, task)) { column.Tasks[column.Tasks.IndexOf(task)] = timed; changed = true; }
            }
            // Repeat only after a move: a task leaving a full quadrant can unblock another.
            bool moved;
            do
            {
                moved = false;
                blocked = false;
                var candidates = Columns.Where(c => c.HasLimit).SelectMany(c => c.Tasks)
                    .OrderBy(t => t.TimerDeadline).ToArray();
                foreach (var candidate in candidates)
                {
                    var source = Columns.Single(c => c.Tasks.Any(t => t.Id == candidate.Id));
                    var task = source.Tasks.Single(t => t.Id == candidate.Id);
                    var targetStage = StageForRemainingTime(task.TimerDeadline!.Value, now);
                    if (targetStage == task.Stage) continue;
                    var target = Columns.Single(c => c.Stage == targetStage);
                    if (target.Tasks.Count >= QuadrantTaskLimit)
                    {
                        // Exchange misplaced tasks without displacing tasks already in their correct range.
                        var displaced = target.Tasks.LastOrDefault(t => StageForRemainingTime(t.TimerDeadline!.Value, now) != targetStage);
                        if (displaced is null) { blocked = true; continue; }
                        target.Tasks.Remove(displaced);
                        source.Tasks.Remove(task);
                        source.Tasks.Add(displaced with { Stage = source.Stage });
                    }
                    else source.Tasks.Remove(task);
                    target.Tasks.Add(task with { Stage = targetStage });
                    moved = changed = true;
                }
            } while (moved);
            changed |= SortUrgentTasks();
            string capacityNotice = AppLocalization.Text("A priority quadrant is full. Free a slot to place tasks by deadline.");
            if (blocked) Notice = capacityNotice;
            else if (Notice == capacityNotice) Notice = "";
            if (changed) await SaveAsync();
        }
        finally { refreshingTimers = false; }
    }
}
