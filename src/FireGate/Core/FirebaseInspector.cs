using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FireGate.Core;

public sealed class LoggedOAuthAccount
{
    public string Email { get; set; } = "";
    public bool IsGlobalDefault { get; set; }
}

public sealed class LocalFirebaseInspection
{
    public string Directory { get; set; } = "";
    public bool Exists { get; set; }
    public bool HasFirebaserc { get; set; }
    public bool HasFirebaseJson { get; set; }
    public string? FirebasercError { get; set; }
    public string? FirebaseJsonError { get; set; }
    public string? RcDefaultProject { get; set; }
    public string? EffectiveProject { get; set; }
    public bool HasProjectSplitBrain { get; set; }
    public List<string> ActiveProjectMatches { get; set; } = new();
    public List<string> ParentTraps { get; set; } = new();
    public List<string> TargetsSummary { get; set; } = new();
    public List<string> ConfiguredTargetTypes { get; set; } = new();
    public List<string> HostingSites { get; set; } = new();
    public List<string> MissingArtifactPaths { get; set; } = new();
    public string? EffectiveOAuthEmail { get; set; }
    public string? GlobalDefaultOAuthEmail { get; set; }
    public List<LoggedOAuthAccount> LoggedOAuthAccounts { get; set; } = new();
}

public sealed class OrphanProjectTrap
{
    public string RawDirectory { get; set; } = "";
    public string ProjectId { get; set; } = "";
}

public static class FirebaseInspector
{
    public static (string? GlobalEmail, List<LoggedOAuthAccount> Accounts, Dictionary<string, string> ActiveAccounts, Dictionary<string, string> ActiveProjects) ReadFirebaseCliState()
    {
        var accounts = new List<LoggedOAuthAccount>();
        var activeAccounts = new Dictionary<string, string>(StringComparer.Ordinal);
        var activeProjects = new Dictionary<string, string>(StringComparer.Ordinal);
        string? globalEmail = null;

        var cfgPath = PathUtils.GetFirebaseToolsConfigPath();
        if (!File.Exists(cfgPath))
            return (null, accounts, activeAccounts, activeProjects);

        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(cfgPath, Encoding.UTF8));
            var root = doc.RootElement;

            if (root.TryGetProperty("user", out var u) && u.ValueKind == JsonValueKind.Object &&
                u.TryGetProperty("email", out var em) && em.ValueKind == JsonValueKind.String)
            {
                globalEmail = em.GetString();
                if (!string.IsNullOrWhiteSpace(globalEmail))
                {
                    accounts.Add(new LoggedOAuthAccount { Email = globalEmail, IsGlobalDefault = true });
                }
            }

            if (root.TryGetProperty("additionalAccounts", out var add) && add.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in add.EnumerateArray())
                {
                    if (entry.TryGetProperty("user", out var au) && au.ValueKind == JsonValueKind.Object &&
                        au.TryGetProperty("email", out var aem) && aem.ValueKind == JsonValueKind.String)
                    {
                        var addr = aem.GetString();
                        if (!string.IsNullOrWhiteSpace(addr) && !accounts.Any(a => string.Equals(a.Email, addr, StringComparison.OrdinalIgnoreCase)))
                        {
                            accounts.Add(new LoggedOAuthAccount { Email = addr, IsGlobalDefault = false });
                        }
                    }
                }
            }

            if (root.TryGetProperty("activeAccounts", out var aa) && aa.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in aa.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String)
                        activeAccounts[p.Name] = p.Value.GetString() ?? "";
                }
            }

            if (root.TryGetProperty("activeProjects", out var ap) && ap.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in ap.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String)
                        activeProjects[p.Name] = p.Value.GetString() ?? "";
                }
            }
        }
        catch
        {
            // Ignore malformed firebase-tools.json
        }

        return (globalEmail, accounts, activeAccounts, activeProjects);
    }

    public static List<OrphanProjectTrap> FindOrphanActiveProjects()
    {
        var (_, _, _, activeProjects) = ReadFirebaseCliState();
        var list = new List<OrphanProjectTrap>();
        foreach (var (rawDir, proj) in activeProjects)
        {
            var hasRc = File.Exists(Path.Combine(rawDir, ".firebaserc"));
            var hasJson = File.Exists(Path.Combine(rawDir, "firebase.json"));
            if (!hasRc && !hasJson)
            {
                list.Add(new OrphanProjectTrap { RawDirectory = rawDir, ProjectId = proj });
            }
        }
        return list;
    }

    public static int RemoveOrphanActiveProject(string rawOrTargetPath)
    {
        var cfgPath = PathUtils.GetFirebaseToolsConfigPath();
        if (!File.Exists(cfgPath)) return 0;

        var node = JsonNode.Parse(File.ReadAllText(cfgPath, Encoding.UTF8)) as JsonObject;
        if (node is null || node["activeProjects"] is not JsonObject apObj) return 0;

        var norm = PathUtils.NormalizeKey(rawOrTargetPath);
        var keysToRemove = apObj
            .Select(kv => kv.Key)
            .Where(k => k == rawOrTargetPath || PathUtils.NormalizeKey(k) == norm)
            .ToList();

        if (keysToRemove.Count == 0) return 0;

        File.Copy(cfgPath, cfgPath + ".firegate.bak", overwrite: true);
        foreach (var k in keysToRemove) apObj.Remove(k);

        var tmp = cfgPath + ".tmp";
        File.WriteAllText(tmp, node.ToJsonString(JsonDefaults.IndentedOptions), Encoding.UTF8);
        File.Move(tmp, cfgPath, overwrite: true);
        return keysToRemove.Count;
    }

    public static LocalFirebaseInspection InspectDirectory(string targetDir)
    {
        var dispDir = PathUtils.CanonicalDisplayPath(targetDir);
        var normDir = PathUtils.NormalizeKey(dispDir);
        var (globalEmail, accounts, activeAccounts, activeProjects) = ReadFirebaseCliState();

        var result = new LocalFirebaseInspection
        {
            Directory = dispDir,
            Exists = Directory.Exists(dispDir),
            GlobalDefaultOAuthEmail = globalEmail,
            LoggedOAuthAccounts = accounts
        };

        // Effective OAuth email in firebase-tools
        string? dirOverrideEmail = null;
        if (activeAccounts.TryGetValue(targetDir, out var exactRaw))
            dirOverrideEmail = exactRaw;
        else if (activeAccounts.TryGetValue(dispDir, out var exactDisp))
            dirOverrideEmail = exactDisp;

        result.EffectiveOAuthEmail = !string.IsNullOrWhiteSpace(dirOverrideEmail) ? dirOverrideEmail : globalEmail;

        // .firebaserc
        var rcPath = Path.Combine(dispDir, ".firebaserc");
        if (File.Exists(rcPath))
        {
            result.HasFirebaserc = true;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(rcPath, Encoding.UTF8));
                if (doc.RootElement.TryGetProperty("projects", out var projs) && projs.ValueKind == JsonValueKind.Object &&
                    projs.TryGetProperty("default", out var defProj) && defProj.ValueKind == JsonValueKind.String)
                {
                    result.RcDefaultProject = defProj.GetString();
                }
            }
            catch (Exception ex)
            {
                result.FirebasercError = ex.Message;
            }
        }

        // Check activeProjects matches (case-insensitive on Windows)
        foreach (var (k, proj) in activeProjects)
        {
            if (PathUtils.NormalizeKey(k) == normDir)
            {
                result.ActiveProjectMatches.Add($"{proj} ({k})");
                result.EffectiveProject ??= proj;
            }
        }
        result.EffectiveProject ??= result.RcDefaultProject;

        if (!string.IsNullOrWhiteSpace(result.RcDefaultProject) &&
            result.ActiveProjectMatches.Any(m => !m.StartsWith(result.RcDefaultProject + " ", StringComparison.Ordinal)))
        {
            result.HasProjectSplitBrain = true;
        }

        // Parent directory traps
        var parent = Directory.GetParent(dispDir);
        while (parent is not null)
        {
            var pFull = parent.FullName;
            var pNorm = PathUtils.NormalizeKey(pFull);
            if (File.Exists(Path.Combine(pFull, ".firebaserc")) || File.Exists(Path.Combine(pFull, "firebase.json")))
            {
                result.ParentTraps.Add($"Parent config file found in {pFull}");
            }
            foreach (var (k, proj) in activeProjects)
            {
                if (PathUtils.NormalizeKey(k) == pNorm)
                {
                    result.ParentTraps.Add($"Orphan activeProjects mapping '{proj}' on parent folder {k}");
                }
            }
            parent = parent.Parent;
        }

        // firebase.json
        var jsonPath = Path.Combine(dispDir, "firebase.json");
        if (File.Exists(jsonPath))
        {
            result.HasFirebaseJson = true;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath, Encoding.UTF8));
                ExtractTargets(dispDir, doc.RootElement, result);
            }
            catch (Exception ex)
            {
                result.FirebaseJsonError = ex.Message;
            }
        }

        return result;
    }

    private static void ExtractTargets(string baseDir, JsonElement root, LocalFirebaseInspection res)
    {
        if (root.ValueKind != JsonValueKind.Object) return;

        // Hosting (object or array)
        if (root.TryGetProperty("hosting", out var hosting))
        {
            res.ConfiguredTargetTypes.Add("hosting");
            var items = hosting.ValueKind == JsonValueKind.Array
                ? hosting.EnumerateArray().ToList()
                : new List<JsonElement> { hosting };

            foreach (var h in items)
            {
                if (h.ValueKind != JsonValueKind.Object) continue;
                var site = h.TryGetProperty("site", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString()! : "default";
                var pub = h.TryGetProperty("public", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString()! : "public";
                if (site != "default") res.HostingSites.Add(site);

                var absPub = Path.GetFullPath(Path.Combine(baseDir, pub));
                var exists = Directory.Exists(absPub);
                if (!exists) res.MissingArtifactPaths.Add($"hosting ({pub})");
                res.TargetsSummary.Add($"hosting:{site} <- ./{pub} ({(exists ? "OK" : "MISSING")})");
            }
        }

        // Functions
        if (root.TryGetProperty("functions", out var fns))
        {
            res.ConfiguredTargetTypes.Add("functions");
            var items = fns.ValueKind == JsonValueKind.Array
                ? fns.EnumerateArray().ToList()
                : new List<JsonElement> { fns };

            foreach (var f in items)
            {
                var src = f.ValueKind == JsonValueKind.String
                    ? f.GetString() ?? "functions"
                    : (f.ValueKind == JsonValueKind.Object && f.TryGetProperty("source", out var sp) && sp.ValueKind == JsonValueKind.String ? sp.GetString()! : "functions");
                var absSrc = Path.GetFullPath(Path.Combine(baseDir, src));
                var exists = Directory.Exists(absSrc);
                if (!exists) res.MissingArtifactPaths.Add($"functions ({src})");
                res.TargetsSummary.Add($"functions <- ./{src} ({(exists ? "OK" : "MISSING")})");
            }
        }

        // Firestore
        if (root.TryGetProperty("firestore", out var fsEl))
        {
            res.ConfiguredTargetTypes.Add("firestore");
            var items = fsEl.ValueKind == JsonValueKind.Array
                ? fsEl.EnumerateArray().ToList()
                : new List<JsonElement> { fsEl };

            foreach (var item in items)
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (item.TryGetProperty("rules", out var r) && r.ValueKind == JsonValueKind.String)
                {
                    var rulesRel = r.GetString()!;
                    var exists = File.Exists(Path.Combine(baseDir, rulesRel));
                    if (!exists) res.MissingArtifactPaths.Add($"firestore:rules ({rulesRel})");
                    res.TargetsSummary.Add($"firestore:rules <- ./{rulesRel} ({(exists ? "OK" : "MISSING")})");
                }
                if (item.TryGetProperty("indexes", out var ix) && ix.ValueKind == JsonValueKind.String)
                {
                    res.TargetsSummary.Add($"firestore:indexes <- ./{ix.GetString()}");
                }
            }
        }

        // Storage
        if (root.TryGetProperty("storage", out _))
        {
            res.ConfiguredTargetTypes.Add("storage");
            res.TargetsSummary.Add("storage");
        }

        // Realtime Database
        if (root.TryGetProperty("database", out _))
        {
            res.ConfiguredTargetTypes.Add("database");
            res.TargetsSummary.Add("database");
        }
    }
}
