using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>The Numpad widget (#909) presses one of its 17 fixed keys, and only for a widget that allows it.</summary>
public sealed class NumpadTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-numpad-{Guid.NewGuid():N}.json");
    private readonly List<string> _sent = [];

    public void Dispose() { try { File.Delete(_path); File.Delete(_path + ".bak"); } catch { } }

    private Numpad Make(bool control = true, bool pageEnabled = true, Func<List<string>, bool>? send = null)
    {
        File.WriteAllText(_path, $$"""
            { "pages": [ { "id": "p", "title": "P", "enabled": {{(pageEnabled ? "true" : "false")}},
                "widgets": [ { "id": "n", "type": "numpad", "x": 0, "y": 0, "w": 4, "h": 5, "options": { "control": {{(control ? "true" : "false")}} } },
                             { "id": "t", "type": "trackpad", "x": 4, "y": 0, "w": 4, "h": 5, "options": { "control": true } } ] },
                { "id": "q", "title": "Q", "enabled": true, "widgets": [
                  { "id": "n", "type": "numpad", "x": 0, "y": 0, "w": 4, "h": 5, "options": { "control": false } },
                  { "id": "s", "type": "stack", "x": 4, "y": 0, "w": 4, "h": 5, "options": { "widgets": [
                    { "id": "on", "type": "numpad", "options": { "control": true } },
                    { "id": "off", "type": "numpad", "enabled": false, "options": { "control": true } } ] } } ] } ] }
            """);
        return new Numpad(new ConfigStore(_path), NullLogger<Numpad>.Instance)
        {
            Mac = false,
            SendCombo = send ?? (combo => { _sent.Add(string.Join("+", combo)); return true; }),
        };
    }

    [Fact]
    public void TheSeventeenIdsAreTheKeypadsOwnKeys()
    {
        Assert.Equal(17, Numpad.Keys.Count);
        // every id maps to a key the key sender knows as one key, never a combo
        foreach (var (id, key) in Numpad.Keys) Assert.Equal([[key]], KeySender.Parse(key));
        // the keypad's keys, not the number row or the main Enter
        Assert.Equal("numpad5", Numpad.Keys["5"]);
        Assert.Equal("numpadenter", Numpad.Keys["enter"]);
    }

    [Theory]
    [InlineData("numlock", "numlock")]
    [InlineData("7", "numpad7")]
    [InlineData("0", "numpad0")]
    [InlineData("add", "numpadadd")]
    [InlineData("subtract", "numpadsubtract")]
    [InlineData("multiply", "numpadmultiply")]
    [InlineData("divide", "numpaddivide")]
    [InlineData("decimal", "numpaddecimal")]
    [InlineData("enter", "numpadenter")]
    public async Task EachIdPressesItsKeyOnce(string id, string key)
    {
        Assert.Equal((200, (string?)null), await Make().Press(null, "p/n", id, default));
        Assert.Equal([key], _sent);
    }

    [Theory]
    [InlineData("numpad5")]   // a key sender name, not an id
    [InlineData("ctrl+alt+delete")]
    [InlineData("a")]
    [InlineData("10")]
    [InlineData("Enter")]     // ids are matched exactly
    [InlineData("")]
    public async Task AnythingElseIsRefused(string id)
    {
        Assert.Equal(404, (await Make().Press(null, "p/n", id, default)).Status);
        Assert.Empty(_sent);
    }

    [Theory]
    [InlineData("q/n")]       // a Numpad with control off
    [InlineData("q/s:off")]   // a turned-off card of a Smart Stack
    [InlineData("p/t")]       // another widget type with control on
    [InlineData("p/x")]       // no such widget
    [InlineData(null)]        // no widget named
    public async Task OnlyAWidgetThatAllowsItCanPress(string? widget)
    {
        Assert.Equal(403, (await Make().Press(null, widget, "5", default)).Status);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task ControlIsOffByDefaultAndADisabledPageCountsForNothing()
    {
        File.WriteAllText(_path, """{ "pages": [ { "id": "p", "title": "P", "enabled": true, "widgets": [ { "id": "n", "type": "numpad", "x": 0, "y": 0, "w": 4, "h": 5 } ] } ] }""");
        var numpad = new Numpad(new ConfigStore(_path), NullLogger<Numpad>.Instance) { SendCombo = combo => { _sent.Add(string.Join("+", combo)); return true; } };
        Assert.Equal(403, (await numpad.Press(null, "p/n", "5", default)).Status);
        Assert.Equal(403, (await Make(pageEnabled: false).Press(null, "p/n", "5", default)).Status);
        Assert.Empty(_sent);
    }

    [Fact]
    public async Task AStackCardWithControlOnPresses()
    {
        Assert.Equal(200, (await Make().Press(null, "q/s:on", "9", default)).Status);
        Assert.Equal(["numpad9"], _sent);
    }

    [Fact]
    public async Task AMacHasNoNumLock()
    {
        var numpad = Make();
        numpad.Mac = true;
        Assert.Equal(409, (await numpad.Press(null, "p/n", "numlock", default)).Status);
        Assert.Equal(200, (await numpad.Press(null, "p/n", "1", default)).Status);
        Assert.Equal(["numpad1"], _sent);
    }

    [Fact]
    public async Task AFailedPressSaysSoWithoutTheExceptionText()
    {
        var refused = await Make(send: _ => false).Press(null, "p/n", "5", default);
        Assert.Equal(500, refused.Status);
        var thrown = await Make(send: _ => throw new InvalidOperationException("xdotool: /home/someone/secret")).Press(null, "p/n", "5", default);
        Assert.Equal((500, "the key could not be sent"), thrown);
        var mac = await Make(send: _ => throw new InvalidOperationException(KeySender.AccessibilityHint)).Press(null, "p/n", "5", default);
        Assert.Equal((500, KeySender.AccessibilityHint), mac);
    }

    [Fact]
    public void ThePhoneReachesItOverWiFiButABrowserTabDoesNot()
    {
        Assert.True(Lan.AllowedOverLan("/api/numpad/5"));
        Assert.False(BrowserPanel.AllowedForBrowser("/api/numpad/5"));
    }
}
