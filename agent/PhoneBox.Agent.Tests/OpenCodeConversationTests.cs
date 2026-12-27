using System.Net;
using System.Text.Json;
using PhoneBox.Agent;
using Xunit;

public sealed class OpenCodeConversationTests
{
    private const string Id = "opencode:ses_1";
    private static readonly OpenCodeApprovals.ServiceInfo Service = new("http://127.0.0.1:1", "pw", "1");

    [Fact]
    public async Task Shares_only_visible_text_and_step_names_in_chronological_order()
    {
        var config = new OpenCodeConfig { Sessions = true, ShareConversation = true };
        using var http = new HttpClient(new Handler(request =>
        {
            Assert.Equal("/api/session/ses_1/message?limit=80", request.RequestUri!.PathAndQuery);
            Assert.Equal("Basic b3BlbmNvZGU6cHc=", request.Headers.Authorization?.ToString());
            return """
                {"data":[
                  {"type":"assistant","time":{"created":120},"content":[
                    {"type":"reasoning","text":"private"},
                    {"type":"text","text":"hi"},
                    {"type":"tool","name":"grep","state":{"status":"running","title":"private",
                      "input":{"pattern":"private"},"content":[{"text":"private"}]}}]},
                  {"type":"idle"},
                  {"type":"user","time":{"created":100},"text":"hello","files":["private"]}
                ]}
                """;
        }));
        var result = await OpenCodeConversation.ForPhoneAsync(() => config, (_, _) => Service, Id, default, http);
        var json = JsonSerializer.SerializeToElement(result, JsonSerializerOptions.Web);
        Assert.DoesNotContain("private", json.ToString());
        var messages = json.GetProperty("messages");
        Assert.Equal("hello", messages[0].GetProperty("text").GetString());
        Assert.Equal("hi", messages[1].GetProperty("text").GetString());
        var step = Assert.Single(json.GetProperty("steps").EnumerateArray());
        Assert.Equal("grep", step.GetProperty("tool").GetString());
        Assert.True(step.GetProperty("running").GetBoolean());
    }

    [Theory]
    [InlineData(false, true, Id)]
    [InlineData(true, false, Id)]
    [InlineData(true, true, "opencode:ses_unknown")]
    [InlineData(true, true, "opencode:ses_../other")]
    public async Task Both_switches_and_a_known_safe_id_are_required(bool sessions, bool share, string id)
    {
        var config = new OpenCodeConfig { Sessions = sessions, ShareConversation = share };
        using var http = new HttpClient(new Handler(_ => throw new Exception("Unexpected read")));
        var result = await OpenCodeConversation.ForPhoneAsync(() => config,
            (key, _) => key == "opencode:ses_unknown" ? null : Service, id, default, http);
        var json = JsonSerializer.SerializeToElement(result);
        Assert.Equal(sessions && share, json.GetProperty("enabled").GetBoolean());
        Assert.False(json.TryGetProperty("messages", out _));
    }

    [Fact]
    public async Task Switching_off_during_a_read_discards_the_reply()
    {
        var config = new OpenCodeConfig { Sessions = true, ShareConversation = true };
        using var http = new HttpClient(new Handler(_ =>
        {
            config.ShareConversation = false;
            return """{"data":[{"type":"user","text":"private"}]}""";
        }));
        var result = await OpenCodeConversation.ForPhoneAsync(() => config, (_, _) => Service, Id, default, http);
        Assert.Equal("""{"enabled":false}""", JsonSerializer.Serialize(result));
    }

    [Fact]
    public async Task Browser_revoked_while_waiting_for_service_gets_no_transcript()
    {
        var config = new OpenCodeConfig { Sessions = true, ShareConversation = true };
        using var http = new HttpClient(new Handler(_ => """{"data":[{"type":"user","text":"private"}]}"""));
        var result = await OpenCodeConversation.ForPhoneAsync(() => config, (_, _) => Service, Id, default, http,
            recipientStillAuthorized: () => false);
        Assert.Null(result);
    }

    [Fact]
    public void Keeps_the_newest_messages_and_bounds_long_text()
    {
        var data = JsonSerializer.SerializeToElement(Enumerable.Range(1, 40)
            .Select(i => new { type = "user", text = i == 1 ? new string('x', 5000) : i.ToString() }));
        var view = OpenCodeConversation.Parse(data);
        Assert.Equal(30, view.Messages.Count);
        Assert.Equal("30", view.Messages[0].Text);
        Assert.Equal(4001, view.Messages[^1].Text.Length);
    }

    private sealed class Handler(Func<HttpRequestMessage, string> reply) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(reply(request)) });
    }
}
