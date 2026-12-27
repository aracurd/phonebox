using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// DSH PermissionRequest hook: the DSH phone-bridge plugin posts an approval request to this local endpoint and
/// waits for the phone's Allow / Deny decision. An empty response leaves DSH's own approval answerers in place;
/// DSH's ctx.approval seam fails closed when no answerer decides, so a missing phone never grants permission.
/// Unlike Codex/Claude, there is no hook file to install: the DSH plugin owns the address and does the POST itself.
/// </summary>
public static class DshHook
{
    public const string Endpoint = "/api/hooks/dsh/permission";

    public static async Task<object?> HandleAsync(JsonElement input, ConfigStore cfg, ApprovalStore approvals,
        SessionMonitor sessions, CancellationToken aborted)
    {
        // DSH has its own settings (switch, how long the phone may take, Only when I am away); none of them fall back to
        // Claude Code's, so turning DSH on or off never changes what another agent does. The project comes from cwd.
        // The bridge may supply its own approval id so that, when the computer UI answers first, it can withdraw this
        // exact card from the phone. The id never grants anything: the decision still comes only from the phone.
        var dsh = cfg.Get().Dsh;
        var output = await ClaudeHook.HandlePermissionAsync(input, cfg, approvals, sessions, aborted, "DSH",
            sessionPrefix: null, allowQuestions: false, phoneApprovalsOverride: dsh.PhoneApprovals,
            approvalIdOverride: ApprovalId(input),
            timeoutSecOverride: dsh.TimeoutSec, onlyWhenAwayOverride: dsh.OnlyWhenAway);
        // The switch can be turned off while the card is still waiting: an Allow tapped afterwards must not grant
        // anything, so the prompt goes back to DSH's own answerers (which is what an empty answer means).
        if (output is not null && !cfg.Get().Dsh.PhoneApprovals)
        {
            approvals.Skipped("DSH", "Ask on the phone was turned off while the card waited; the answer is dropped");
            return null;
        }
        return output;
    }

    /// <summary>
    /// DSH's own id for the approval, which becomes the card id so the plugin can withdraw it later. Only a short
    /// [A-Za-z0-9-] id is taken: it is used as a dictionary key next to the other agents' cards, and a long or odd value
    /// could collide with one of them (a collision would overwrite that card and leave it waiting forever).
    /// </summary>
    private static string? ApprovalId(JsonElement input)
    {
        if (input.ValueKind != JsonValueKind.Object || !input.TryGetProperty("approval_id", out var id)
            || id.ValueKind != JsonValueKind.String) return null;
        var value = id.GetString();
        if (value is not { Length: > 0 and <= 64 }) return null;
        foreach (var ch in value)
            if (!char.IsAsciiLetterOrDigit(ch) && ch != '-') return null;
        return value;
    }
}
