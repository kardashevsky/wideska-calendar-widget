using System.IO;
using System.Text.Json;

namespace Wideska.Services;

public sealed record GoogleOAuthConfiguration(string ClientId, string ClientSecret)
{
    private static readonly Lazy<GoogleOAuthConfiguration?> BundledClient = new(ReadBundled);
    public static GoogleOAuthConfiguration? Bundled => BundledClient.Value;
    private static GoogleOAuthConfiguration? ReadBundled()
    {
        using var stream = typeof(GoogleOAuthConfiguration).Assembly.GetManifestResourceStream("Wideska.GoogleOAuth.Client.json");
        if (stream is null || stream.Length > 1024 * 1024) return null;
        try
        {
            using var document = JsonDocument.Parse(stream);
            return Parse(document.RootElement);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException) { return null; }
    }
    public static async Task<GoogleOAuthConfiguration> ReadAsync(string path, CancellationToken token = default)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length > 1024 * 1024) throw new InvalidOperationException("The OAuth configuration file is too large. Select the Desktop app JSON downloaded from Google Cloud.");
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: token);
        return Parse(document.RootElement);
    }
    private static GoogleOAuthConfiguration Parse(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("installed", out var client) || client.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("Choose the JSON file for an OAuth Desktop app, not a Web app or service account.");
        string id = client.TryGetProperty("client_id", out var idValue) && idValue.ValueKind == JsonValueKind.String ? idValue.GetString() ?? "" : "";
        string secret = client.TryGetProperty("client_secret", out var secretValue) && secretValue.ValueKind == JsonValueKind.String ? secretValue.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(id) || !id.EndsWith(".apps.googleusercontent.com", StringComparison.Ordinal))
            throw new InvalidOperationException("This file does not contain a valid Google OAuth client ID.");
        return new(id, secret);
    }
}
