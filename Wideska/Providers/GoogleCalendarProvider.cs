using System.IO;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Wideska.Models;
using Wideska.Services;

namespace Wideska.Providers;

public sealed class GoogleCalendarProvider(LocalStore store, HttpClient? client = null) : ICalendarProvider, ICalendarEventWriter
{
    private const string ReadScope = "https://www.googleapis.com/auth/calendar.readonly";
    private const string WriteScope = "https://www.googleapis.com/auth/calendar.events";
    public bool CanWriteEvents => credentials?.Scope?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Any(s => s == WriteScope || s == "https://www.googleapis.com/auth/calendar" || s == "https://www.googleapis.com/auth/calendar.events.owned") == true;
    private const string TokenFile = "google-token.bin";
    private readonly HttpClient http = client ?? new() { Timeout = TimeSpan.FromSeconds(45) };
    private TokenData? credentials;
    public sealed record TokenData(string AccessToken, string RefreshToken, DateTimeOffset Expires, string ClientId, string ClientSecret, string Scope = "");
    public async Task<bool> IsConnectedAsync(CancellationToken token)
    {
        credentials ??= await store.ReadAsync<TokenData>(TokenFile, true, token).ConfigureAwait(false);
        return credentials is not null;
    }
    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    public Task ConnectAsync(string clientId, string clientSecret, CancellationToken token) => ConnectCoreAsync(clientId, clientSecret, ReadScope + " " + WriteScope, token);
    public async Task RequestWriteAccessAsync(CancellationToken token)
    {
        await EnsureTokenAsync(token).ConfigureAwait(false);
        await ConnectCoreAsync(credentials!.ClientId, credentials.ClientSecret, ReadScope + " " + WriteScope, token).ConfigureAwait(false);
    }
    private async Task ConnectCoreAsync(string clientId, string clientSecret, string scopes, CancellationToken token)
    {
        if (string.IsNullOrWhiteSpace(clientId)) throw new InvalidOperationException("Enter a Google Desktop OAuth client ID in Settings.");
        string verifier = Base64Url(RandomNumberGenerator.GetBytes(48));
        string state = Base64Url(RandomNumberGenerator.GetBytes(32));
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string redirect = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        string query = Query(new() { ["client_id"] = clientId.Trim(), ["redirect_uri"] = redirect, ["response_type"] = "code", ["scope"] = scopes, ["access_type"] = "offline", ["prompt"] = "consent", ["state"] = state, ["code_challenge"] = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier))), ["code_challenge_method"] = "S256" });
        Process.Start(new ProcessStartInfo("https://accounts.google.com/o/oauth2/v2/auth?" + query) { UseShellExecute = true });
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        string? code = null;
        while (code is null)
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token).ConfigureAwait(false);
            using var stream = client.GetStream();
            using var connectionTimeout = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            connectionTimeout.CancelAfter(TimeSpan.FromSeconds(5));
            string? line;
            try { line = await OAuthCallback.ReadRequestLineAsync(stream, connectionTimeout.Token).ConfigureAwait(false); }
            catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { continue; }
            catch (IOException) { continue; }
            if (line is null) continue;
            bool valid = OAuthCallback.TryParse(line, redirect, state, out var values);
            string message = valid ? "Wideska authorization received. You can close this tab." : "Invalid authorization state.";
            byte[] body = Encoding.UTF8.GetBytes(message);
            try
            {
                await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 {(valid ? "200 OK" : "400 Bad Request")}\r\nContent-Type: text/plain; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"), connectionTimeout.Token).ConfigureAwait(false);
                await stream.WriteAsync(body, connectionTimeout.Token).ConfigureAwait(false);
            }
            catch (IOException) { continue; }
            catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { continue; }
            if (!valid) continue;
            if (values.ContainsKey("error")) throw new InvalidOperationException("Google authorization was declined.");
            code = values.GetValueOrDefault("code") ?? throw new InvalidOperationException("Google returned no authorization code.");
        }
        credentials = await ExchangeAsync(new() { ["code"] = code, ["client_id"] = clientId.Trim(), ["client_secret"] = clientSecret.Trim(), ["redirect_uri"] = redirect, ["grant_type"] = "authorization_code", ["code_verifier"] = verifier }, clientId.Trim(), clientSecret.Trim(), "", token, scopes).ConfigureAwait(false);
        await store.WriteAsync(TokenFile, credentials, true, token).ConfigureAwait(false);
    }
    private async Task<TokenData> ExchangeAsync(Dictionary<string, string> fields, string clientId, string secret, string refresh, CancellationToken token, string fallbackScope)
    {
        using var form = new FormUrlEncodedContent(fields);
        using var response = await http.PostAsync("https://oauth2.googleapis.com/token", form, token).ConfigureAwait(false);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            throw new CalendarAuthorizationException($"Google authorization failed ({(int)response.StatusCode}). Check your Desktop OAuth client and sign in again.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Google authorization service is unavailable ({(int)response.StatusCode}). Try again shortly.");
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        var root = document.RootElement;
        return new(root.GetProperty("access_token").GetString()!, root.TryGetProperty("refresh_token", out var r) ? r.GetString()! : refresh,
            DateTimeOffset.UtcNow.AddSeconds(root.GetProperty("expires_in").GetInt32() - 60), clientId, secret, Text(root, "scope", fallbackScope));
    }
    private async Task EnsureTokenAsync(CancellationToken token)
    {
        if (!await IsConnectedAsync(token).ConfigureAwait(false)) throw new CalendarAuthorizationException("Sign in with Google to display your calendar.");
        if (credentials!.Expires > DateTimeOffset.UtcNow) return;
        credentials = await ExchangeAsync(new() { ["client_id"] = credentials.ClientId, ["client_secret"] = credentials.ClientSecret, ["refresh_token"] = credentials.RefreshToken, ["grant_type"] = "refresh_token" }, credentials.ClientId, credentials.ClientSecret, credentials.RefreshToken, token, credentials.Scope).ConfigureAwait(false);
        await store.WriteAsync(TokenFile, credentials, true, token).ConfigureAwait(false);
    }
    public async Task DisconnectAsync(CancellationToken token)
    {
        // Remove local credentials even if revocation cannot be reached while offline.
        var old = credentials ?? await store.ReadAsync<TokenData>(TokenFile, true, token).ConfigureAwait(false);
        credentials = null;
        await store.DeleteAsync(TokenFile).ConfigureAwait(false);
        if (old is null) return;
        try { using var form = new FormUrlEncodedContent(new Dictionary<string, string> { ["token"] = old.RefreshToken }); using var response = await http.PostAsync("https://oauth2.googleapis.com/revoke", form, token).ConfigureAwait(false); }
        catch (HttpRequestException) { }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
    }
    public async Task<CalendarSnapshot> GetSnapshotAsync(DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        await EnsureTokenAsync(token).ConfigureAwait(false);
        List<CalendarInfo> calendars = [];
        string? page = null;
        do
        {
            using var doc = await GetAsync("users/me/calendarList?maxResults=250" + (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page)), token).ConfigureAwait(false);
            foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
                calendars.Add(new(Text(item, "id"), Text(item, "summary"), Text(item, "backgroundColor", "#7C9AFF"), Text(item, "timeZone"), item.TryGetProperty("primary", out var primary) && primary.GetBoolean(), Text(item, "accessRole")));
            page = Text(doc.RootElement, "nextPageToken", "");
        } while (!string.IsNullOrEmpty(page));
        List<CalendarEvent> events = [];
        foreach (var calendar in calendars)
        {
            page = null;
            do
            {
                string path = "calendars/" + Uri.EscapeDataString(calendar.Id) + "/events?" + Query(new() { ["singleEvents"] = "true", ["orderBy"] = "startTime", ["maxResults"] = "2500", ["timeMin"] = start.ToString("O"), ["timeMax"] = end.ToString("O") }) + (page is null ? "" : "&pageToken=" + Uri.EscapeDataString(page));
                using var doc = await GetAsync(path, token).ConfigureAwait(false);
                foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray())
                {
                    if (Text(item, "status") == "cancelled" || !item.TryGetProperty("start", out var s) || !item.TryGetProperty("end", out var e)) continue;
                    bool allDay = s.TryGetProperty("date", out _);
                    events.Add(new(Text(item, "id"), calendar.Id, Text(item, "summary", "(Untitled)"), ParseTime(s), ParseTime(e), allDay, calendar.Color, Text(item, "location"), Text(item, "description")));
                }
                page = Text(doc.RootElement, "nextPageToken", "");
            } while (!string.IsNullOrEmpty(page));
        }
        return new(calendars, events, DateTimeOffset.Now, start, end);
    }
    public async Task<CalendarEvent> CreateEventAsync(CalendarInfo calendar, CalendarEventDraft draft, CancellationToken token)
    {
        if (!calendar.Writable) throw new InvalidOperationException("This calendar is read-only.");
        if (draft.TaskId == Guid.Empty || string.IsNullOrWhiteSpace(draft.Title) || draft.End <= draft.Start)
            throw new ArgumentException("Invalid calendar event.");
        await EnsureTokenAsync(token).ConfigureAwait(false);
        if (!CanWriteEvents) throw new InvalidOperationException("Allow event creation in Settings first.");
        string id = draft.EventId(calendar.Id);
        string path = "calendars/" + Uri.EscapeDataString(calendar.Id) + "/events";
        var payload = new
        {
            id, summary = draft.Title, description = draft.Description,
            start = new { dateTime = draft.Start.ToString("O", CultureInfo.InvariantCulture) },
            end = new { dateTime = draft.End.ToString("O", CultureInfo.InvariantCulture) },
            extendedProperties = new { @private = new Dictionary<string, string> { ["wideskaTaskId"] = draft.TaskId.ToString("N") } }
        };
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://www.googleapis.com/calendar/v3/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials!.AccessToken);
        request.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new CalendarAuthorizationException("Your Google session has expired. Sign in again to display your calendar.");
        if (response.StatusCode == HttpStatusCode.Forbidden) throw new InvalidOperationException("Google denied event creation. Check calendar permissions and allow writing in Settings.");
        JsonDocument document;
        if (response.StatusCode == HttpStatusCode.Conflict)
        {
            document = await GetAsync(path + "/" + Uri.EscapeDataString(id), token).ConfigureAwait(false);
            if (!document.RootElement.TryGetProperty("extendedProperties", out var properties)
                || !properties.TryGetProperty("private", out var metadata) || Text(metadata, "wideskaTaskId") != draft.TaskId.ToString("N"))
            { document.Dispose(); throw new InvalidOperationException("An unrelated event already uses this identifier."); }
        }
        else
        {
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Google Calendar returned {(int)response.StatusCode}. Try dropping the task on the same slot again.");
            document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        }
        using (document)
        {
            var root = document.RootElement;
            if (Text(root, "id") != id || Text(root, "status") == "cancelled") throw new InvalidOperationException("The previously created event is unavailable. Choose another slot.");
            return new(id, calendar.Id, Text(root, "summary", draft.Title), ParseTime(root.GetProperty("start")), ParseTime(root.GetProperty("end")),
                false, calendar.Color, Text(root, "location"), Text(root, "description", draft.Description));
        }
    }
    public async Task<CalendarEvent> MoveEventAsync(CalendarEvent item, DateTimeOffset start, CancellationToken token)
        => await UpdateEventTimesAsync(item, start, start + (item.End - item.Start), token).ConfigureAwait(false);
    public async Task<CalendarEvent> ResizeEventAsync(CalendarEvent item, DateTimeOffset end, CancellationToken token)
        => await UpdateEventTimesAsync(item, item.Start, end, token).ConfigureAwait(false);
    private async Task<CalendarEvent> UpdateEventTimesAsync(CalendarEvent item, DateTimeOffset start, DateTimeOffset end, CancellationToken token)
    {
        if (item.AllDay) throw new InvalidOperationException("All-day events cannot be moved to an hourly slot.");
        if (end <= start) throw new ArgumentException("The event must end after it starts.");
        await EnsureTokenAsync(token).ConfigureAwait(false);
        if (!CanWriteEvents) throw new InvalidOperationException("Allow event creation in Settings first.");
        using var request = new HttpRequestMessage(HttpMethod.Patch, "https://www.googleapis.com/calendar/v3/calendars/" + Uri.EscapeDataString(item.CalendarId) + "/events/" + Uri.EscapeDataString(item.Id));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials!.AccessToken);
        request.Content = new StringContent(JsonSerializer.Serialize(new { start = new { dateTime = start.ToString("O") }, end = new { dateTime = end.ToString("O") } }), Encoding.UTF8, "application/json");
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new CalendarAuthorizationException("Your Google session has expired. Sign in again to display your calendar.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException("Google could not move the event. Check calendar permissions and try again.");
        return item with { Start = start, End = end };
    }
    private async Task<JsonDocument> GetAsync(string path, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://www.googleapis.com/calendar/v3/" + path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", credentials!.AccessToken);
        using var response = await http.SendAsync(request, token).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized) throw new CalendarAuthorizationException("Your Google session has expired. Sign in again to display your calendar.");
        if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Google Calendar returned {(int)response.StatusCode}. Check your connection and account permissions.");
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
    }
    private static string Text(JsonElement element, string name, string fallback = "") => element.TryGetProperty(name, out var value) ? value.GetString() ?? fallback : fallback;
    private static DateTimeOffset ParseTime(JsonElement value) => value.TryGetProperty("dateTime", out var dt)
        ? DateTimeOffset.Parse(dt.GetString()!, CultureInfo.InvariantCulture).ToLocalTime()
        : new DateTimeOffset(DateTime.ParseExact(value.GetProperty("date").GetString()!, "yyyy-MM-dd", CultureInfo.InvariantCulture));
    private static string Query(Dictionary<string, string> values) => string.Join("&", values.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    public void Dispose() => http.Dispose();
}
