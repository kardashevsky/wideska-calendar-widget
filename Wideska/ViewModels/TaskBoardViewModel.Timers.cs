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
    private static BoardTask StartTaskTimer(BoardTask task, TaskStage stage, DateTimeOffset now)
    {
        int days = stage switch
        {
            TaskStage.ImportantUrgent => 2,
            TaskStage.UrgentNotImportant => 3,
            TaskStage.ImportantNotUrgent => 7,
            TaskStage.Neither => 31,
            _ => 0
        };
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
                var urgentStage = timed.TimerDeadline <= now ? TaskStage.ImportantUrgent : timed.Stage switch
                {
                    TaskStage.ImportantNotUrgent => TaskStage.ImportantUrgent,
                    TaskStage.Neither => TaskStage.UrgentNotImportant,
                    _ => timed.Stage
                };
                if (urgentStage == timed.Stage || timed.TimerDeadline > now.AddDays(2)) continue;
                var target = Columns.Single(c => c.Stage == urgentStage);
                if (target.Tasks.Count >= QuadrantTaskLimit) { blocked = true; continue; }
                column.Tasks.Remove(timed);
                target.Tasks.Add(timed with { Stage = urgentStage });
                changed = true;
            }
            string capacityNotice = AppLocalization.Text("Urgent column is full. Free a slot to move due tasks automatically.");
            if (blocked) Notice = capacityNotice;
            else if (Notice == capacityNotice) Notice = "";
            if (changed) await SaveAsync();
        }
        finally { refreshingTimers = false; }
    }
}
