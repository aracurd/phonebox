namespace PhoneBox.Agent;

/// <summary>
/// Which app a process belongs to, for the Processes widget's "Group by app". Pure functions on the executable's path
/// (and, on Windows, its product name), so every platform's rule is testable on any machine.
/// </summary>
public static class ProcessApps
{
    /// <summary>Starts the name of an app row, so it can never be taken for a process name.</summary>
    public const string Prefix = "app:";

    /// <summary>
    /// The app's name, or null when the process does not belong to one (the caller then keeps the process name).
    /// A path with a drive or a UNC prefix is a Windows path; anything else is read the macOS way (Linux is not grouped).
    /// </summary>
    public static string? AppName(string? path, string? product) =>
        string.IsNullOrWhiteSpace(path) ? null
        : IsWindowsPath(path) ? WindowsApp(path, product)
        : MacApp(path);

    /// <summary>macOS: the outermost <c>.app</c> bundle, so a helper bundle nested inside Chrome counts as Chrome.</summary>
    public static string? MacApp(string? path)
    {
        if (path is null) return null;
        foreach (var part in path.Split('/'))
            if (part.Length > 4 && part.EndsWith(".app", StringComparison.OrdinalIgnoreCase)) return part[..^4];
        return null;
    }

    /// <summary>
    /// Windows: the product name from the file's version info, else the program's folder (the one under Program Files
    /// when there is one). Programs inside the Windows folder are the system's, not an app: they stay one row per process.
    /// </summary>
    public static string? WindowsApp(string? path, string? product)
    {
        if (path is null) return null;
        var parts = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return null;
        if (parts[1].Equals("Windows", StringComparison.OrdinalIgnoreCase)) return null;
        product = product?.Trim();
        // the inbox apps under WindowsApps all carry the OS's product name; taken as an app it would fold them into one row
        if (!string.IsNullOrEmpty(product) && product.Length <= 60 && !IsOsProduct(product)) return product;
        var program = Array.FindIndex(parts, p => p.StartsWith("Program Files", StringComparison.OrdinalIgnoreCase));
        if (program < 0)
        {
            var folder = parts[^2];
            return folder.EndsWith(':') ? null : folder;
        }
        // a program directly in Program Files has no folder of its own that could name it
        if (program + 2 >= parts.Length) return null;
        var under = parts[program + 1];
        // shared components of many vendors, not one app
        if (under.Equals("Common Files", StringComparison.OrdinalIgnoreCase)) return null;
        if (under.Equals("WindowsApps", StringComparison.OrdinalIgnoreCase))
        {
            // every Store app lives here, so the package folder (Name_Version_Arch__Publisher) names the app, not this one
            if (program + 3 >= parts.Length) return null;
            var package = parts[program + 2];
            var cut = package.IndexOf('_');
            return cut > 0 ? package[..cut] : package;
        }
        return under;
    }

    /// <summary>"Microsoft® Windows® Operating System" and its spellings: the OS's own files, which belong to no app.</summary>
    public static bool IsOsProduct(string product) =>
        product.Contains("Operating System", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether <paramref name="candidate"/> makes a better icon for an app row than <paramref name="current"/>: the program
    /// named like the app first (Steam's steam.exe, not steamwebhelper.exe), else the shorter path, which is the main
    /// program more often than a helper deeper in the folder.
    /// </summary>
    public static bool BetterIconPath(string app, string? current, string candidate)
    {
        if (current is null) return true;
        static int Rank(string app, string path)
        {
            var file = path[(path.LastIndexOfAny(['\\', '/']) + 1)..];
            if (file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) file = file[..^4];
            var named = file.Equals(app, StringComparison.OrdinalIgnoreCase)
                || file.Equals(app.Replace(" ", ""), StringComparison.OrdinalIgnoreCase)
                || app.Split(' ').Any(w => w.Equals(file, StringComparison.OrdinalIgnoreCase));
            return named ? 0 : 1;
        }
        var (a, b) = (Rank(app, candidate), Rank(app, current));
        return a != b ? a < b : candidate.Length < current.Length;
    }

    private static bool IsWindowsPath(string path) =>
        path.StartsWith(@"\\", StringComparison.Ordinal) || (path.Length > 2 && path[1] == ':' && (path[2] == '\\' || path[2] == '/'));

    public static bool IsApp(string name) => name.StartsWith(Prefix, StringComparison.Ordinal);
}
