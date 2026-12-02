namespace Wideska.Models;

public enum TaskStage { Backlog, ImportantUrgent, ImportantNotUrgent, UrgentNotImportant, Neither, Done }

public sealed record BoardTask(Guid Id, string Title, TaskStage Stage, string Description = "", DateTime? Deadline = null, DateTimeOffset? TimerDeadline = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasTimer => TimerDeadline is not null && Stage is not (TaskStage.Backlog or TaskStage.Done);
}

public sealed class TaskBoardSnapshot
{
    public List<BoardTask> Tasks { get; set; } = [];
    public ScreenPlacement? Placement { get; set; }
    public ScreenPlacement? BacklogPlacement { get; set; }
    public ScreenPlacement? CompletedPlacement { get; set; }
}
