namespace PhoneBox.Agent;

/// <summary>
/// A WorkBuddy edition: its config folder under the user home and the prefix its session ids carry.
/// The two editions differ only in these two values, so one small type replaces a family of resolvers.
/// Cn is the default everywhere, which keeps single-edition behaviour unchanged.
/// </summary>
/// <param name="Id">A stable key for the edition (cn / global), used in caches and logs.</param>
/// <param name="Folder">The config folder under the user home (.workbuddy / .workbuddy-ai).</param>
/// <param name="IdPrefix">The prefix on sessions read from this edition (workbuddy: / workbuddy-ai:).</param>
public sealed record WorkBuddyEdition(string Id, string Folder, string IdPrefix)
{
    /// <summary>中国版 — data root ~/.workbuddy.</summary>
    public static readonly WorkBuddyEdition Cn = new("cn", ".workbuddy", "workbuddy:");

    /// <summary>国际版 — data root ~/.workbuddy-ai.</summary>
    public static readonly WorkBuddyEdition Global = new("global", ".workbuddy-ai", "workbuddy-ai:");

    /// <summary>The edition this one is not: the registry a shared-projects transcript
    /// is checked against, and the cache slot that must not answer for this one.</summary>
    public WorkBuddyEdition Other => ReferenceEquals(this, Cn) ? Global : Cn;

    /// <summary>All editions, in the stable lookup order (CN first): a hook's input
    /// carries no edition mark — only the id the chat itself put in "session_id" — so a
    /// reader that must find the chat's row checks every edition's prefix, and the
    /// CN-first order keeps a single-edition (CN) machine reading exactly what it read before.</summary>
    internal static readonly WorkBuddyEdition[] LookupOrder = [Cn, Global];

    /// <summary>
    /// The chat's row on the sessions feed, whatever edition it belongs to: the first
    /// edition whose own prefix matches the bare session id wins (CN first). A machine
    /// with one edition finds its rows exactly as before; with both installed a
    /// Global chat's questions and approvals are no longer lost to a CN-only lookup.
    /// <paramref name="sessionPrefix"/> is what the caller already knows: when it is a
    /// WorkBuddy prefix both editions are still tried (a hook's input names no edition),
    /// and any other prefix (claude:, opencode:...) is matched as given, unchanged.
    /// </summary>
    public static AgentSession? FindSession(IReadOnlyList<AgentSession> rows, string sessionId, string? sessionPrefix)
    {
        if (sessionPrefix is null || sessionPrefix == Cn.IdPrefix || sessionPrefix == Global.IdPrefix)
            return LookupOrder.Select(e => e.IdPrefix + sessionId)
                .Select(full => rows.FirstOrDefault(s => s.Id == full))
                .FirstOrDefault(s => s is not null);
        return rows.FirstOrDefault(s => s.Id == sessionPrefix + sessionId);
    }
}
