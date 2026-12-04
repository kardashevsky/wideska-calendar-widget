using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Wideska.Controls;
using Wideska.Models;
using Wideska.Providers;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static async Task TestCalendarSchedulingAsync(string directory)
    {
        var calendar = new CalendarInfo("personal@example.com", "Personal", "#65C9EF", "Asia/Tokyo", false, "owner");
        var draft = new CalendarEventDraft(Guid.NewGuid(), "Plan <release>", "Description\nwith paragraphs", new DateTimeOffset(2026, 12, 3, 10, 30, 0, TimeSpan.FromHours(9)),
            new DateTimeOffset(2026, 12, 3, 11, 30, 0, TimeSpan.FromHours(9)));
        string eventId = draft.EventId(calendar.Id);
        Check(eventId.All(c => c is >= 'a' and <= 'v' or >= '0' and <= '9') && eventId.Length >= 5,
            "Idempotency identifiers must use Google's permitted base32hex alphabet");
        Check(eventId == draft.EventId(calendar.Id) && eventId != (draft with { Start = draft.Start.AddMinutes(30) }).EventId(calendar.Id),
            "Retrying the same slot must reuse its event ID while a different slot gets another ID");
        var store = new LocalStore(Path.Combine(directory, "calendar-writing"));
        await store.WriteAsync("google-token.bin", new GoogleCalendarProvider.TokenData("old", "refresh", DateTimeOffset.UtcNow.AddMinutes(-1), "client", "secret",
            "https://www.googleapis.com/auth/calendar.readonly https://www.googleapis.com/auth/calendar.events"), true);
        var handler = new EventWriteHandler { LoseFirstResponse = true };
        using var provider = new GoogleCalendarProvider(store, new HttpClient(handler));
        try { await provider.CreateEventAsync(calendar, draft, default); Check(false, "Simulated lost response must propagate"); }
        catch (HttpRequestException) { Check(true, "A lost response must remain retryable without another identifier"); }
        var created = await provider.CreateEventAsync(calendar, draft, default);
        Check(created.Id == eventId && handler.Events.Count == 1 && handler.Posts == 2 && handler.Gets == 1,
            "Retry after a lost POST response must recover the same remote event instead of duplicating it");
        Check(created.Start == draft.Start && created.End == draft.End && created.Description == draft.Description && created.Title == draft.Title,
            "Google event creation must preserve title, description, exact slot and duration");
        var moved = await provider.MoveEventAsync(created, created.Start.AddDays(1), default);
        using (var patch = JsonDocument.Parse(handler.PatchBody))
            Check(moved.Id == created.Id && moved.End - moved.Start == created.End - created.Start
                && patch.RootElement.EnumerateObject().Count() == 2 && !patch.RootElement.TryGetProperty("summary", out _),
                "Moving must PATCH only the selected event times, preserving its identifier, duration and other fields");
        var resized = await provider.ResizeEventAsync(created, created.End.AddMinutes(45), default);
        using (var patch = JsonDocument.Parse(handler.PatchBody))
            Check(resized.Id == created.Id && resized.Start == created.Start && resized.End == created.End.AddMinutes(45)
                && patch.RootElement.GetProperty("end").GetProperty("dateTime").GetDateTimeOffset() == resized.End,
                "Resizing must PATCH the selected event's end while preserving its start and identifier");
        try { await provider.ResizeEventAsync(created, created.Start, default); Check(false, "Zero-duration resizes must fail"); }
        catch (ArgumentException) { Check(true, "Invalid resize ranges must be rejected before reaching Google"); }
        var token = await store.ReadAsync<GoogleCalendarProvider.TokenData>("google-token.bin", true);
        Check(provider.CanWriteEvents && token?.Scope.Contains("calendar.events") == true && handler.Refreshes == 1,
            "Refreshing a write-enabled token must retain the granted scope when Google omits scope in its refresh response");
        int posts = handler.Posts;
        try { await provider.CreateEventAsync(calendar with { AccessRole = "reader" }, draft, default); Check(false, "Read-only calendars must be rejected"); }
        catch (InvalidOperationException) { Check(handler.Posts == posts, "Read-only calendars must be rejected before sending any POST"); }
        handler.Forbidden = true;
        try { await provider.CreateEventAsync(calendar, draft with { Start = draft.Start.AddDays(1), End = draft.End.AddDays(1) }, default); Check(false, "403 must not be treated as success"); }
        catch (InvalidOperationException ex) { Check(ex.Message.Contains("permissions"), "Denied writes must explain the need for calendar permissions"); }
        var readonlyStore = new LocalStore(Path.Combine(directory, "read-only-token"));
        await readonlyStore.WriteAsync("google-token.bin", new GoogleCalendarProvider.TokenData("read", "refresh", DateTimeOffset.UtcNow.AddHours(1), "client", "secret"), true);
        var readonlyHandler = new EventWriteHandler();
        using var readonlyProvider = new GoogleCalendarProvider(readonlyStore, new HttpClient(readonlyHandler));
        try { await readonlyProvider.CreateEventAsync(calendar, draft, default); Check(false, "Old tokens must not silently receive write permission"); }
        catch (InvalidOperationException) { Check(readonlyHandler.Posts == 0, "Read-only authorization must require an explicit consent upgrade before writing"); }
        var fake = new SchedulingProvider(calendar);
        using var model = new MainViewModel(new LocalStore(Path.Combine(directory, "scheduling-model")), fake);
        await model.InitializeAsync();
        model.View = CalendarView.SingleDay;
        model.TodayCommand.Execute(null);
        var task = new BoardTask(Guid.NewGuid(), "Scheduled task", TaskStage.ImportantUrgent, "Task notes", new DateTime(2026, 12, 5));
        var localTime = CalendarTime.Local(model.CurrentTime, calendar.TimeZoneId).Date.AddHours(10.5);
        await model.ScheduleTaskAsync(task, localTime);
        Check(fake.Creates == 1 && !model.SettingsOpen, "The first drop must obtain consent automatically and finish creating the event");
        Check(model.CanWriteEvents && fake.Grants == 1, "Automatic consent must enable writes and refresh calendar metadata");
        model.SettingsOpen = false;
        await model.ScheduleTaskAsync(task, localTime);
        await model.ScheduleTaskAsync(task, localTime);
        Check(model.Days.SelectMany(d => d.Events).Count(e => e.Title == task.Title) == 1 && fake.Events.Count == 1,
            "Created events must appear immediately in Wideska without duplicate cache entries on retry");
        Check(fake.LastDraft?.Start.Offset == TimeSpan.FromHours(9) && fake.LastDraft.End - fake.LastDraft.Start == TimeSpan.FromHours(1)
            && fake.LastDraft.Description == "" && fake.LastDraft.Title == task.Title, "Scheduling must copy only the title, use the displayed timezone and last exactly one hour");
        await model.ScheduleTaskAsync(task, localTime.AddHours(2));
        Check(fake.LastDraft?.End - fake.LastDraft?.Start == TimeSpan.FromHours(1), "Every dropped task must create a one-hour event");
        var selected = model.Days.SelectMany(d => d.Events).First(e => e.Title == task.Title);
        await model.MoveCalendarEventAsync(selected, localTime.AddHours(4));
        Check(fake.Events[selected.EventId].Start == CalendarTime.FromLocal(localTime.AddHours(4), calendar.TimeZoneId)
            && model.Days.SelectMany(d => d.Events).Any(e => e.EventId == selected.EventId && e.StartMinute == 870),
            "Moving an event must update its remote times and immediately rebuild the visible calendar");
        var originalStart = fake.Events[selected.EventId].Start;
        await model.ResizeCalendarEventAsync(selected, localTime.AddHours(6.5));
        Check(fake.Events[selected.EventId].Start == originalStart && fake.Events[selected.EventId].End - originalStart == TimeSpan.FromHours(2.5)
            && model.Days.SelectMany(d => d.Events).Any(e => e.EventId == selected.EventId && e.EndMinute == 1020),
            "Resizing must retain the event start, use the displayed timezone and immediately update its height");
        var board = new TaskBoardViewModel(new LocalStore(Path.Combine(directory, "imported-events")));
        await board.InitializeAsync();
        await board.ImportEventAsync(selected, TaskStage.ImportantUrgent);
        Check(board.Columns[1].Tasks.Single().Title == selected.Title && fake.Events.ContainsKey(selected.EventId),
            "Importing an event into a matrix quadrant must create a local task without deleting its calendar event");
        for (int i = 0; i < 6; i++) await board.ImportEventAsync(selected, TaskStage.ImportantUrgent);
        Check(board.Columns[1].Tasks.Count == 5, "Calendar imports must respect the five-task quadrant limit");
        fake.Revoked = true;
        await model.ScheduleTaskAsync(task, localTime.AddHours(3));
        Check(!model.Connected && !model.Days.SelectMany(d => d.Events).Any()
            && !File.Exists(Path.Combine(directory, "scheduling-model", "calendar-cache.bin")),
            "Revoked write authorization must hide private calendar data and clear its cache just like revoked read access");
        await model.ShutdownAsync();
        var timeline = new DayTimeline { Width = 800, Height = 1600, Days = new[] { new DayCell(localTime.Date, true, false, []), new DayCell(localTime.Date.AddDays(1), true, false, []) } };
        timeline.Measure(new Size(800, 1600)); timeline.Arrange(new Rect(0, 0, 800, 1600)); timeline.UpdateLayout();
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(800, 1600, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(timeline);
        double header = ((DrawingVisual)VisualTreeHelper.GetChild(timeline, 1)).ContentBounds.Height;
        double y = header + (1600 - header - DayTimeline.TimelineBottomPadding) * 10.75 / 24;
        Check(timeline.TryGetDropSlot(new Point(DayTimeline.TimeGutterWidth + (800 - DayTimeline.TimeGutterWidth) * .75, y), out var slot, out var slotBounds)
            && slot == localTime.Date.AddDays(1).AddHours(10) && slotBounds.Height > 0, "Dropping must resolve the right day and snap to the containing hour slot");
        Check(!timeline.TryGetDropSlot(new Point(10, y), out _, out _) && !timeline.TryGetDropSlot(new Point(200, header / 2), out _, out _),
            "The time axis and pinned all-day header must not be mistaken for timed slots");
        Check(timeline.TryGetDropSlot(new Point(300, y), out _, out var twoHours, 120)
            && Math.Abs(twoHours.Height - slotBounds.Height * 2) < .01,
            "The drop highlight must preserve a two-hour event's duration instead of reducing it to one hour");
        var resizing = new EventItem("Resize", "10:00 - 11:00", "#65C9EF", "", StartMinute: 600, EndMinute: 660, EventId: "resize", CalendarId: calendar.Id);
        Point AtMinute(double minute) => new(300, header + minute / 1440 * (timeline.ActualHeight - header));
        Check(timeline.ResizeEndMinuteAt(resizing, AtMinute(733)) == 735,
            "Dragging the bottom edge must snap the end to the nearest quarter hour");
        Check(timeline.ResizeEndMinuteAt(resizing, AtMinute(400)) == 615 && timeline.ResizeEndMinuteAt(resizing, AtMinute(1500)) == 1440,
            "Resizing must retain a positive duration and clamp the visible end at midnight");
        try { CalendarTime.FromLocal(new DateTime(2026, 3, 8, 2, 30, 0), "America/New_York"); Check(false, "Nonexistent DST slots must be rejected"); }
        catch (InvalidOperationException) { Check(true, "DST gaps must not silently create events at another time"); }
        await TestCalendarResizeGestureAsync();
        if (savePreviews) await TestNativeCalendarDropAsync(directory, calendar);
    }
    private static async Task TestCalendarResizeGestureAsync()
    {
        var day = new DateTime(2030, 6, 12);
        var item = new EventItem("Resize gesture", "10:00 - 11:00", "#65C9EF", "", StartMinute: 600, EndMinute: 660, EventId: "resize", CalendarId: "test");
        var timeline = new DayTimeline { Width = 500, Height = 600, Days = new[] { new DayCell(day, true, false, [item]) } };
        var window = new Window { Width = 520, Height = 650, Content = timeline, ShowInTaskbar = false };
        int requests = 0; DateTime requestedEnd = default;
        timeline.EventResizeRequested += (_, end) => { requests++; requestedEnd = end; };
        window.Show();
        try
        {
            await Application.Current.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(500, 600, 96, 96, PixelFormats.Pbgra32); bitmap.Render(timeline);
            double header = ((DrawingVisual)VisualTreeHelper.GetChild(timeline, 1)).ContentBounds.Height;
            Point At(double minute) => new(200, header + minute / 1440 * (timeline.ActualHeight - header));
            var edge = At(660); edge.Y -= 3;
            Check(!timeline.TryBeginEventResize(At(630)), "Dragging the body must keep move behavior instead of resizing");
            timeline.CanResizeEvent = (_, _) => false;
            Check(!timeline.TryBeginEventResize(edge), "Read-only events must not expose an active resize handle");
            timeline.CanResizeEvent = (_, _) => true;
            Check(timeline.TryBeginEventResize(edge), "The bottom edge must capture a resize gesture");
            timeline.UpdateEventResize(At(720));
            Check(requests == 0, "Resize previews must not submit API writes while the pointer is held");
            timeline.FinishEventResize(true);
            Check(requests == 1 && requestedEnd == day.AddHours(12), "Releasing the edge must commit the selected local end exactly once");
            Check(timeline.TryBeginEventResize(edge), "A completed resize gesture must release capture and permit another gesture");
            timeline.UpdateEventResize(At(735));
            System.Windows.Input.Mouse.Capture(null);
            Check(requests == 1, "Losing capture must cancel the preview without submitting another write");
        }
        finally { timeline.FinishEventResize(false); window.Close(); }
    }
    private static async Task TestNativeCalendarDropAsync(string directory, CalendarInfo calendar)
    {
        var app = Application.Current;
        var board = new TaskBoardViewModel(new LocalStore(Path.Combine(directory, "native-schedule-board")));
        await board.InitializeAsync();
        await board.AddAsync("Native calendar drop", "Notes preserved by the drop");
        var task = board.Columns[0].Tasks.Single();
        var fake = new SchedulingProvider(calendar);
        await fake.RequestWriteAccessAsync(default);
        using var model = new MainViewModel(new LocalStore(Path.Combine(directory, "native-schedule-calendar")), fake);
        await model.InitializeAsync(); model.View = CalendarView.SingleDay; model.TodayCommand.Execute(null);
        var target = new Wideska.MainWindow(model, false, false, board) { Width = 620, Height = 700, Left = 420, Top = 20, Topmost = true };
        var source = new Wideska.Views.TaskBoardWindow(board, false, Wideska.Views.TaskWidgetKind.Backlog) { Left = 20, Top = 20, Topmost = true };
        var priorCursor = Wideska.Controls.TaskDragPreview.ScreenCursorPosition();
        target.Show(); source.ShowWidget();
        try
        {
            await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var timeline = (DayTimeline)target.FindName("Timeline");
            DependencyObject? parent = VisualTreeHelper.GetParent(timeline);
            while (parent is not null && parent is not System.Windows.Controls.ScrollViewer) parent = VisualTreeHelper.GetParent(parent);
            var viewer = (System.Windows.Controls.ScrollViewer)parent!;
            viewer.ScrollToVerticalOffset(0);
            await app.Dispatcher.InvokeAsync(() => viewer.UpdateLayout(), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            double header = ((DrawingVisual)VisualTreeHelper.GetChild(timeline, 1)).ContentBounds.Height;
            var point = new Point(DayTimeline.TimeGutterWidth + (timeline.ActualWidth - DayTimeline.TimeGutterWidth) / 2,
                viewer.VerticalOffset + header + Math.Min(80, (viewer.ViewportHeight - header) / 2));
            Check(timeline.TryGetDropSlot(point, out var expected, out _), "The native drag fixture must target an actual visible calendar slot");
            var sourceCard = Descendants(source).OfType<System.Windows.Controls.Border>().First(b => b.DataContext is BoardTask && ReferenceEquals(b.Style, source.FindResource("BoardCard")));
            var from = sourceCard.PointToScreen(new Point(sourceCard.ActualWidth / 2, sourceCard.ActualHeight / 2));
            var to = timeline.PointToScreen(point);
            await Task.Run(async () =>
            {
                SetCursorPos((int)from.X, (int)from.Y);
                mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                try
                {
                    await Task.Delay(100); SetCursorPos((int)to.X, (int)to.Y);
                    await Task.Delay(220); SetCursorPos((int)to.X, (int)to.Y);
                    await Task.Delay(200);
                }
                finally { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); }
            });
            for (int i = 0; i < 100 && (fake.Creates == 0 || model.Busy); i++) await Task.Delay(20);
            Console.WriteLine($"Calendar drop: creates={fake.Creates}, expected={expected:O}, actual={fake.LastDraft?.Start:O}, message={model.SchedulingMessage}, from={from}, to={to}, offset={viewer.VerticalOffset}");
            Check(fake.Creates == 1 && fake.LastDraft?.TaskId == task.Id
                && fake.LastDraft.Start == CalendarTime.FromLocal(expected, calendar.TimeZoneId),
                "A real cross-window drop on the calendar must reach the API writer at the exact highlighted slot");
            Check(board.Columns[0].Tasks.Single().Id == task.Id && model.Days.SelectMany(d => d.Events).Any(e => e.Title == task.Title),
                "Scheduling must retain the task and immediately display the created event");
            async Task DragCalendarEvent(Point origin, Point destination)
            {
                await Task.Run(async () =>
                {
                    SetCursorPos((int)origin.X, (int)origin.Y); mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);
                    try
                    {
                        await Task.Delay(100); SetCursorPos((int)destination.X, (int)destination.Y);
                        await Task.Delay(220); SetCursorPos((int)destination.X, (int)destination.Y); await Task.Delay(200);
                    }
                    finally { mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); }
                });
                for (int i = 0; i < 100 && model.Busy; i++) await Task.Delay(20);
                await app.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            }
            var laterPoint = new Point(point.X, point.Y + 120);
            Check(timeline.TryGetDropSlot(laterPoint, out var later, out _), "The native move fixture must target another visible hourly slot");
            await DragCalendarEvent(timeline.PointToScreen(point), timeline.PointToScreen(laterPoint));
            Check(fake.Events.Values.Single().Start == CalendarTime.FromLocal(later, calendar.TimeZoneId) && !model.IsEventOpen,
                "Dragging a calendar event to another slot must move it instead of opening its details");
            await DragCalendarEvent(timeline.PointToScreen(laterPoint), source.PointToScreen(new Point(160, 350)));
            Check(board.Columns[0].Tasks.Count == 2 && fake.Events.Count == 1,
                "Dragging an actual calendar event into the task window must copy it and preserve its remote event");
            SavePreview(target, "task-created-in-calendar");
        }
        finally
        {
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
            if (priorCursor is { } cursor) SetCursorPos((int)cursor.X, (int)cursor.Y);
            await source.SaveAndCloseAsync(); target.Close(); await model.ShutdownAsync();
        }
    }
    private sealed class SchedulingProvider(CalendarInfo calendar) : ICalendarProvider, ICalendarEventWriter
    {
        public bool CanWriteEvents { get; private set; }
        public int Creates, Grants;
        public bool Revoked;
        public CalendarEventDraft? LastDraft;
        public readonly Dictionary<string, CalendarEvent> Events = [];
        public Task<bool> IsConnectedAsync(CancellationToken token) => Task.FromResult(true);
        public Task ConnectAsync(string id, string secret, CancellationToken token) => Task.CompletedTask;
        public Task DisconnectAsync(CancellationToken token) => Task.CompletedTask;
        public Task RequestWriteAccessAsync(CancellationToken token) { Grants++; CanWriteEvents = true; return Task.CompletedTask; }
        public Task<CalendarSnapshot> GetSnapshotAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken token) => Task.FromResult(new CalendarSnapshot(
            [calendar with { Id = "other@example.com", Name = "Work", IsPrimary = true }, calendar], Events.Values.ToList(), DateTimeOffset.UtcNow, start, end));
        public Task<CalendarEvent> CreateEventAsync(CalendarInfo destination, CalendarEventDraft draft, CancellationToken token)
        {
            if (Revoked) throw new CalendarAuthorizationException("Your Google session has expired. Sign in again to display your calendar.");
            Check(destination.Id == calendar.Id, "Drops must select Personal even when a different calendar is primary");
            Creates++; LastDraft = draft;
            var item = new CalendarEvent(draft.EventId(destination.Id), destination.Id, draft.Title, draft.Start, draft.End, false, destination.Color, "", draft.Description);
            Events[item.Id] = item;
            return Task.FromResult(item);
        }
        public Task<CalendarEvent> MoveEventAsync(CalendarEvent item, DateTimeOffset start, CancellationToken token)
        {
            var moved = item with { Start = start, End = start + (item.End - item.Start) };
            Events[item.Id] = moved;
            return Task.FromResult(moved);
        }
        public Task<CalendarEvent> ResizeEventAsync(CalendarEvent item, DateTimeOffset end, CancellationToken token)
        {
            var resized = item with { End = end };
            Events[item.Id] = resized;
            return Task.FromResult(resized);
        }
        public void Dispose() { }
    }
    private sealed class EventWriteHandler : HttpMessageHandler
    {
        public readonly Dictionary<string, string> Events = [];
        public string PatchBody = "";
        public bool LoseFirstResponse, Forbidden;
        public int Posts, Gets, Refreshes;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            if (request.RequestUri!.AbsolutePath == "/token") { Refreshes++; return Json("""{"access_token":"fresh","expires_in":3600}"""); }
            if (request.Method == HttpMethod.Patch)
            {
                PatchBody = await request.Content!.ReadAsStringAsync(token);
                Check(request.RequestUri.AbsolutePath.EndsWith("/" + Events.Keys.Single()) && request.Headers.Authorization?.Parameter == "fresh",
                    "Moves must address the selected Google event with authorized PATCH requests");
                return Json("{}");
            }
            if (request.Method == HttpMethod.Post)
            {
                Check(request.RequestUri.Host == "www.googleapis.com" && request.Headers.Authorization?.Parameter == "fresh"
                    && request.Content?.Headers.ContentType?.MediaType == "application/json", "Event writes must use Google's API with the refreshed bearer token and JSON content");
                Posts++;
                if (Forbidden) return new(HttpStatusCode.Forbidden);
                string body = await request.Content!.ReadAsStringAsync(token);
                using var document = JsonDocument.Parse(body);
                string id = document.RootElement.GetProperty("id").GetString()!;
                if (Events.ContainsKey(id)) return new(HttpStatusCode.Conflict);
                Events[id] = body;
                if (LoseFirstResponse) { LoseFirstResponse = false; throw new HttpRequestException("Simulated response loss"); }
                return Json(body);
            }
            Gets++;
            return Json(Events[request.RequestUri.Segments.Last()]);
        }
        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    }
}
