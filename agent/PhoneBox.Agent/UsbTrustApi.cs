namespace PhoneBox.Agent;

/// <summary>
/// Trust and Ignore for a USB phone that waits (Settings › Phone connection, see <see cref="UsbTrust"/>). They answer on
/// the local port only: they are not in <see cref="Lan.AllowedOverLan"/> or the USB link's list, so the request gate
/// refuses them on the phone's ports, and the filter here answers 404 on any other port as well. A phone must never be
/// able to trust itself.
/// </summary>
public static class UsbTrustApi
{
    public const string TrustPath = "/api/settings/usb-trust", IgnorePath = "/api/settings/usb-ignore";

    public static void Map(IEndpointRouteBuilder app, int localPort)
    {
        app.MapPost(TrustPath, (HttpRequest req, string? serial, UsbTrust trust) => Answer(trust.Trust(serial, Expected(req))))
            .AddEndpointFilter(async (c, next) => c.HttpContext.Connection.LocalPort == localPort ? await next(c) : Results.NotFound());
        app.MapPost(IgnorePath, (HttpRequest req, string? serial, UsbTrust trust) => Answer(trust.Ignore(serial, Expected(req))))
            .AddEndpointFilter(async (c, next) => c.HttpContext.Connection.LocalPort == localPort ? await next(c) : Results.NotFound());
    }

    private static long? Expected(HttpRequest req) => long.TryParse(req.Headers["X-Config-Version"], out var v) ? v : null;

    private static IResult Answer(UsbTrust.Result r) => r.Status switch
    {
        200 => Results.Json(new { ok = true, version = r.Version, trustedUsbSerials = r.TrustedUsbSerials, ignoredDeviceSerials = r.IgnoredDeviceSerials }),
        404 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status404NotFound),
        409 => Results.Json(new { error = r.Error }, statusCode: StatusCodes.Status409Conflict),
        _ => Results.BadRequest(new { error = r.Error }),
    };

    /// <summary>
    /// For PUT /api/settings: puts the stored trusted serials back into <paramref name="proposed"/> when it differs (a page
    /// loaded before a Trust, a script without them). True when it changed something, so the body is written again.
    /// </summary>
    internal static bool KeepTrusted(AgentConfig? proposed, AgentConfig current)
    {
        if (proposed is null) return false;
        var stored = current.TrustedUsbSerials;
        var given = proposed.TrustedUsbSerials;
        if (stored is null ? given is null : given is not null && given.SequenceEqual(stored, StringComparer.Ordinal)) return false;
        proposed.TrustedUsbSerials = stored?.ToList();
        return true;
    }
}
