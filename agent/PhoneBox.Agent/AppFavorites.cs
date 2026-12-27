using System.Globalization;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// The favourites of one All apps widget, picked on the phone (#947). Like <see cref="DiscordFavorites"/>, a narrow write
/// into the saved settings: the phone sends the id of an app from the agent's own scan, and only that widget's
/// "Apps shown first" list changes, the same comma-separated names Settings edits.
/// </summary>
public static class AppFavorites
{
    public const string Key = "pinned";
    public const int MaxCount = 50;

    /// <param name="Pinned">The widget's list after the write, as saved.</param>
    public sealed record Result(int Status, string? Error = null, string? Version = null, string? Pinned = null);

    /// <summary>The names in the list, in its order.</summary>
    public static IReadOnlyList<string> Read(WidgetConfig w) =>
        (w.Str(Key) ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <param name="find">The app with this id in the agent's scan, or null.</param>
    /// <param name="version">The settings version the phone has loaded: nothing is written over newer settings.</param>
    public static Result Apply(ConfigStore cfg, string pageId, string widgetId, string? id, bool on, Func<string, AppEntry?> find, long version)
    {
        if (string.IsNullOrEmpty(id) || find(id) is not { } app) return new(400, "Unknown app");
        var name = app.Name.Trim();
        // the list is separated by commas, so such a name would come back as two
        if (name.Length == 0 || name.Contains(',')) return new(400, "This app's name can't be a favourite");

        // Work on a copy: the live config is shared, and a save may still refuse.
        var (current, liveVersion) = cfg.GetLive();
        var copy = JsonSerializer.Deserialize<AgentConfig>(JsonSerializer.Serialize(current, ConfigStore.WriteOpts), ConfigStore.WriteOpts);
        var widget = copy?.Pages?.FirstOrDefault(p => p.Id == pageId)?.Widgets?.FirstOrDefault(w => w.Id == widgetId);
        if (widget is null) return new(404, "widget not found");
        if (widget.Type != AppCatalog.WidgetType) return new(400, "option not allowed");
        if (version != liveVersion) return new(409, ConfigStore.Conflict);

        var names = Read(widget).ToList();
        var has = names.Contains(name, StringComparer.OrdinalIgnoreCase);
        if (on == has) return new(200, null, liveVersion.ToString(CultureInfo.InvariantCulture), string.Join(", ", names)); // already so: no save
        if (on && names.Count >= MaxCount) return new(400, "too many favourites");
        if (on) names.Add(name); else names.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
        var pinned = string.Join(", ", names);
        widget.Set(Key, pinned);
        var err = cfg.Save(JsonSerializer.Serialize(copy, ConfigStore.WriteOpts), version, out var savedVersion);
        if (err == ConfigStore.Conflict) return new(409, err);
        return err is null ? new(200, null, savedVersion.ToString(CultureInfo.InvariantCulture), pinned) : new(400, err);
    }
}
