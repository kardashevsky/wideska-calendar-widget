using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Services;

namespace Wideska.ViewModels;

public sealed class TaskDetailsViewModel : ObservableObject
{
    private string title;
    private string description;
    private DateTime? deadline;
    private TaskStage stage;
    private readonly Guid? taskId;
    public DateTimeOffset? TimerDeadline { get; private set; }
    public TaskDetailsViewModel(BoardTask? task = null, IReadOnlyList<TaskColumn>? columns = null)
    {
        title = task?.Title ?? "";
        description = task?.Description ?? "";
        taskId = task?.Id;
        TimerDeadline = task?.TimerDeadline;
        deadline = task?.Deadline ?? task?.TimerDeadline?.LocalDateTime.Date;
        stage = task?.Stage ?? TaskStage.Backlog;
        PriorityChoices = columns?.Where(c => c.HasLimit).ToArray() ?? [];
        ShowPriority = columns is not null && task?.Stage != TaskStage.Done;
        if (task is null) Stage = TaskStage.ImportantUrgent;
    }
    public string Title { get => title; set { if (Set(ref title, value)) Changed(nameof(CanSave)); } }
    public string Description { get => description; set => Set(ref description, value); }
    public DateTime? Deadline
    {
        get => deadline;
        set
        {
            Set(ref deadline, value?.Date);
            TimerDeadline = deadline is { } date ? new DateTimeOffset(date.AddDays(1))
                : stage == TaskStage.Done ? null : DateTimeOffset.UtcNow.AddHours(48);
            if (stage != TaskStage.Done)
                SelectStage(TimerDeadline is { } end ? TaskBoardViewModel.StageForRemainingTime(end, DateTimeOffset.UtcNow) : TaskStage.ImportantUrgent);
        }
    }
    public TaskStage Stage
    {
        get => stage;
        set
        {
            if (stage == value) return;
            SelectStage(value);
            int days = TaskBoardViewModel.PlanningDays(value);
            TimerDeadline = days == 0 ? null : DateTimeOffset.UtcNow.AddDays(days);
            Set(ref deadline, TimerDeadline?.LocalDateTime.Date, nameof(Deadline));
        }
    }
    private void SelectStage(TaskStage value)
    {
        if (Set(ref stage, value, nameof(Stage)))
        {
            Changed(nameof(IsImportant)); Changed(nameof(IsNotImportant));
            Changed(nameof(IsUrgent)); Changed(nameof(IsNotUrgent)); Changed(nameof(DeadlineLabel));
        }
    }
    public bool IsImportant { get => Stage is TaskStage.ImportantUrgent or TaskStage.ImportantNotUrgent or TaskStage.Backlog; set { if (value) Stage = IsUrgent ? TaskStage.ImportantUrgent : TaskStage.ImportantNotUrgent; } }
    public bool IsNotImportant { get => Stage is TaskStage.UrgentNotImportant or TaskStage.Neither; set { if (value) Stage = IsUrgent ? TaskStage.UrgentNotImportant : TaskStage.Neither; } }
    public bool IsUrgent { get => Stage is TaskStage.ImportantUrgent or TaskStage.UrgentNotImportant or TaskStage.Backlog; set { if (value) Stage = IsImportant ? TaskStage.ImportantUrgent : TaskStage.UrgentNotImportant; } }
    public bool IsNotUrgent { get => Stage is TaskStage.ImportantNotUrgent or TaskStage.Neither; set { if (value) Stage = IsImportant ? TaskStage.ImportantNotUrgent : TaskStage.Neither; } }
    public string DeadlineLabel => AppLocalization.Text(Stage switch
    {
        TaskStage.ImportantUrgent => "Next 48 hours",
        TaskStage.UrgentNotImportant => "Next 72 hours",
        TaskStage.ImportantNotUrgent => "7 days",
        TaskStage.Neither => "31 days",
        _ => ""
    });
    public bool CanUseSelectedPriority => Stage == TaskStage.Backlog || PriorityChoices.Any(c => c.Stage == Stage
        && (c.CanAddTask || c.Tasks.Any(t => t.Id == taskId)));
    public IReadOnlyList<TaskColumn> PriorityChoices { get; }
    public bool ShowPriority { get; }
    public bool CanSave => !string.IsNullOrWhiteSpace(Title);
}
