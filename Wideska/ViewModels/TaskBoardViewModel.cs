using System.Collections.ObjectModel;
using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Services;

namespace Wideska.ViewModels;

public sealed class TaskColumn : ObservableObject
{
    private readonly string title;
    private readonly string hint;
    public TaskColumn(TaskStage stage, string title, string hint, string color)
    {
        Stage = stage; this.title = title; this.hint = hint; Color = color;
        Tasks.CollectionChanged += (_, _) => Changed(nameof(CanAddTask));
    }
    public TaskStage Stage { get; }
    public bool HasLimit => Stage is not (TaskStage.Backlog or TaskStage.Done);
    public bool CanAddTask => Stage == TaskStage.Backlog || HasLimit && Tasks.Count < TaskBoardViewModel.QuadrantTaskLimit;
    public string Title => AppLocalization.Text(title);
    public string Hint => AppLocalization.Text(hint);
    public string Color { get; }
    public ObservableCollection<BoardTask> Tasks { get; } = [];
    public void RefreshLabels() { Changed(nameof(Title)); Changed(nameof(Hint)); }
}

public sealed partial class TaskBoardViewModel(LocalStore store) : ObservableObject
{
    public const string StorageFile = "task-board.bin";
    public const int QuadrantTaskLimit = 5;
    private string error = "";
    private string notice = "";
    public string Error { get => error; private set => Set(ref error, value); }
    public string Notice { get => notice; private set => Set(ref notice, value); }
    public bool IsLoaded { get; private set; }
    public ScreenPlacement? Placement { get; set; }
    public ScreenPlacement? BacklogPlacement { get; set; }
    public ScreenPlacement? CompletedPlacement { get; set; }
    private Task? initialization;
    public IReadOnlyList<TaskColumn> Columns { get; } = [
        new(TaskStage.Backlog, "Backlog", "Capture tasks before prioritizing", "#94BFFF"),
        new(TaskStage.ImportantUrgent, "Q1 — Important and urgent", "1–2 days", "#F6568A"),
        new(TaskStage.ImportantNotUrgent, "Q2 — Important and not urgent", "3–7 days", "#38CFFF"),
        new(TaskStage.UrgentNotImportant, "Q3 — Not important and urgent", "2–3 days", "#FFBE3D"),
        new(TaskStage.Neither, "Q4 — Not important and not urgent", "7–31 days", "#B39DFF"),
        new(TaskStage.Done, "Done", "Drop completed tasks here", "#36DFA6")
    ];
    public Task InitializeAsync() => IsLoaded ? Task.CompletedTask
        : initialization is { IsCompleted: false } ? initialization : initialization = LoadAsync();
    private async Task LoadAsync()
    {
        if (IsLoaded) return;
        try
        {
            var saved = await store.ReadAsync<TaskBoardSnapshot>(StorageFile, true);
            foreach (var task in saved?.Tasks ?? [])
            {
                if (task is null || task.Id == Guid.Empty || string.IsNullOrWhiteSpace(task.Title)
                    || Columns.Any(c => c.Tasks.Any(t => t.Id == task.Id))) continue;
                var stage = Enum.IsDefined(task.Stage) ? task.Stage : TaskStage.Backlog;
                Columns.Single(c => c.Stage == stage).Tasks.Add(task with { Stage = stage, Description = task.Description ?? "", Deadline = task.Deadline?.Date });
            }
            Placement = saved?.Placement;
            BacklogPlacement = saved?.BacklogPlacement;
            CompletedPlacement = saved?.CompletedPlacement;
            IsLoaded = true;
            Error = "";
            await RefreshTaskTimersAsync(DateTimeOffset.UtcNow);
        }
        catch (Exception) { Error = AppLocalization.Text("Unable to load tasks. Reopen the widget to retry."); }
    }
    public async Task AddAsync(string title, string description = "", DateTime? deadline = null, TaskStage stage = TaskStage.Backlog, DateTimeOffset? timerDeadline = null)
    {
        if (!CanImportTo(stage) || stage == TaskStage.Done || string.IsNullOrWhiteSpace(title)) return;
        var task = StartTaskTimer(new(Guid.NewGuid(), title.Trim()[..Math.Min(title.Trim().Length, 1000)], stage,
            description.Trim()[..Math.Min(description.Trim().Length, 10000)], deadline?.Date), stage, DateTimeOffset.UtcNow);
        Columns.Single(c => c.Stage == stage).Tasks.Add(timerDeadline is not null && task.HasTimer
            ? task with { TimerDeadline = timerDeadline } : task);
        await SaveAsync();
    }
    public bool CanMoveTo(Guid id, TaskStage stage)
    {
        var target = Columns.FirstOrDefault(c => c.Stage == stage);
        return IsLoaded && target is not null && Columns.Any(c => c.Tasks.Any(t => t.Id == id))
            && (target.Tasks.Any(t => t.Id == id) || !target.HasLimit || target.Tasks.Count < QuadrantTaskLimit);
    }
    public bool CanImportTo(TaskStage stage) => IsLoaded && Columns.Any(c => c.Stage == stage && (!c.HasLimit || c.Tasks.Count < QuadrantTaskLimit));
    public async Task ImportEventAsync(EventItem item, TaskStage stage)
    {
        if (!CanImportTo(stage)) return;
        var column = Columns.Single(c => c.Stage == stage);
        column.Tasks.Add(StartTaskTimer(new(Guid.NewGuid(), item.Title, stage, item.Description), stage, DateTimeOffset.UtcNow));
        await SaveAsync();
    }
    public async Task MoveAsync(Guid id, TaskStage stage)
    {
        if (!IsLoaded || !Enum.IsDefined(stage)) return;
        var source = Columns.FirstOrDefault(c => c.Tasks.Any(t => t.Id == id));
        var task = source?.Tasks.FirstOrDefault(t => t.Id == id);
        if (task is null || source!.Stage == stage) return;
        if (!CanMoveTo(id, stage)) { Notice = AppLocalization.Text("Each matrix quadrant can contain up to 5 tasks."); return; }
        Notice = "";
        source.Tasks.Remove(task);
        Columns.Single(c => c.Stage == stage).Tasks.Add(StartTaskTimer(task, stage, DateTimeOffset.UtcNow));
        await SaveAsync();
    }
    public async Task RenameAsync(Guid id, string title)
    {
        var task = Columns.SelectMany(c => c.Tasks).FirstOrDefault(t => t.Id == id);
        if (task is not null) await UpdateAsync(id, title, task.Description, task.Deadline);
    }
    public async Task UpdateAsync(Guid id, string title, string description, DateTime? deadline, TaskStage? stage = null, DateTimeOffset? timerDeadline = null)
    {
        if (!IsLoaded || string.IsNullOrWhiteSpace(title)) return;
        var column = Columns.FirstOrDefault(c => c.Tasks.Any(t => t.Id == id));
        if (column is null) return;
        int index = column.Tasks.ToList().FindIndex(t => t.Id == id);
        var existing = column.Tasks[index];
        var target = stage is { } selected ? Columns.FirstOrDefault(c => c.Stage == selected) : column;
        if (target is null) return;
        if (target != column && !CanMoveTo(id, target.Stage)) { Notice = AppLocalization.Text("Each matrix quadrant can contain up to 5 tasks."); return; }
        var updated = existing with { Title = title.Trim()[..Math.Min(title.Trim().Length, 1000)],
            Description = description.Trim()[..Math.Min(description.Trim().Length, 10000)], Deadline = deadline?.Date };
        if (existing.Deadline?.Date != deadline?.Date || target != column) updated = StartTaskTimer(updated, target.Stage, DateTimeOffset.UtcNow);
        updated = updated with { Stage = target.Stage, TimerDeadline = target.HasLimit ? timerDeadline ?? updated.TimerDeadline : null };
        if (target == column) column.Tasks[index] = updated;
        else { column.Tasks.RemoveAt(index); target.Tasks.Add(updated); }
        await SaveAsync();
    }
    public async Task DeleteAsync(Guid id)
    {
        if (!IsLoaded) return;
        var column = Columns.FirstOrDefault(c => c.Tasks.Any(t => t.Id == id));
        var task = column?.Tasks.FirstOrDefault(t => t.Id == id);
        if (task is null) return;
        column!.Tasks.Remove(task);
        Notice = "";
        await SaveAsync();
    }
    public async Task ClearCompletedAsync()
    {
        if (!IsLoaded) return;
        var completed = Columns.Single(c => c.Stage == TaskStage.Done);
        if (completed.Tasks.Count == 0) return;
        completed.Tasks.Clear();
        await SaveAsync();
    }
    public async Task SaveAsync()
    {
        if (!IsLoaded) return;
        SortUrgentTasks();
        try
        {
            await store.WriteAsync(StorageFile, new TaskBoardSnapshot { Tasks = Columns.SelectMany(c => c.Tasks).ToList(), Placement = Placement,
                BacklogPlacement = BacklogPlacement, CompletedPlacement = CompletedPlacement }, true);
            Error = "";
        }
        catch (Exception) { Error = AppLocalization.Text("Tasks could not be saved. Use Retry before exiting."); }
    }
}
