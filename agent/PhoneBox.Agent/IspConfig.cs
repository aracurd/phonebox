using System.Text.Json.Serialization;

namespace PhoneBox.Agent;

/// <summary>
/// Internet providers' boxes (Settings › Connections › Internet box), one section per provider: each has an API of its own,
/// so its own reader. They share one widget, whose <c>provider</c> option picks the reader.
/// </summary>
public sealed class IspConfig
{
    public FreeboxConfig Freebox { get; set; } = new();

    internal static IspConfig Normalized(IspConfig? c)
    {
        c ??= new();
        c.Freebox ??= new();
        return c;
    }
}

/// <summary>
/// Free's Freebox. There is no address to enter (the box answers at one name on its own network) and no key here: the token
/// the box grants is in a file of its own (see <see cref="FreeboxMonitor.TokenPath"/>). Off by default.
/// </summary>
public sealed class FreeboxConfig
{
    /// <summary>Only <c>true</c> turns it on; any other value a hand edit leaves turns it off.</summary>
    [JsonConverter(typeof(OptInBoolJsonConverter))]
    public bool Enabled { get; set; }
}
