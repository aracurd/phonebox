using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>One Elgato light on the local network (a Key Light, a Key Light Air, a Ring Light...). Its address stays on this computer.</summary>
public sealed class ElgatoLight
{
    /// <summary>What the phone sends to mean this light. Made from the name once, then kept when the light is renamed.</summary>
    public string? Id { get; set; }
    /// <summary>The name on the phone, and what a Lights widget's "Light name" option matches.</summary>
    public string? Name { get; set; }
    /// <summary>The light's IP address or host name on the local network.</summary>
    public string? Host { get; set; }
    public int Port { get; set; } = LightsConfig.DefaultPort;
}

/// <summary>Lights for the Lights widget (Settings › Connections › Lights). Off by default.</summary>
public sealed partial class LightsConfig
{
    internal const int MaxLights = 8, DefaultPort = 9123, MaxName = 40;

    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
    public List<ElgatoLight> Elgato { get; set; } = [];

    internal static LightsConfig Normalized(LightsConfig? c)
    {
        c ??= new();
        c.Elgato = (c.Elgato ?? []).Where(l => l is not null).Select(Usable).OfType<ElgatoLight>().Take(MaxLights).ToList();
        // the ids already given come first, so adding a light never moves another one's id
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in c.Elgato)
            if (l.Id is null || !IdShape().IsMatch(l.Id) || !ids.Add(l.Id)) l.Id = null;
        foreach (var l in c.Elgato.Where(l => l.Id is null))
        {
            var stem = NotInId().Replace(l.Name!.ToLowerInvariant(), "-").Trim('-') is { Length: > 0 } slug ? slug : "light";
            var id = stem;
            for (var i = 2; !ids.Add(id); i++) id = $"{stem}-{i}";
            l.Id = id;
        }
        return c;
    }

    /// <summary>A usable light (an address on the local network), cleaned; null when it is not one.</summary>
    internal static ElgatoLight? Usable(ElgatoLight l)
    {
        // a name instead of an address is checked when it connects
        if (MqttConfig.CleanHost(l.Host) is not { } host || KlipperConfig.IsPublicLiteral(host)) return null;
        var name = new string((l.Name ?? "").Where(ch => !char.IsControl(ch)).ToArray()).Trim();
        return new ElgatoLight
        {
            Id = l.Id,
            Name = name.Length == 0 ? "Light" : name.Length > MaxName ? name[..MaxName].TrimEnd() : name,
            Host = host,
            Port = l.Port is > 0 and <= 65535 ? l.Port : DefaultPort,
        };
    }

    [GeneratedRegex("^[a-z0-9-]{1,48}$")]
    private static partial Regex IdShape();
    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NotInId();
}
