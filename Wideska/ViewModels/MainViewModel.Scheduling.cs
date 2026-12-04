using System.Windows.Input;
using Wideska.Infrastructure;
using Wideska.Models;
using Wideska.Providers;
using Wideska.Services;

namespace Wideska.ViewModels;

public sealed partial class MainViewModel
{
    private string schedulingMessage = "";
    public string SchedulingMessage { get => schedulingMessage; private set { if (Set(ref schedulingMessage, value)) Changed(nameof(HasSchedulingMessage)); } }
    public bool HasSchedulingMessage => SchedulingMessage.Length > 0;
    public bool CanWriteEvents => Connected && provider is ICalendarEventWriter { CanWriteEvents: true };
    public ICommand DismissSchedulingMessageCommand { get; private set; } = null!;
    private void InitializeSchedulingCommands()
    {
        DismissSchedulingMessageCommand = new RelayCommand(_ => SchedulingMessage = "");
    }
    private async Task EnableCalendarWritingAsync()
    {
        if (!Connected || provider is not ICalendarEventWriter writer) return;
        await syncGate.WaitAsync(lifetimeToken);
        Busy = true;
        SchedulingMessage = AppLocalization.Text("Complete authorization in your browser to allow event creation.");
        try { await writer.RequestWriteAccessAsync(lifetimeToken); }
        catch (CalendarAuthorizationException ex) { await HandleAuthorizationFailureAsync(ex); SchedulingMessage = Status; return; }
        finally { Busy = false; Changed(nameof(CanWriteEvents)); syncGate.Release(); }
        await RefreshAsync();
        SchedulingMessage = CanWriteEvents ? "" : AppLocalization.Text("Google did not grant write access. Drop again to retry.");
    }
    public async Task ScheduleTaskAsync(BoardTask task, DateTime localTime)
    {
        if (!CanWriteEvents) { await EnableCalendarWritingAsync(); if (!CanWriteEvents) return; }
        if (provider is not ICalendarEventWriter writer) return;
        await syncGate.WaitAsync(lifetimeToken);
        Busy = true;
        SchedulingMessage = AppLocalization.Text("Creating event...");
        try
        {
            var calendar = Calendars.Select(c => c.Calendar).FirstOrDefault(c => c.Writable && string.Equals(c.Name.Trim(), "Personal", StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("The Personal calendar is missing or read-only.");
            var start = CalendarTime.FromLocal(localTime, CalendarTimeZoneId);
            var created = await writer.CreateEventAsync(calendar, new(task.Id, task.Title, "", start, start.AddHours(1)), lifetimeToken);
            var events = snapshot.Events.Where(e => e.Id != created.Id || e.CalendarId != created.CalendarId).Append(created).ToList();
            snapshot = snapshot with { Events = events };
            ReindexEvents(); Rebuild();
            try { await store.WriteAsync("calendar-cache.bin", snapshot, true, lifetimeToken); }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            { SchedulingMessage = AppLocalization.Text("Event created. The local cache could not be saved."); return; }
            SchedulingMessage = AppLocalization.Text("Event created in Google Calendar.");
        }
        catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested) { }
        catch (CalendarAuthorizationException ex) { await HandleAuthorizationFailureAsync(ex); SchedulingMessage = Status; }
        catch (OperationCanceledException) { SchedulingMessage = AppLocalization.Text("Creation was not confirmed. Drop on the same slot again to retry without duplicates."); }
        catch (Exception ex) { SchedulingMessage = AppLocalization.Text(ex.Message); }
        finally { Busy = false; syncGate.Release(); }
    }
    internal double GetEventDurationMinutes(EventItem item) => snapshot.Events.FirstOrDefault(e => e.Id == item.EventId && e.CalendarId == item.CalendarId) is { } original
        ? (original.End - original.Start).TotalMinutes : Math.Max(1, item.EndMinute - item.StartMinute);
    internal bool CanResizeCalendarEvent(EventItem item, DateTime day) => Connected && !Busy
        && Calendars.Any(c => c.Calendar.Id == item.CalendarId && c.Calendar.Writable)
        && snapshot.Events.FirstOrDefault(e => e.Id == item.EventId && e.CalendarId == item.CalendarId) is { AllDay: false } original
        && CalendarTime.Local(original.End, CalendarTimeZoneId) <= day.Date.AddDays(1);
    public Task MoveCalendarEventAsync(EventItem item, DateTime localTime) => UpdateCalendarEventTimeAsync(item, localTime, false);
    public Task ResizeCalendarEventAsync(EventItem item, DateTime localEnd) => UpdateCalendarEventTimeAsync(item, localEnd, true);
    private async Task UpdateCalendarEventTimeAsync(EventItem item, DateTime localTime, bool resize)
    {
        if (!CanWriteEvents) { await EnableCalendarWritingAsync(); if (!CanWriteEvents) return; }
        if (provider is not ICalendarEventWriter writer) return;
        await syncGate.WaitAsync(lifetimeToken);
        Busy = true;
        try
        {
            var original = snapshot.Events.FirstOrDefault(e => e.Id == item.EventId && e.CalendarId == item.CalendarId);
            if (original is null || original.AllDay) return;
            if (!Calendars.Any(c => c.Calendar.Id == original.CalendarId && c.Calendar.Writable))
                throw new InvalidOperationException("This calendar is read-only.");
            var time = CalendarTime.FromLocal(localTime, CalendarTimeZoneId);
            if (resize && time <= original.Start) throw new InvalidOperationException("The event must end after it starts.");
            var moved = resize ? await writer.ResizeEventAsync(original, time, lifetimeToken)
                : await writer.MoveEventAsync(original, time, lifetimeToken);
            snapshot = snapshot with { Events = snapshot.Events.Select(e => e.Id == moved.Id && e.CalendarId == moved.CalendarId ? moved : e).ToList() };
            ReindexEvents(); Rebuild();
            await store.WriteAsync("calendar-cache.bin", snapshot, true, lifetimeToken);
            SchedulingMessage = "";
        }
        catch (OperationCanceledException) when (lifetimeToken.IsCancellationRequested) { }
        catch (CalendarAuthorizationException ex) { await HandleAuthorizationFailureAsync(ex); SchedulingMessage = Status; }
        catch (Exception ex) { SchedulingMessage = AppLocalization.Text(ex.Message); }
        finally { Busy = false; syncGate.Release(); }
    }
    private async Task HandleAuthorizationFailureAsync(CalendarAuthorizationException ex)
    {
        SelectedEvent = null; SettingsOpen = false; Connected = false;
        snapshot = new([], [], default); eventsByDay.Clear(); Calendars.Clear(); Rebuild();
        Status = AppLocalization.Text(ex.Message);
        try { await store.DeleteAsync("calendar-cache.bin"); }
        catch (Exception cleanupError) when (cleanupError is System.IO.IOException or UnauthorizedAccessException)
        { Status += " " + AppLocalization.Text("Cached events could not be removed. Check file permissions."); }
    }
}
