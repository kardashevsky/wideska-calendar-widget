using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Services;
using System.Windows.Input;

namespace Wideska.ViewModels;

public sealed class TaskPriorityChoice(TaskColumn column) : ObservableObject
{
    public TaskColumn Column { get; } = column;
    private bool selected;
    public bool IsSelected { get => selected; private set => Set(ref selected, value); }
    internal void Select(bool value) => IsSelected = value;
    public string DeadlineLabel => AppLocalization.Text(Column.Stage switch
    {
        TaskStage.ImportantUrgent => "Next 48 hours",
        TaskStage.UrgentNotImportant => "Next 72 hours",
        TaskStage.ImportantNotUrgent => "7 days",
        _ => "31 days"
    });
}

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
        PriorityButtons = PriorityChoices.Select(c => new TaskPriorityChoice(c)).ToArray();
        foreach (var choice in PriorityButtons) choice.Select(choice.Column.Stage == stage);
        TogglePriorityCommand = new RelayCommand(value =>
        {
            if (value is not TaskPriorityChoice choice) return;
            if (Stage == choice.Column.Stage) Stage = TaskStage.Backlog;
            else if (choice.Column.CanAddTask) Stage = choice.Column.Stage;
        });
        ShowPriority = columns is not null && task?.Stage != TaskStage.Done;
    }
    public string Title { get => title; set { if (Set(ref title, value)) Changed(nameof(CanSave)); } }
    public string Description { get => description; set => Set(ref description, value); }
    public DateTime? Deadline
    {
        get => deadline;
        set
        {
            if (!Set(ref deadline, value?.Date)) return;
            TimerDeadline = deadline is { } date ? new DateTimeOffset(date.AddDays(1)) : null;
            if (stage != TaskStage.Done)
                SelectStage(TimerDeadline is { } end ? TaskBoardViewModel.StageForRemainingTime(end, DateTimeOffset.UtcNow) : TaskStage.Backlog);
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
            foreach (var choice in PriorityButtons) choice.Select(choice.Column.Stage == value);
    }
    public bool CanUseSelectedPriority => Stage == TaskStage.Backlog || PriorityChoices.Any(c => c.Stage == Stage
        && (c.CanAddTask || c.Tasks.Any(t => t.Id == taskId)));
    public IReadOnlyList<TaskColumn> PriorityChoices { get; }
    public IReadOnlyList<TaskPriorityChoice> PriorityButtons { get; }
    public ICommand TogglePriorityCommand { get; }
    public bool ShowPriority { get; }
    public bool CanSave => !string.IsNullOrWhiteSpace(Title);
}
