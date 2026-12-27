using PhoneBox.Agent;
using Xunit;

/// <summary>Favourites of an All apps widget, starred on the phone (#947).</summary>
public sealed class AppFavoritesTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"phonebox-appfav-{Guid.NewGuid():N}.json");
    private readonly ConfigStore _cfg;

    public AppFavoritesTests()
    {
        File.WriteAllText(_path, """
            {"pages":[{"id":"p","title":"P","widgets":[
              {"id":"a","type":"apps","options":{"title":"Mine","pinned":"safari,  Terminal ,"}},
              {"id":"n","type":"note","options":{"text":"hi"}}]}]}
            """);
        // an old write time, so the next save's differs however coarse the file system's clock is
        File.SetLastWriteTimeUtc(_path, DateTime.UtcNow.AddMinutes(-5));
        _cfg = new ConfigStore(_path);
        _cfg.Get();
    }

    public void Dispose() { try { File.Delete(_path); File.Delete(_path + ".bak"); } catch { } }

    private static AppEntry? Find(string id) => id switch
    {
        "1" => new("1", "Safari", "/a"),
        "2" => new("2", "Notes", "/b"),
        "3" => new("3", "Paper, Please", "/c"),
        _ => null,
    };

    private string? Pinned => _cfg.Get().Pages!.First().Widgets!.First(w => w.Id == "a").Str("pinned");
    private AppFavorites.Result Apply(string? id, bool on, string widget = "a", string page = "p", long? version = null) =>
        AppFavorites.Apply(_cfg, page, widget, id, on, Find, version ?? _cfg.Version);

    [Fact]
    public void AnAppGoesToTheEndOfTheListAndOffItAgain()
    {
        var r = Apply("2", true);
        Assert.Equal((200, "safari, Terminal, Notes"), (r.Status, r.Pinned));
        Assert.Equal("safari, Terminal, Notes", Pinned);
        // written by hand in another case, it is the same app
        Assert.Equal("Terminal, Notes", Apply("1", false).Pinned);
        Assert.Equal("Terminal, Notes", Pinned);
        Assert.Equal("Mine", _cfg.Get().Pages!.First().Widgets!.First().Str("title")); // the other options stay
    }

    [Fact]
    public void NothingIsSavedWhenTheListIsAlreadySo()
    {
        var before = _cfg.Version;
        Assert.Equal(200, Apply("1", true).Status);
        Assert.Equal(200, Apply("2", false).Status);
        Assert.Equal(before, _cfg.Version);
    }

    [Theory]
    [InlineData("9")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("3")] // a comma in its name: the list would read it as two apps
    public void AnAppTheAgentDoesNotListOrCannotWriteIsRefused(string? id)
    {
        var before = _cfg.Version;
        Assert.Equal(400, Apply(id, true).Status);
        Assert.Equal(before, _cfg.Version);
    }

    [Fact]
    public void OnlyAnAllAppsWidgetTakesFavourites()
    {
        Assert.Equal(400, Apply("2", true, widget: "n").Status);
        Assert.Equal(404, Apply("2", true, widget: "missing").Status);
        Assert.Equal(404, Apply("2", true, page: "q").Status);
    }

    [Fact]
    public void NewerSettingsAreNotWrittenOver()
    {
        var stale = _cfg.Version;
        Assert.Equal(200, Apply("2", true).Status);
        Assert.Equal(409, Apply("1", false, version: stale).Status);
        Assert.Equal("safari, Terminal, Notes", Pinned);
    }

    [Fact]
    public void TheListStopsAtItsLimit()
    {
        var full = string.Join(",", Enumerable.Range(1, AppFavorites.MaxCount).Select(i => "App " + i));
        File.WriteAllText(_path, """{"pages":[{"id":"p","title":"P","widgets":[{"id":"a","type":"apps","options":{"pinned":"FULL"}}]}]}""".Replace("FULL", full));
        var cfg = new ConfigStore(_path);
        cfg.Get();
        Assert.Equal("too many favourites", AppFavorites.Apply(cfg, "p", "a", "2", true, Find, cfg.Version).Error);
    }
}
