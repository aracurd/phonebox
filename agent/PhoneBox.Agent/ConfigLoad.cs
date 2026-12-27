using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>A value in config.json of the wrong JSON type that a load left out: where it is, never what it was.</summary>
/// <param name="Path">The setting, as config.json names it (<c>display.rotationSec</c>, <c>rules[2].when</c>).</param>
/// <param name="Line">Its line in the file, when it could be found.</param>
/// <param name="Expected">What belongs there: bool, number, text, list or object; for a left-out entry whose own value was
/// wrong, entry, and for one with a wrong value inside, value.</param>
/// <param name="Entry">The list or dictionary entry that was left out whole for it, or null when only the value was.</param>
public sealed record IgnoredValue(string Path, int? Line, string Expected, string? Entry);

/// <summary>config.json could not be read: where, when it is a setting that must be exactly right, and the line. Never the
/// value.</summary>
public sealed class ConfigUnreadableException(string? setting, int? line, Exception inner)
    : JsonException(setting is null ? "the settings file is not valid JSON" : $"{setting} has a value of the wrong type, and it must be exactly right", inner)
{
    public string? Setting { get; } = setting;
    public int? Line { get; } = line;
}

/// <summary>
/// Reads config.json from disk so that a hand-edited value of the wrong JSON type does not stop the whole file from
/// loading: in a section (an object outside any list) the value is left out and the setting keeps its default; an entry of
/// a list or a dictionary with such a value anywhere inside is left out whole, so a shortcut never runs with half its
/// arguments, a rule never loses a condition and a switch the user turned off never comes back on (a page's widgets are
/// entries of their own: a bad widget goes, its page stays). What was left out is reported by its path.
/// <para>
/// Settings that decide who may connect stay strict: a wrong value there still makes the file unreadable, and
/// <see cref="ConfigStore"/> then keeps it as it is (<see cref="ConfigStore.UnreadableCopy"/>). The rule for a setting
/// added later: it is strict when its default allows more, or sends something less protected, than the user's value
/// could have. ConfigLoadTests lists every switch whose default is on and every list whose absence means "all", so a
/// new one has to be decided.
/// </para>
/// Only reads of the file use these options; a request body (the settings page's save, a script's PUT) is still read
/// with <see cref="ConfigStore.ReadOpts"/> and refused when a value has the wrong type.
/// </summary>
public static class ConfigLoad
{
    /// <summary>The strict settings, as Type.Property: a value of the wrong type there makes the file unreadable, as before,
    /// and so does anything wrong inside them.</summary>
    internal static readonly HashSet<string> Strict = new(StringComparer.Ordinal)
    {
        "AgentConfig.TrustedUsbSerials", "AgentConfig.IgnoredDeviceSerials", "AgentConfig.BlockedPhoneIds",
        "AgentConfig.Lan", "AgentConfig.Plugins", "AgentConfig.DeviceSerial", "AgentConfig.Phones",
        "AgentConfig.Updates", "ComputerTimeConfig.Ignore",
    };

    /// <summary>Of the strict settings, those where null is refused too: their default allows more than any list could.
    /// (trustedUsbSerials is null in a file from before it existed; lan's defaults are all off.)</summary>
    internal static readonly HashSet<string> NoNull = new(StringComparer.Ordinal)
    {
        "AgentConfig.IgnoredDeviceSerials", "AgentConfig.BlockedPhoneIds", "AgentConfig.Phones", "AgentConfig.Updates",
        "ComputerTimeConfig.Ignore",
    };

    /// <summary>Switches whose default allows more, or shares or approves more, than the user's value could, with the value
    /// that does not: a value there that is not true or false reads as that one, and is reported. A missing one keeps its
    /// default.</summary>
    internal static readonly Dictionary<string, bool> Careful = new(StringComparer.Ordinal)
    {
        ["ClaudeConfig.PhoneApprovals"] = false,
        ["ClaudeConfig.OnlyWhenAway"] = true,
        ["WorkBuddyConfig.OnlyWhenAway"] = true,
        ["DshConfig.OnlyWhenAway"] = true,
        ["OpenCodeConfig.OnlyWhenAway"] = true,
        ["MqttConfig.Tls"] = true,
        ["PhotoFrameConfig.Subfolders"] = false,
        ["ComputerNotificationsConfig.TitleOnly"] = true,
        ["PhoneMicConfig.StartMuted"] = true,
        ["DisplayConfig.FollowComputerLock"] = true,
        ["DisplayConfig.LockPhoneWithShortcut"] = true,
    };

    /// <summary>Sections whose defaults hold a careful switch's less careful value while their feature is on by default:
    /// they must be objects, or a section left out would bring that default back.</summary>
    internal static readonly HashSet<string> Guarded = new(StringComparer.Ordinal) { "AgentConfig.Claude", "AgentConfig.OpenCode", "AgentConfig.Display" };

    /// <summary>Lists inside a list entry whose own entries are independent: one is left out alone, not its parent.</summary>
    internal static readonly HashSet<string> IndependentEntries = new(StringComparer.Ordinal) { "PageConfig.Widgets" };

    public static readonly JsonSerializerOptions LoadOpts = new(ConfigStore.ReadOpts)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { Modify } },
    };

    /// <summary>The settings in <paramref name="json"/> and what was left out of them. Throws as before for a file that is
    /// not JSON, or whose strict settings have a value of the wrong type.</summary>
    public static (AgentConfig Config, IReadOnlyList<IgnoredValue> Ignored) Read(string json)
    {
        var previous = current;
        var collector = new Collector();
        current = collector;
        try
        {
            var config = JsonSerializer.Deserialize<AgentConfig>(json, LoadOpts) ?? new AgentConfig();
            return (config, collector.Ignored.Count == 0 ? [] : WithLines(json, collector.Ignored));
        }
        catch (JsonException ex) when (ex is not ConfigUnreadableException)
        {
            if (collector.StrictAt is { } at)
                throw new ConfigUnreadableException(Join(at.Path), LineOf(LinesOf(json), at.Raw), ex);
            throw new ConfigUnreadableException(null, ex.LineNumber is { } n ? (int)n + 1 : null, ex);
        }
        finally { current = previous; }
    }

    // One load at a time per thread: the options are shared, what a load collects is not.
    [ThreadStatic] private static Collector? current;

    private sealed class Collector
    {
        public readonly List<(List<string> Path, List<string> Raw, string Expected, List<string>? Entry)> Ignored = [];
        public readonly List<string> Path = [];
        public readonly List<string> Raw = []; // the same with a dictionary's real keys: only to find the line, never shown
        public int StrictDepth, EntryDepth;
        public bool StrictFailed; // a strict setting had a wrong value: the whole load fails, as before, whatever is around it
        public (List<string> Path, List<string> Raw)? StrictAt; // which one
        public object? SkipFor; // the converter whose value was left out: its property's Set is skipped, and only that one
        public (List<string> Path, List<string> Raw)? FailedAt; // the innermost value that failed, while its entry is left out
        public void Push(string shown, string raw) { Path.Add(shown); Raw.Add(raw); }
        public void Pop() { Path.RemoveAt(Path.Count - 1); Raw.RemoveAt(Raw.Count - 1); }
        public (List<string>, List<string>) Here() => ([.. Path], [.. Raw]);
    }

    private static readonly Regex KeyLike = new(@"^[A-Za-z0-9_.:-]{1,64}$", RegexOptions.CultureInvariant);

    private static void Modify(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || info.Type.Assembly != typeof(AgentConfig).Assembly) return;
        // A bad value in the schedule disables the whole schedule through its parent's default.
        if (info.Type == typeof(ActiveHoursConfig)) return;
        foreach (var p in info.Properties)
        {
            var member = $"{info.Type.Name}.{(p.AttributeProvider as System.Reflection.MemberInfo)?.Name ?? p.Name}";
            var name = p.Name.Length > 0 && char.IsUpper(p.Name[0]) ? JsonNamingPolicy.CamelCase.ConvertName(p.Name) : p.Name;
            if (Strict.Contains(member))
            {
                // a converter of its own (blockedPhoneIds, plugins) still reads it, inside: this one only names it
                p.CustomConverter = (JsonConverter)Activator.CreateInstance(typeof(StrictConverter<>).MakeGenericType(p.PropertyType),
                    name, NoNull.Contains(member), p.CustomConverter)!;
                continue;
            }
            // OptInBool reads anything but true as off: right for a switch that shares or allows, not for one whose on is
            // the careful side
            if (Careful.TryGetValue(member, out var careful) && p.PropertyType == typeof(bool))
            {
                p.CustomConverter = new CarefulConverter(name, careful);
                continue;
            }
            var guarded = Guarded.Contains(member);
            // a converter of its own already decides what a wrong value means (OptInBool, the lenient sections, ...): it
            // only gets the setting's name, for the reports of what is read inside it
            if (p.CustomConverter is { } own)
            {
                if (own is not JsonConverterFactory && own.Type == p.PropertyType)
                    p.CustomConverter = (JsonConverter)Activator.CreateInstance(typeof(NamedConverter<>).MakeGenericType(p.PropertyType), name, own, guarded)!;
                continue;
            }
            // a constructor parameter (a positional record) is not set through Set: its failure goes on to its entry
            if (p.Set is null || p.AssociatedParameter is not null) continue;
            var element = ElementType(p.PropertyType, out var dictionary);
            var converter = element is null
                ? (JsonConverter)Activator.CreateInstance(typeof(ValueConverter<>).MakeGenericType(p.PropertyType), name, guarded)!
                : (JsonConverter)Activator.CreateInstance(typeof(EntriesConverter<,>).MakeGenericType(p.PropertyType, element), name, dictionary, IndependentEntries.Contains(member))!;
            p.CustomConverter = converter;
            var set = p.Set;
            p.Set = (target, value) =>
            {
                if (current is { } c && ReferenceEquals(c.SkipFor, converter)) { c.SkipFor = null; return; }
                set(target, value);
            };
        }
    }

    /// <summary>The entry type of a list, array, set or string-keyed dictionary; null for any other type.</summary>
    private static Type? ElementType(Type type, out bool dictionary)
    {
        dictionary = false;
        if (type == typeof(string)) return null;
        if (type.IsArray) return type.GetElementType();
        if (!type.IsGenericType) return null;
        var def = type.GetGenericTypeDefinition();
        var args = type.GetGenericArguments();
        if (def == typeof(List<>) || def == typeof(HashSet<>) || def == typeof(IReadOnlyList<>) || def == typeof(IList<>) || def == typeof(IEnumerable<>))
            return args[0];
        if ((def == typeof(Dictionary<,>) || def == typeof(IReadOnlyDictionary<,>) || def == typeof(IDictionary<,>)) && args[0] == typeof(string))
        {
            dictionary = true;
            return args[1];
        }
        return null;
    }

    private static string ExpectedOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (type == typeof(bool)) return "bool";
        if (type == typeof(string)) return "text";
        if (type.IsEnum || type == typeof(int) || type == typeof(long) || type == typeof(double) || type == typeof(float) || type == typeof(decimal) || type == typeof(short) || type == typeof(byte)) return "number";
        if (ElementType(type, out var dictionary) is not null) return dictionary ? "object" : "list";
        return "object";
    }

    /// <summary>A setting with a converter of its own: read by it, under the setting's name.</summary>
    private sealed class NamedConverter<T>(string name, JsonConverter<T> own, bool guarded) : JsonConverter<T>
    {
        public override bool HandleNull => guarded || own.HandleNull;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var c = current;
            if (guarded) Guard(c, name, ref reader);
            c?.Push(name, name);
            try { return own.Read(ref reader, typeToConvert, options); }
            finally { c?.Pop(); }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => own.Write(writer, value, options);
    }

    /// <summary>A switch whose careful value is known (<see cref="Careful"/>): true or false as written; anything else is that
    /// value, and is reported.</summary>
    private sealed class CarefulConverter(string name, bool careful) : JsonConverter<bool>
    {
        public override bool HandleNull => true;

        public override bool Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType is JsonTokenType.True or JsonTokenType.False) return reader.GetBoolean();
            reader.Skip();
            if (current is { } c && c.StrictDepth == 0)
            {
                c.Push(name, name);
                if (c.EntryDepth > 0) { c.FailedAt ??= c.Here(); c.Pop(); throw new JsonException("true or false expected"); }
                var (path, raw) = c.Here();
                c.Ignored.Add((path, raw, careful ? "bool-on" : "bool-off", null));
                c.Pop();
            }
            return careful;
        }

        public override void Write(Utf8JsonWriter writer, bool value, JsonSerializerOptions options) => writer.WriteBooleanValue(value);
    }

    /// <summary>A section whose defaults are less careful than its user's could be must be an object: a section left out,
    /// or null, would bring those defaults back.</summary>
    private static void Guard(Collector? c, string name, ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.StartObject) return;
        if (c is not null)
        {
            c.StrictFailed = true;
            c.Push(name, name);
            c.StrictAt = c.Here();
            c.Pop();
        }
        throw new JsonException("an object expected");
    }

    /// <summary>A value whose failure is the whole file's, as before: the strict settings and everything inside them.</summary>
    private sealed class StrictConverter<T>(string name, bool noNull, JsonConverter? own) : JsonConverter<T>
    {
        private readonly JsonConverter<T>? inner = own as JsonConverter<T>;

        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var c = current;
            if (c is null) return Inner(ref reader, typeToConvert, options);
            c.Push(name, name);
            c.StrictDepth++;
            try
            {
                if (noNull && reader.TokenType == JsonTokenType.Null) throw new JsonException("null");
                return Inner(ref reader, typeToConvert, options);
            }
            catch (JsonException) when (!c.StrictFailed)
            {
                c.StrictFailed = true;
                c.StrictAt = c.Here();
                throw;
            }
            finally { c.StrictDepth--; c.Pop(); }
        }

        private T? Inner(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (inner is null) return JsonSerializer.Deserialize<T>(ref reader, options);
            if (reader.TokenType == JsonTokenType.Null && !inner.HandleNull) return default;
            return inner.Read(ref reader, typeToConvert, options);
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (inner is null) JsonSerializer.Serialize(writer, value, options);
            else inner.Write(writer, value, options);
        }
    }

    /// <summary>A setting in a section: a value of the wrong type is left out and the setting keeps its default. Inside a
    /// list entry, or a strict setting, the failure goes on to the entry, or to the file, as it did before.</summary>
    private sealed class ValueConverter<T>(string name, bool guarded) : JsonConverter<T>
    {
        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var c = current;
            if (c is null) return JsonSerializer.Deserialize<T>(ref reader, options);
            if (guarded) Guard(c, name, ref reader);
            c.Push(name, name);
            try
            {
                var copy = reader;
                try
                {
                    var value = JsonSerializer.Deserialize<T>(ref copy, options);
                    reader = copy;
                    return value;
                }
                catch (JsonException) when (c.StrictDepth == 0 && !c.StrictFailed)
                {
                    if (c.EntryDepth > 0) { c.FailedAt ??= c.Here(); throw; }
                    reader.Skip();
                    var (path, raw) = c.Here();
                    c.Ignored.Add((path, raw, ExpectedOf(typeof(T)), null));
                    c.SkipFor = this;
                    return default;
                }
            }
            finally { c.Pop(); }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
    }

    /// <summary>
    /// A list or a dictionary, read entry by entry: an entry with a value of the wrong type anywhere inside is left out
    /// whole. Inside another entry its failure is that entry's, unless its entries are independent (a page's widgets).
    /// </summary>
    private sealed class EntriesConverter<T, TEntry>(string name, bool dictionary, bool independent) : JsonConverter<T>
    {
        public override bool HandleNull => true;

        public override T? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var c = current;
            if (c is null) return JsonSerializer.Deserialize<T>(ref reader, options);
            if (reader.TokenType == JsonTokenType.Null) return default; // null reads as before; Normalize gives the default
            c.Push(name, name);
            try
            {
                if (reader.TokenType != (dictionary ? JsonTokenType.StartObject : JsonTokenType.StartArray))
                {
                    if (c.StrictDepth > 0 || c.EntryDepth > 0 || c.StrictFailed)
                    {
                        c.FailedAt ??= c.Here();
                        throw new JsonException(dictionary ? "an object expected" : "a list expected");
                    }
                    reader.Skip();
                    var (path, raw) = c.Here();
                    c.Ignored.Add((path, raw, dictionary ? "object" : "list", null));
                    c.SkipFor = this;
                    return default;
                }
                var boundary = c.StrictDepth == 0 && (c.EntryDepth == 0 || independent);
                var list = new List<TEntry>();
                var map = dictionary ? new Dictionary<string, TEntry>(StringComparer.Ordinal) : null;
                var index = 0;
                while (reader.Read())
                {
                    if (reader.TokenType == (dictionary ? JsonTokenType.EndObject : JsonTokenType.EndArray)) break;
                    string? key = null;
                    if (dictionary)
                    {
                        key = reader.GetString() ?? "";
                        reader.Read();
                    }
                    // a dictionary's key is the user's own text: in a report it is shown only when it looks like an id
                    c.Push(dictionary ? (KeyLike.IsMatch(key!) ? $"[{key}]" : $"[{index}]") : $"[{index}]", dictionary ? key! : $"[{index}]");
                    c.EntryDepth++;
                    var copy = reader;
                    try
                    {
                        var value = JsonSerializer.Deserialize<TEntry>(ref copy, options);
                        reader = copy;
                        if (dictionary) map![key!] = value!;
                        else list.Add(value!);
                    }
                    catch (JsonException) when (boundary && !c.StrictFailed)
                    {
                        reader.Skip();
                        var entry = c.Here();
                        var at = c.FailedAt ?? entry;
                        c.FailedAt = null;
                        c.Ignored.Add((at.Item1, at.Item2, at.Item1.Count == entry.Item1.Count ? "entry" : "value", entry.Item1));
                    }
                    finally
                    {
                        c.EntryDepth--;
                        c.Pop();
                    }
                    index++;
                }
                return Build(list, map);
            }
            finally { c.Pop(); }
        }

        private static T Build(List<TEntry> list, Dictionary<string, TEntry>? map)
        {
            var type = typeof(T);
            if (map is not null) return (T)(object)map;
            if (type.IsArray) return (T)(object)list.ToArray();
            if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>)) return (T)Activator.CreateInstance(type, list)!;
            return (T)(object)list;
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, options);
    }

    /// <summary>The reports, each with the line of its value in <paramref name="json"/> where it can be found.</summary>
    private static List<IgnoredValue> WithLines(string json, List<(List<string> Path, List<string> Raw, string Expected, List<string>? Entry)> ignored)
    {
        var lines = LinesOf(json);
        return ignored.Select(i =>
        {
            if (LineOf(lines, i.Raw) is { } line) return new IgnoredValue(Join(i.Path), line, i.Expected, i.Entry is null ? null : Join(i.Entry));
            // a place this reader does not name (a key of a dictionary inside an entry): the entry it is in, and its line
            if (i.Entry is { } entry)
                return new IgnoredValue(Join(entry), LineOf(lines, i.Raw.Take(entry.Count).ToList()), "entry", Join(entry));
            return new IgnoredValue(Join(i.Path), null, i.Expected, null);
        }).ToList();
    }

    /// <summary>The line of a place: as written first, so two keys of a dictionary that differ only in case each find
    /// their own, then in any case, as the load matches a setting's name; none where two places share that (0).</summary>
    private static int? LineOf(Dictionary<string, int> lines, List<string> raw) =>
        lines.TryGetValue("\u0002" + string.Join("\u0001", raw), out var exact) ? exact
        : lines.TryGetValue(Key(raw), out var any) && any > 0 ? any : null;

    private static string Join(List<string> path)
    {
        var sb = new StringBuilder();
        foreach (var part in path)
        {
            if (part.StartsWith('[')) sb.Append(part);
            else { if (sb.Length > 0) sb.Append('.'); sb.Append(part); }
        }
        return sb.ToString();
    }

    private static string Key(IEnumerable<string> path) => string.Join("\u0001", path.Select(p => p.ToLowerInvariant()));

    /// <summary>The line of every value in the document, by its path (property names lower-cased, as the load matches them).</summary>
    private static Dictionary<string, int> LinesOf(string json)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        var bytes = Encoding.UTF8.GetBytes(json);
        var newlines = new List<int>();
        for (var i = 0; i < bytes.Length; i++) if (bytes[i] == (byte)'\n') newlines.Add(i);
        int LineAt(long offset) { var k = newlines.BinarySearch((int)offset); return (k < 0 ? ~k : k) + 1; }
        var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        var path = new List<string>();
        var frames = new List<(bool Array, int Next)>(); // the containers the reader is in, innermost last
        string? property = null;
        try
        {
            while (reader.Read())
            {
                var token = reader.TokenType;
                if (token == JsonTokenType.PropertyName) { property = reader.GetString(); continue; }
                if (token is JsonTokenType.EndObject or JsonTokenType.EndArray)
                {
                    frames.RemoveAt(frames.Count - 1);
                    if (frames.Count > 0) path.RemoveAt(path.Count - 1); // the container's own name, below the root
                    continue;
                }
                var named = frames.Count > 0;
                if (named)
                {
                    var (array, next) = frames[^1];
                    path.Add(array ? $"[{next}]" : property ?? "");
                    if (array) frames[^1] = (true, next + 1);
                    // two places that differ only in case (keys of a dictionary) have no line in any case: not the wrong one
                    if (!result.TryAdd(Key(path), LineAt(reader.TokenStartIndex))) result[Key(path)] = 0;
                    result.TryAdd("\u0002" + string.Join("\u0001", path), LineAt(reader.TokenStartIndex));
                }
                if (token is JsonTokenType.StartObject or JsonTokenType.StartArray) frames.Add((token == JsonTokenType.StartArray, 0));
                else if (named) path.RemoveAt(path.Count - 1);
            }
        }
        catch (JsonException) { }
        return result;
    }
}
