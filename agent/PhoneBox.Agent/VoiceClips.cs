namespace PhoneBox.Agent;

/// <summary>
/// Voice clips for spoken notifications: a program on this computer (a local text-to-speech model, say) saves one as
/// &lt;id&gt;.mp3, .ogg or .wav in <c>voice/out</c> under the local data folder and names it in POST /api/notify with
/// <c>"audio": "&lt;id&gt;"</c>. The phone fetches it by that id; the program that wrote a clip also deletes it.
/// </summary>
public sealed class VoiceClips(string? dir = null)
{
    public const int MaxBytes = 8 * 1024 * 1024;

    private static readonly (string Extension, string ContentType)[] Formats =
        [(".mp3", "audio/mpeg"), (".ogg", "audio/ogg"), (".wav", "audio/wav")];

    private readonly string _dir = dir ?? Path.Combine(AppPaths.LocalDir, "voice", "out");

    /// <summary>32 hex characters (a UUID without dashes), so an id can't name a path and can't be guessed.</summary>
    public static bool IsValidId(string? id) => id is { Length: 32 } && id.All(char.IsAsciiHexDigit);

    /// <summary>The clip and its content type; null when there is none, or it is empty, too large or can't be read.</summary>
    public (byte[] Bytes, string ContentType)? Read(string? id)
    {
        if (!IsValidId(id)) return null;
        foreach (var (extension, contentType) in Formats)
        {
            var path = Path.Combine(_dir, id + extension);
            if (!File.Exists(path)) continue;
            try
            {
                // the size of the opened file, and no more than that is read: it may be replaced or still growing
                using var file = File.OpenRead(path);
                if (file.Length is 0 or > MaxBytes) return null;
                var bytes = new byte[file.Length];
                file.ReadExactly(bytes);
                return (bytes, contentType);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
        }
        return null;
    }
}
