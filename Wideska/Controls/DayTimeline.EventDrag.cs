using System.Windows;
using System.Windows.Input;
using Wideska.ViewModels;

namespace Wideska.Controls;

public sealed partial class DayTimeline
{
    private EventItem? pressedEvent;
    private Point? eventPressPoint;
    private Rect pressedEventBounds;
    private Point eventGrabOffset;
    private bool eventDragConsumed;
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        eventDragConsumed = false;
        var position = TaskDragPreview.ScreenCursorPosition() is { } point ? PointFromScreen(point) : e.GetPosition(this);
        var hit = ItemAt(position);
        if (TryBeginEventResize(position)) { pressedEvent = null; eventPressPoint = null; e.Handled = true; return; }
        pressedEvent = hit.Event;
        pressedEventBounds = hit.Bounds;
        position.Y += DisplayedVerticalOffset - (scrollOwner?.VerticalOffset ?? 0);
        if (position.Y < DisplayedVerticalOffset + headerHeight) position.Y -= DisplayedVerticalOffset;
        eventGrabOffset = position - (Vector)hit.Bounds.TopLeft;
        eventPressPoint = TaskDragPreview.ScreenCursorPosition();
        if (pressedEvent is not null && !string.IsNullOrEmpty(pressedEvent.EventId))
        {
            CaptureMouse(); e.Handled = true;
        }
        base.OnMouseLeftButtonDown(e);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (eventResize is not null)
        {
            if (e.LeftButton != MouseButtonState.Pressed) FinishEventResize(false);
            else if (TaskDragPreview.ScreenCursorPosition() is { } resizePoint) UpdateEventResize(PointFromScreen(resizePoint));
            return;
        }
        if (e.LeftButton != MouseButtonState.Pressed || pressedEvent is null || eventPressPoint is not { } start) return;
        if (TaskDragPreview.ScreenCursorPosition() is not { } cursor) return;
        var delta = cursor - start;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var item = pressedEvent;
        pressedEvent = null; eventPressPoint = null; eventDragConsumed = true;
        ReleaseMouseCapture(); ClearHover();
        using var preview = new TaskDragPreview(this, item.Title, item.Color, pressedEventBounds.Size, eventGrabOffset);
        GiveFeedbackEventHandler feedback = (_, _) => preview.UpdatePosition();
        try
        {
            GiveFeedback += feedback; preview.ShowFloating(); preview.Lift();
            DragDrop.DoDragDrop(this, new DataObject("Wideska.CalendarEvent", item), DragDropEffects.Copy | DragDropEffects.Move);
        }
        finally { GiveFeedback -= feedback; pressedEvent = null; eventPressPoint = null; }
    }
}
