using Wideska.Infrastructure;
using Wideska.Models;

namespace Wideska.ViewModels;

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
        PriorityChoices = columns?.Where(c => c.Stage != TaskStage.Done).ToArray() ?? [];
        ShowPriority = task is null && columns is not null;
    }
    public string Title { get => title; set { if (Set(ref title, value)) Changed(nameof(CanSave)); } }
    public string Description { get => description; set => Set(ref description, value); }
    public DateTime? Deadline { get => deadline; set => Set(ref deadline, value); }
    public TaskStage Stage { get => stage; set => Set(ref stage, value); }
    public IReadOnlyList<TaskColumn> PriorityChoices { get; }
    public bool ShowPriority { get; }
    public bool CanSave => !string.IsNullOrWhiteSpace(Title);
}
