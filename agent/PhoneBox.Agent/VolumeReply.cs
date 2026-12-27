namespace PhoneBox.Agent;

/// <summary>The reply to a volume action from the phone (<c>/api/volume</c>, <c>/api/media/volume</c>).</summary>
internal static class VolumeReply
{
    /// <summary>
    /// The reading after the action; no content when the action was done but the reading after it failed (a mute query
    /// that timed out), so the phone does not take a done toggle for a failed one and toggle back; 400 when it failed.
    /// </summary>
    internal static IResult For<T>(bool ok, Func<AudioSnapshot?> after, Func<AudioSnapshot, T> shape) =>
        !ok ? Results.BadRequest() : after() is { } a ? Results.Json(shape(a)) : Results.NoContent();
}
