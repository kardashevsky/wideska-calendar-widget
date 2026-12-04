using System.Windows;
using System.Windows.Media;
using Wideska.Controls;
using Wideska.Models;
using Wideska.ViewModels;

namespace Wideska;

public partial class MainWindow
{
    private bool schedulingDrop;
    private bool TryCalendarTaskDrop(DragEventArgs e, out BoardTask? task, out DateTime localTime, out Rect bounds)
    {
        task = null; localTime = default; bounds = Rect.Empty;
        if (quitting || schedulingDrop || !model.Connected || !model.IsDays || model.SettingsOpen || model.IsEventOpen || !Timeline.IsVisible
            || OutgoingCalendar.Source is not null) return false;
        if (e.Data.GetData("Wideska.CalendarEvent") is EventItem item && !item.AllDay)
            task = new BoardTask(Guid.Empty, item.Title, TaskStage.Backlog);
        else if (Guid.TryParse(e.Data.GetData("Wideska.TaskId") as string, out var id))
            task = taskBoardModel?.Columns.SelectMany(c => c.Tasks).FirstOrDefault(t => t.Id == id);
        if (task is null) return false;
        var cursor = TaskDragPreview.ScreenCursorPosition();
        double duration = e.Data.GetData("Wideska.CalendarEvent") is EventItem dragged ? model.GetEventDurationMinutes(dragged) : 60;
        return Timeline.TryGetDropSlot(cursor is { } point ? Timeline.PointFromScreen(point) : e.GetPosition(Timeline), out localTime, out bounds, duration);
    }
    private void InitializeCalendarTaskDrop()
    {
        Timeline.CanResizeEvent = model.CanResizeCalendarEvent;
        Timeline.EventResizeRequested += async (item, end) =>
        {
            if (quitting || schedulingDrop) return;
            schedulingDrop = true;
            try { await model.ResizeCalendarEventAsync(item, end); }
            catch (OperationCanceledException) when (quitting) { }
            catch (Exception ex) { model.ReportError(ex); }
            finally { schedulingDrop = false; ResetIdleReturnTimer(); }
        };
        AllowDrop = true;
        AddHandler(DragDrop.PreviewDragOverEvent, new DragEventHandler(OnCalendarTaskDragOver), true);
        AddHandler(DragDrop.PreviewDragEnterEvent, new DragEventHandler(OnCalendarTaskDragOver), true);
        AddHandler(DragDrop.PreviewDragLeaveEvent, new DragEventHandler(OnCalendarTaskDragLeave), true);
        AddHandler(DragDrop.PreviewDropEvent, new DragEventHandler(OnCalendarTaskDrop), true);
    }
    private void OnCalendarTaskDragOver(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("Wideska.TaskId") && !e.Data.GetDataPresent("Wideska.CalendarEvent")) return;
        ResetIdleReturnTimer();
        bool valid = TryCalendarTaskDrop(e, out _, out _, out var bounds);
        e.Effects = valid ? (e.Data.GetDataPresent("Wideska.CalendarEvent") ? DragDropEffects.Move : DragDropEffects.Copy) : DragDropEffects.None;
        Timeline.ShowSchedulingPreview(valid ? bounds : Rect.Empty);
        TaskDragPreview.Active?.SetDestinationColor(valid ? Color.FromRgb(101, 201, 239) : null);
        e.Handled = true;
    }
    private void OnCalendarTaskDragLeave(object sender, DragEventArgs e)
    {
        if (TaskDragPreview.ScreenCursorPosition() is { } point && new Rect(RenderSize).Contains(PointFromScreen(point))) return;
        Timeline.ShowSchedulingPreview(Rect.Empty);
        TaskDragPreview.Active?.SetDestinationColor(null);
    }
    private async void OnCalendarTaskDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent("Wideska.TaskId") && !e.Data.GetDataPresent("Wideska.CalendarEvent")) return;
        e.Handled = true;
        Timeline.ShowSchedulingPreview(Rect.Empty);
        if (!TryCalendarTaskDrop(e, out var task, out var localTime, out _)) { e.Effects = DragDropEffects.None; return; }
        e.Effects = e.Data.GetDataPresent("Wideska.CalendarEvent") ? DragDropEffects.Move : DragDropEffects.Copy;
        schedulingDrop = true;
        try
        {
            ResetIdleReturnTimer();
            if (e.Data.GetData("Wideska.CalendarEvent") is EventItem item) await model.MoveCalendarEventAsync(item, localTime);
            else await model.ScheduleTaskAsync(task!, localTime);
        }
        catch (OperationCanceledException) when (quitting) { }
        catch (Exception ex) { model.ReportError(ex); }
        finally { schedulingDrop = false; ResetIdleReturnTimer(); }
    }
}
