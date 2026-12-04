using Wideska.Models;

namespace Wideska.Providers;

public interface ICalendarEventWriter
{
    bool CanWriteEvents { get; }
    Task RequestWriteAccessAsync(CancellationToken token);
    Task<CalendarEvent> CreateEventAsync(CalendarInfo calendar, CalendarEventDraft draft, CancellationToken token);
    Task<CalendarEvent> MoveEventAsync(CalendarEvent item, DateTimeOffset start, CancellationToken token);
    Task<CalendarEvent> ResizeEventAsync(CalendarEvent item, DateTimeOffset end, CancellationToken token);
}
