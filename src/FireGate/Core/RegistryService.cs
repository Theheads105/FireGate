using System.Text;
using System.Text.Json;
using FireGate.Models;

namespace FireGate.Core;

public static class RegistryService
{
    public static string GetRegistryPath() => Path.Combine(PathUtils.EnsureDataDir(), "registry.json");
    public static string GetAuditPath() => Path.Combine(PathUtils.EnsureDataDir(), "audit.jsonl");

    public static RegistryStore Load()
    {
        var path = GetRegistryPath();
        if (!File.Exists(path)) return new RegistryStore();
        var raw = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<RegistryStore>(raw, JsonDefaults.Options) ?? new RegistryStore();
    }

    public static void Save(RegistryStore store)
    {
        store.Version = 1;
        store.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");
        var path = GetRegistryPath();
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(store, JsonDefaults.IndentedOptions), Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    public static ProjectProfile? FindByDirectory(string directory, RegistryStore? store = null)
    {
        var data = store ?? Load();
        var key = PathUtils.NormalizeKey(directory);
        return data.Profiles.FirstOrDefault(p => PathUtils.NormalizeKey(p.Directory) == key);
    }

    public static ProjectProfile UpsertProfile(ProjectProfile incoming)
    {
        if (string.IsNullOrWhiteSpace(incoming.Directory))
            throw new InvalidOperationException("Directory is required.");

        var store = Load();
        var dispDir = PathUtils.CanonicalDisplayPath(incoming.Directory);
        var norm = PathUtils.NormalizeKey(dispDir);
        var idx = store.Profiles.FindIndex(p => PathUtils.NormalizeKey(p.Directory) == norm);

        incoming.Directory = dispDir;
        incoming.UpdatedAt = DateTimeOffset.UtcNow.ToString("O");

        if (incoming.AllowedTargets is null || incoming.AllowedTargets.Count == 0)
        {
            incoming.AllowedTargets = new List<string> { "functions", "firestore:rules" };
        }
        else
        {
            incoming.AllowedTargets = incoming.AllowedTargets
                .Select(t => t.Trim().ToLowerInvariant())
                .Where(t => !string.IsNullOrEmpty(t))
                .Distinct()
                .ToList();
        }

        if (idx >= 0)
        {
            incoming.Id = store.Profiles[idx].Id;
            incoming.CreatedAt = store.Profiles[idx].CreatedAt;
            store.Profiles[idx] = incoming;
        }
        else
        {
            incoming.Id = Guid.NewGuid().ToString("N")[..12];
            incoming.CreatedAt = incoming.UpdatedAt;
            store.Profiles.Add(incoming);
        }

        Save(store);
        return incoming;
    }

    public static bool RemoveByDirectory(string directory)
    {
        var store = Load();
        var norm = PathUtils.NormalizeKey(directory);
        var removed = store.Profiles.RemoveAll(p => PathUtils.NormalizeKey(p.Directory) == norm);
        if (removed > 0)
        {
            Save(store);
            return true;
        }
        return false;
    }

    public static void AppendAudit(AuditEntry entry)
    {
        try
        {
            var line = JsonSerializer.Serialize(entry, JsonDefaults.Options);
            File.AppendAllText(GetAuditPath(), line + "\n", Encoding.UTF8);
        }
        catch
        {
            // Never fail core flow on audit write error
        }
    }

    public static List<AuditEntry> ReadAudit(int limit = 40)
    {
        var path = GetAuditPath();
        if (!File.Exists(path)) return new List<AuditEntry>();
        var lines = File.ReadAllLines(path, Encoding.UTF8)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .Reverse()
            .Take(limit);

        var result = new List<AuditEntry>();
        foreach (var l in lines)
        {
            try
            {
                var parsed = JsonSerializer.Deserialize<AuditEntry>(l, JsonDefaults.Options);
                if (parsed is not null) result.Add(parsed);
            }
            catch { }
        }
        return result;
    }
}
