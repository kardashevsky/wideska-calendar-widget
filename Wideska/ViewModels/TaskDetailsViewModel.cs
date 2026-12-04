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
        TaskStage.ImportantUrgent => "2 days",
        TaskStage.UrgentNotImportant => "3 days",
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
    public TaskDetailsViewModel(BoardTask? task = null, IReadOnlyList<TaskColumn>? columns = null)
    {
        title = task?.Title ?? "";
        description = task?.Description ?? "";
        deadline = task?.Deadline;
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
        ShowPriority = task is null && columns is not null;
    }
    public string Title { get => title; set { if (Set(ref title, value)) Changed(nameof(CanSave)); } }
    public string Description { get => description; set => Set(ref description, value); }
    public DateTime? Deadline { get => deadline; set => Set(ref deadline, value); }
    public TaskStage Stage
    {
        get => stage;
        set { if (Set(ref stage, value)) foreach (var choice in PriorityButtons) choice.Select(choice.Column.Stage == value); }
    }
    public IReadOnlyList<TaskColumn> PriorityChoices { get; }
    public IReadOnlyList<TaskPriorityChoice> PriorityButtons { get; }
    public ICommand TogglePriorityCommand { get; }
    public bool ShowPriority { get; }
    public bool CanSave => !string.IsNullOrWhiteSpace(Title);
}
