using FireGate.Models;

namespace FireGate.Core;

public sealed class ScannedProjectItem
{
    public string Directory { get; set; } = "";
    public List<string> Sources { get; set; } = new();
    public VerificationReport Report { get; set; } = new();
}

public sealed class WorkspaceScanResult
{
    public string ScannedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public List<string> Roots { get; set; } = new();
    public string? GlobalDefaultOAuthEmail { get; set; }
    public List<LoggedOAuthAccount> LoggedOAuthAccounts { get; set; } = new();
    public List<OrphanProjectTrap> OrphanTraps { get; set; } = new();
    public List<ScannedProjectItem> Projects { get; set; } = new();
}

public static class ProjectScanner
{
    private static readonly HashSet<string> IgnoredDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", ".next", ".nuxt", "dist", "build", "bin", "obj",
        ".firebase", ".angular", ".svelte-kit", ".venv", "venv", "AppData", ".vs"
    };

    public static WorkspaceScanResult Scan(IEnumerable<string>? roots = null, int maxDepth = 4)
    {
        var scanRoots = (roots ?? DefaultRoots())
            .Where(r => !string.IsNullOrWhiteSpace(r) && Directory.Exists(r))
            .Select(PathUtils.CanonicalDisplayPath)
            .Distinct()
            .ToList();

        var map = new Dictionary<string, (string Disp, HashSet<string> Sources)>(StringComparer.Ordinal);

        void AddCandidate(string dir, string source)
        {
            var disp = PathUtils.CanonicalDisplayPath(dir);
            var key = PathUtils.NormalizeKey(disp);
            if (string.IsNullOrEmpty(key)) return;
            if (!map.TryGetValue(key, out var entry))
            {
                map[key] = (disp, new HashSet<string> { source });
            }
            else
            {
                entry.Sources.Add(source);
            }
        }

        void Walk(string dir, int depth)
        {
            if (depth > maxDepth) return;
            try
            {
                if (File.Exists(Path.Combine(dir, ".firebaserc")) || File.Exists(Path.Combine(dir, "firebase.json")))
                {
                    AddCandidate(dir, "filesystem");
                }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (string.IsNullOrEmpty(name) || name.StartsWith('.') || IgnoredDirs.Contains(name))
                        continue;
                    Walk(sub, depth + 1);
                }
            }
            catch
            {
                // Skip inaccessible folders
            }
        }

        foreach (var r in scanRoots) Walk(r, 0);

        var store = RegistryService.Load();
        foreach (var p in store.Profiles)
            AddCandidate(p.Directory, "registry");

        var (globalEmail, oauthAccounts, _, activeProjects) = FirebaseInspector.ReadFirebaseCliState();
        foreach (var (rawDir, _) in activeProjects)
        {
            if (File.Exists(Path.Combine(rawDir, ".firebaserc")) || File.Exists(Path.Combine(rawDir, "firebase.json")))
                AddCandidate(rawDir, "firebase-tools");
        }

        var items = map.Values
            .OrderBy(v => v.Disp, StringComparer.OrdinalIgnoreCase)
            .Select(v => new ScannedProjectItem
            {
                Directory = v.Disp,
                Sources = v.Sources.ToList(),
                Report = GateVerifier.Verify(v.Disp)
            })
            .ToList();

        return new WorkspaceScanResult
        {
            Roots = scanRoots,
            GlobalDefaultOAuthEmail = globalEmail,
            LoggedOAuthAccounts = oauthAccounts,
            OrphanTraps = FirebaseInspector.FindOrphanActiveProjects(),
            Projects = items
        };
    }

    public static List<string> DefaultRoots()
    {
        var roots = new List<string>();
        if (OperatingSystem.IsWindows() && Directory.Exists(@"C:\Roby"))
            roots.Add(@"C:\Roby");

        var cwd = Directory.GetCurrentDirectory();
        if (!roots.Any(r => cwd.StartsWith(r, StringComparison.OrdinalIgnoreCase)))
            roots.Add(cwd);

        return roots;
    }
}
