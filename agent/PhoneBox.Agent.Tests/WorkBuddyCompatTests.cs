using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The compatibility layer: reads WorkBuddy files through the schema version found inside
/// the same file, so a caller gets data in a known shape regardless of which WorkBuddy
/// version wrote it. It is the only reader of workspace-display-names.json, and it never
/// trusts a version a probe reported earlier (no TOCTOU window).
/// </summary>
public sealed class WorkBuddyCompatTests : IDisposable
{
    private readonly string _home = Directory.CreateTempSubdirectory("pb-wb-compat-").FullName;

    private string Root => Path.Combine(_home, ".workbuddy");

    public void Dispose() => Directory.Delete(_home, recursive: true);

    [Fact]
    public void No_WorkBuddy_home_returns_null()
    {
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void V1_display_names_are_read()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":1,"workspaces":{"wb-default":{"displayName":"My PC","path":"C:\\Users\\me\\WorkBuddy\\wb-default"},"wb-work":{"displayName":"Office"}}}""");
        var names = WorkBuddyCompat.ReadDisplayNames(out _, _home);
        Assert.NotNull(names);
        // both the key and the real path are addressed to the same display name
        Assert.Equal("My PC", names["wb-default"]);
        Assert.Equal("My PC", names["c:/users/me/workbuddy/wb-default"]);
        Assert.Equal("Office", names["wb-work"]);
    }

    [Fact]
    public void A_file_without_a_version_is_read_as_v1()
    {
        // The old reader never looked at version: any file with a workspaces object was
        // accepted. A missing version is the implicit v1, so the name is still read.
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"workspaces":{"wb-default":{"displayName":"My PC"}}}""");
        var names = WorkBuddyCompat.ReadDisplayNames(out _, _home);
        Assert.NotNull(names);
        Assert.Equal("My PC", names["wb-default"]);
    }

    [Fact]
    public void A_non_numeric_version_returns_null()
    {
        // A version present but not an int is a schema this layer cannot read: fail-loud,
        // unlike a missing version (which is the implicit v1).
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":"1","workspaces":{"wb-default":{"displayName":"My PC"}}}""");
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void An_unknown_schema_version_returns_null()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":99,"workspaces":{"wb-default":{"displayName":"My PC"}}}""");
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void A_malformed_display_names_file_returns_null()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"), "{ broken");
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void A_file_without_workspaces_field_returns_null()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":1,"other":"data"}""");
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void An_empty_workspaces_object_returns_empty_dictionary()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":1,"workspaces":{}}""");
        var names = WorkBuddyCompat.ReadDisplayNames(out _, _home);
        Assert.NotNull(names);
        Assert.Empty(names);
    }

    [Fact]
    public void A_non_object_json_returns_null()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """["version",1]""");
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void The_global_edition_is_read_independently()
    {
        // Write a display-names file for the Global edition only.
        var globalRoot = Directory.CreateDirectory(Path.Combine(_home, ".workbuddy-ai")).FullName;
        File.WriteAllText(Path.Combine(globalRoot, "workspace-display-names.json"),
            """{"version":1,"workspaces":{"global-pc":{"displayName":"Global PC"}}}""");
        var global = WorkBuddyCompat.ReadDisplayNames(out _, _home, WorkBuddyEdition.Global);
        Assert.NotNull(global);
        Assert.Equal("Global PC", global["global-pc"]);

        // The CN edition has no file at all.
        Assert.Null(WorkBuddyCompat.ReadDisplayNames(out _, _home));
    }

    [Fact]
    public void Non_object_workspace_values_are_skipped()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(Path.Combine(Root, "workspace-display-names.json"),
            """{"version":1,"workspaces":{"valid":{"displayName":"My PC"},"invalid":42,"also-valid":{"displayName":"Office"}}}""");
        var names = WorkBuddyCompat.ReadDisplayNames(out _, _home);
        Assert.NotNull(names);
        Assert.Equal(2, names.Count);
        Assert.Equal("My PC", names["valid"]);
        Assert.Equal("Office", names["also-valid"]);
        Assert.False(names.ContainsKey("invalid"));
    }

    [Fact]
    public void A_transient_read_is_reported_as_not_settled()
    {
        Directory.CreateDirectory(Root);
        var file = Path.Combine(Root, "workspace-display-names.json");
        File.WriteAllText(file, """{"version":1,"workspaces":{}}""");
        FileStream held;
        try { held = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None); }
        catch (IOException) { return; }   // this filesystem allows the second open: nothing to observe
        using (held)
        {
            var names = WorkBuddyCompat.ReadDisplayNames(out var settled, _home);
            Assert.Null(names);
            Assert.False(settled);
        }
    }
}
