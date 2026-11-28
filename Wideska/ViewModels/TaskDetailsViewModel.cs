using Wideska.Infrastructure;
using Wideska.Models;

namespace Wideska.ViewModels;

public sealed class TaskDetailsViewModel : ObservableObject
{
    private string title;
    private string description;
    private DateTime? deadline;
    public TaskDetailsViewModel(BoardTask? task = null)
    {
        title = task?.Title ?? "";
        description = task?.Description ?? "";
        deadline = task?.Deadline;
    }
    public string Title { get => title; set { if (Set(ref title, value)) Changed(nameof(CanSave)); } }
    public string Description { get => description; set => Set(ref description, value); }
    public DateTime? Deadline { get => deadline; set => Set(ref deadline, value); }
    public bool CanSave => !string.IsNullOrWhiteSpace(Title);
}
