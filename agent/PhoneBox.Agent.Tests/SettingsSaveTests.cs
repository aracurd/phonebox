using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The settings page's save against the settings stored when it commits (#2002): a save that ends while another one is
/// on its way, or a change made without the commit lock, keeps its keys and tokens.
/// </summary>
public sealed class SettingsSaveTests : IDisposable
{
    private const string Url = "http://ha.local:8123";
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "phonebox-save-" + Guid.NewGuid().ToString("N"));
    private readonly ConfigStore _cfg;

    public SettingsSaveTests()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, Settings("old"));
        _cfg = new ConfigStore(path);
    }

    private static string Settings(string token) => $$$"""{"homeAssistant":{"url":"{{{Url}}}","token":"{{{token}}}"}}""";

    // what a page that got the token redacted sends back: the token left out
    private const string Redacted = $$$"""{"homeAssistant":{"url":"{{{Url}}}"}}""";

    private string? Token => _cfg.GetLive().Config.HomeAssistant.Token;

    [Fact]
    public void ASaveThatEndedWhileThisOneWasOnItsWayKeepsItsNewToken()
    {
        // the request is checked against the settings of the moment it arrived...
        var early = SettingsSave.Prepare(Redacted, _cfg.GetLive().Config);
        Assert.Null(early.Error);
        Assert.Contains("\"old\"", early.Body); // writing this body, as the endpoint did, would bring the old token back
        // ...and another save changes the token before this one reaches the commit lock
        Assert.Null(_cfg.Save(Settings("new")));

        var (err, _, _) = SettingsSave.Commit(_cfg, Redacted, expected: null);
        Assert.Null(err);
        Assert.Equal("new", Token);
    }

    [Fact]
    public void AChangeMadeWithoutTheCommitLockBetweenTheReadAndTheWriteIsNotOverwritten()
    {
        // a phone blocked (PhoneAccess) or a USB phone trusted (UsbTrust) writes without the commit lock
        var writes = 0;
        var (err, _, _) = SettingsSave.Commit(_cfg, Redacted, expected: null,
            beforeWrite: () => { if (writes++ == 0) Assert.Null(_cfg.Save(Settings("rotated"))); });
        Assert.Null(err);
        Assert.Equal(2, writes); // prepared again once
        Assert.Equal("rotated", Token);
    }

    [Fact]
    public void ATokenClearedMeanwhileIsNotBroughtBack()
    {
        // the request is checked while the token is still there...
        var early = SettingsSave.Prepare(Redacted, _cfg.GetLive().Config);
        Assert.Contains("\"old\"", early.Body); // writing this body would bring the cleared token back
        // then another save clears it before this one reaches the commit lock
        Assert.Null(_cfg.Save(Settings("")));
        var (err, _, _) = SettingsSave.Commit(_cfg, Redacted, expected: null);
        Assert.Null(err);
        Assert.True(string.IsNullOrEmpty(Token));
    }

    [Fact]
    public void AVersionedSaveStillGetsTheConflict()
    {
        var loaded = _cfg.GetLive().Version;
        Assert.Null(_cfg.Save(Settings("new")));
        var (err, _, _) = SettingsSave.Commit(_cfg, Redacted, expected: loaded);
        Assert.Equal(ConfigStore.Conflict, err);
        Assert.Equal("new", Token);
    }

    [Fact]
    public void AnOutOfDateVersionedSaveGetsTheConflictBeforeItsChecks()
    {
        var loaded = _cfg.GetLive().Version;
        // another save makes the Wi-Fi key equal to the webhook key this body keeps
        Assert.Null(_cfg.Save("""{"lan":{"enabled":true,"token":"k1","webhookToken":"k2"}}"""));
        var body = """{"lan":{"enabled":true,"token":"k2"}}""";
        var (err, _, _) = SettingsSave.Commit(_cfg, body, expected: loaded);
        Assert.Equal(ConfigStore.Conflict, err);
    }

    [Fact]
    public void AnUnversionedSaveGivesUpAfterThreeChangesInARow()
    {
        var writes = 0;
        var (err, _, _) = SettingsSave.Commit(_cfg, Redacted, expected: null,
            beforeWrite: () => Assert.Null(_cfg.Save(Settings("change-" + ++writes))));
        Assert.Equal(ConfigStore.Conflict, err);
        Assert.Equal(SettingsSave.Attempts, writes);
        Assert.Equal("change-" + SettingsSave.Attempts, Token);
    }

    [Fact]
    public void ABadSaveIsRefusedBeforeItIsWritten()
    {
        var bad = """{"lan":{"enabled":true,"token":"same-key","webhookToken":"same-key"}}""";
        var (err, _, _) = SettingsSave.Commit(_cfg, bad, expected: null);
        Assert.Contains("must be different", err);
        Assert.Equal("old", Token);
    }

    [Fact]
    public void ASteamProfileUrlAsksForALookupAndTakesTheAccountIdFoundForIt()
    {
        var body = """
            {"steam":{"enabled":true,"apiKey":"key","steamId":"https://steamcommunity.com/id/someone"},
             "pages":[{"id":"p","title":"P","widgets":[{"id":"s","type":"steam","x":0,"y":0,"w":4,"h":4}]}]}
            """;
        var first = SettingsSave.Prepare(body, _cfg.GetLive().Config);
        Assert.Null(first.Error);
        Assert.Equal(new SettingsSave.SteamLookup("https://steamcommunity.com/id/someone", "key"), first.Steam);
        var (err, _, _) = SettingsSave.Commit(_cfg, body, expected: null, steamId: "76561197960287930");
        Assert.Null(err);
        Assert.Equal("76561197960287930", _cfg.GetLive().Config.Steam.SteamId);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }
}
