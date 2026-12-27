using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

internal static class OpenCodeConversation
{
    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
    {
        Timeout = TimeSpan.FromSeconds(4),
        MaxResponseContentBufferSize = 4 * 1024 * 1024
    };

    internal static async Task<object?> ForPhoneAsync(Func<OpenCodeConfig> settings,
        Func<string, bool, OpenCodeApprovals.ServiceInfo?> source, string id, CancellationToken ct, HttpClient? http = null,
        Func<bool>? recipientStillAuthorized = null)
    {
        var config = settings();
        if (!config.Sessions || !config.ShareConversation) return new { enabled = false };
        var unavailable = new { enabled = true, unavailable = true };
        const string prefix = "opencode:ses_";
        if (!id.StartsWith(prefix, StringComparison.Ordinal) || id.Length <= prefix.Length || id.Length > 200
            || id[prefix.Length..].Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))) return unavailable;
        var service = source(id, config.WatchWsl);
        if (service is null || !OpenCodeApprovals.IsLoopbackService(service.Url)) return unavailable;

        try
        {
            var url = $"{service.Url}/api/session/{id["opencode:".Length..]}/message?limit=80";
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(Encoding.UTF8.GetBytes($"opencode:{service.Password}")));
            using var response = await (http ?? Http).SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return unavailable;
            using var doc = JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("data", out var data)
                || data.ValueKind != JsonValueKind.Array) return unavailable;
            var view = Parse(data);
            // Sharing or the service behind the row may have changed during the request.
            if (recipientStillAuthorized is not null && !recipientStillAuthorized()) return null;
            var current = settings();
            if (!current.Sessions || !current.ShareConversation) return new { enabled = false };
            if (source(id, current.WatchWsl) != service) return unavailable;
            return new { enabled = true, messages = view.Messages, steps = view.Steps };
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return unavailable; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException) { return unavailable; }
    }

    internal static ConversationView Parse(JsonElement data)
    {
        var messages = new List<ConversationMessage>();
        var steps = new List<ConversationStep>();
        // The service pages backwards. Keep the newest page, then feed the panel oldest first.
        foreach (var row in data.EnumerateArray().Take(80).Reverse())
        {
            var time = Field(Field(row, "time"), "created");
            var at = time.ValueKind == JsonValueKind.Number && time.TryGetInt64(out var ms) ? ms : 0;
            if (Text(row, "type") == "user")
            {
                Add("user", Text(row, "text"), at);
                continue;
            }
            var content = Field(row, "content");
            if (Text(row, "type") != "assistant" || content.ValueKind != JsonValueKind.Array) continue;
            var parts = new List<string>();
            foreach (var part in content.EnumerateArray())
            {
                // Never project reasoning, tool titles, arguments, output or attachments.
                if (Text(part, "type") == "text" && Text(part, "text") is { Length: > 0 } text) parts.Add(text);
                if (Text(part, "type") == "tool" && Text(part, "name") is { Length: > 0 and <= 80 } name)
                {
                    var status = Text(Field(part, "state"), "status");
                    steps.Add(new(name, null, at, status is "running" or "pending"));
                }
            }
            Add("assistant", string.Join("\n\n", parts), at);
        }
        return new(messages.TakeLast(30).ToList(), steps.TakeLast(12).ToList());

        void Add(string role, string? value, long at)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var text = value.Trim();
            if (text.Length > 4000) text = text[..(char.IsHighSurrogate(text[3999]) ? 3999 : 4000)] + "…";
            messages.Add(new(role, text, at));
        }
    }

    private static JsonElement Field(JsonElement e, string key) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(key, out var v) ? v : default;

    private static string? Text(JsonElement e, string key) =>
        Field(e, key) is { ValueKind: JsonValueKind.String } v ? v.GetString() : null;
}
