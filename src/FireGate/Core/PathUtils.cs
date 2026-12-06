using System.Text.Encodings.Web;
using System.Text.Json;

namespace FireGate.Core;

public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static readonly JsonSerializerOptions IndentedOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };
}

public static class PathUtils
{
    public static string GetDataDir()
    {
        var custom = Environment.GetEnvironmentVariable("FIREGATE_DATA_DIR");
        if (!string.IsNullOrWhiteSpace(custom))
            return Path.GetFullPath(custom);

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return Path.Combine(home, ".firegate");
    }

    public static string EnsureDataDir()
    {
        var dir = GetDataDir();
        if (!Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        return dir;
    }

    public static string CanonicalDisplayPath(string? inputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath))
            return "";

        var full = Path.GetFullPath(inputPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (OperatingSystem.IsWindows() && full.Length >= 2 && full[1] == ':')
        {
            full = char.ToUpperInvariant(full[0]) + full[1..];
            if (full.Length == 2) full += "\\";
        }
        return full;
    }

    public static string NormalizeKey(string? inputPath)
    {
        var disp = CanonicalDisplayPath(inputPath);
        return OperatingSystem.IsWindows() ? disp.ToLowerInvariant() : disp;
    }

    public static IReadOnlyList<string> WindowsDriveVariants(string inputPath)
    {
        var disp = CanonicalDisplayPath(inputPath);
        if (!OperatingSystem.IsWindows() || disp.Length < 2 || disp[1] != ':')
            return new[] { disp };

        var upper = char.ToUpperInvariant(disp[0]) + disp[1..];
        var lower = char.ToLowerInvariant(disp[0]) + disp[1..];
        return upper == lower ? new[] { upper } : new[] { upper, lower };
    }

    public static string GetFirebaseToolsConfigPath()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        if (string.IsNullOrWhiteSpace(xdg))
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            xdg = Path.Combine(home, ".config");
        }
        return Path.Combine(xdg, "configstore", "firebase-tools.json");
    }
}
