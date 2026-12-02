using System.Security.Cryptography;
using System.Text;

namespace Wideska.Models;

public sealed record CalendarEventDraft(Guid TaskId, string Title, string Description, DateTimeOffset Start, DateTimeOffset End)
{
    public string EventId(string calendarId)
    {
        string key = $"{calendarId}|{Start.UtcTicks}|{End.UtcTicks}";
        return "task" + TaskId.ToString("N") + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))).ToLowerInvariant()[..24];
    }
}
