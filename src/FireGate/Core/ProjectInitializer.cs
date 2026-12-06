using System.Text;
using System.Text.Json.Nodes;
using FireGate.Models;

namespace FireGate.Core;

/// <summary>
/// Initializes a new or existing local folder as a FireGate-managed Firebase workspace
/// (invoked either by the human via "+ Nuovo Progetto" or by an AI agent via `fbm init` / `fbm_init_project`).
/// Places the folder in "pending_json" mode until the user drops the Firebase Service Account .json onto it.
/// </summary>
public static class ProjectInitializer
{
    public static ProjectProfile InitializeWorkspace(
        string directory,
        string? clientName = null,
        bool enableHosting = true,
        bool enableDatabaseRules = true,
        bool enableFunctions = false,
        string? publicDir = "public")
    {
        if (string.IsNullOrWhiteSpace(directory))
            throw new InvalidOperationException("Directory path is required.");

        var dispDir = PathUtils.CanonicalDisplayPath(directory);
        if (!Directory.Exists(dispDir))
        {
            Directory.CreateDirectory(dispDir);
        }

        var name = string.IsNullOrWhiteSpace(clientName) ? Path.GetFileName(dispDir) : clientName.Trim();

        // Create minimal firebase.json if none exists yet
        var firebaseJsonPath = Path.Combine(dispDir, "firebase.json");
        if (!File.Exists(firebaseJsonPath))
        {
            var root = new JsonObject();
            if (enableHosting)
            {
                var pubFolder = string.IsNullOrWhiteSpace(publicDir) ? "public" : publicDir.Trim();
                root["hosting"] = new JsonObject
                {
                    ["public"] = pubFolder,
                    ["ignore"] = new JsonArray("firebase.json", "**/.*", "**/node_modules/**")
                };
                var absPub = Path.Combine(dispDir, pubFolder);
                if (!Directory.Exists(absPub))
                {
                    Directory.CreateDirectory(absPub);
                    var indexPath = Path.Combine(absPub, "index.html");
                    if (!File.Exists(indexPath))
                    {
                        File.WriteAllText(indexPath, $"<!DOCTYPE html>\n<html><head><meta charset=\"utf-8\"><title>{name}</title></head><body><h1>{name}</h1></body></html>\n", Encoding.UTF8);
                    }
                }
            }

            if (enableDatabaseRules)
            {
                root["firestore"] = new JsonObject
                {
                    ["rules"] = "firestore.rules"
                };
                var rulesPath = Path.Combine(dispDir, "firestore.rules");
                if (!File.Exists(rulesPath))
                {
                    File.WriteAllText(rulesPath, "rules_version = '2';\nservice cloud.firestore {\n  match /databases/{database}/documents {\n    match /{document=**} {\n      allow read, write: if false;\n    }\n  }\n}\n", Encoding.UTF8);
                }
            }

            if (enableFunctions)
            {
                root["functions"] = new JsonObject
                {
                    ["source"] = "functions"
                };
                var fnDir = Path.Combine(dispDir, "functions");
                if (!Directory.Exists(fnDir)) Directory.CreateDirectory(fnDir);
            }

            if (root.Count > 0)
            {
                File.WriteAllText(firebaseJsonPath, root.ToJsonString(JsonDefaults.IndentedOptions) + "\n", Encoding.UTF8);
            }
        }

        // Ensure .gitignore protects Service Account JSON files inside this workspace
        var gitignorePath = Path.Combine(dispDir, ".gitignore");
        const string saIgnoreRule = "*firebase-adminsdk*.json\n*service-account*.json\n";
        if (!File.Exists(gitignorePath))
        {
            File.WriteAllText(gitignorePath, "node_modules/\n.firebase/\n" + saIgnoreRule, Encoding.UTF8);
        }
        else
        {
            var existingIgnore = File.ReadAllText(gitignorePath, Encoding.UTF8);
            if (!existingIgnore.Contains("firebase-adminsdk", StringComparison.OrdinalIgnoreCase))
            {
                File.AppendAllText(gitignorePath, "\n" + saIgnoreRule, Encoding.UTF8);
            }
        }

        var targets = BuildAllowedTargetsList(enableHosting, enableDatabaseRules, enableFunctions);
        var existing = RegistryService.FindByDirectory(dispDir);

        // If already authorized with a valid vault key, preserve authorization!
        if (existing is not null && existing.Mode == "authorized" && !string.IsNullOrWhiteSpace(existing.VaultKeyId))
        {
            existing.ClientName = name;
            existing.AllowedTargets = targets;
            return RegistryService.UpsertProfile(existing);
        }

        var local = FirebaseInspector.InspectDirectory(dispDir);
        var profile = new ProjectProfile
        {
            ClientName = name,
            Directory = dispDir,
            ProjectId = local.RcDefaultProject,
            Mode = "pending_json",
            AuthMode = "service_account",
            AllowedTargets = targets,
            HostingSites = local.HostingSites,
            Notes = "In attesa del file .json di Firebase"
        };

        var saved = RegistryService.UpsertProfile(profile);
        RegistryService.AppendAudit(new AuditEntry
        {
            Action = "PROJECT_INITIALIZED",
            Actor = "init",
            ClientName = saved.ClientName,
            Directory = saved.Directory,
            Targets = saved.AllowedTargets,
            Detail = "Ready for Service Account JSON drop in FireGate"
        });

        return saved;
    }

    /// <summary>
    /// One-step JSON binding: imports the Service Account JSON into the DPAPI Vault,
    /// extracts `project_id`, writes/updates `.firebaserc` automatically, and sets the profile to "authorized"!
    /// </summary>
    public static (ProjectProfile Profile, VaultKeyMetadata Key) BindServiceAccountJsonToDirectory(
        string directory,
        string rawServiceAccountJson,
        string? clientName = null,
        IReadOnlyList<string>? allowedTargets = null,
        bool requireNativeApproval = true)
    {
        var dispDir = PathUtils.CanonicalDisplayPath(directory);
        if (!Directory.Exists(dispDir))
            throw new InvalidOperationException($"La cartella '{dispDir}' non esiste.");

        var existing = RegistryService.FindByDirectory(dispDir);
        var resolvedName = !string.IsNullOrWhiteSpace(clientName)
            ? clientName.Trim()
            : existing?.ClientName is { Length: > 0 } en ? en : Path.GetFileName(dispDir);

        var keyMeta = Security.VaultService.ImportServiceAccountJson(rawServiceAccountJson, resolvedName);

        // Automatically align .firebaserc to the exact project_id inside the Service Account JSON!
        WriteFirebaserc(dispDir, keyMeta.ProjectId);

        var local = FirebaseInspector.InspectDirectory(dispDir);

        List<string> finalTargets;
        if (allowedTargets is not null && allowedTargets.Count > 0)
        {
            finalTargets = allowedTargets.ToList();
        }
        else if (existing?.AllowedTargets is { Count: > 0 })
        {
            finalTargets = existing.AllowedTargets;
        }
        else
        {
            // Smart default inferred from firebase.json in this folder!
            finalTargets = InferSmartTargetsFromLocal(local);
        }

        var profile = new ProjectProfile
        {
            ClientName = resolvedName,
            Directory = dispDir,
            ProjectId = keyMeta.ProjectId,
            Mode = "authorized",
            AuthMode = "service_account",
            VaultKeyId = keyMeta.KeyId,
            AllowedTargets = finalTargets,
            RequireNativeApproval = requireNativeApproval,
            HostingSites = local.HostingSites,
            Notes = ""
        };

        var saved = RegistryService.UpsertProfile(profile);
        RegistryService.AppendAudit(new AuditEntry
        {
            Action = "PROJECT_BOUND_WITH_JSON",
            Actor = "gui",
            ClientName = saved.ClientName,
            Directory = saved.Directory,
            Identity = keyMeta.ClientEmail,
            ProjectId = saved.ProjectId,
            Targets = saved.AllowedTargets,
            Detail = $"Encrypted via {keyMeta.EncryptionScheme}, .firebaserc aligned to {keyMeta.ProjectId}"
        });

        return (saved, keyMeta);
    }

    public static List<string> BuildAllowedTargetsList(bool hosting, bool dbRules, bool functions)
    {
        var list = new List<string>();
        if (hosting) list.Add("hosting");
        if (dbRules)
        {
            list.Add("firestore:rules");
            list.Add("firestore:indexes");
            list.Add("storage");
            list.Add("database");
        }
        if (functions) list.Add("functions");
        if (list.Count == 0) list.Add("firestore:rules");
        return list;
    }

    public static List<string> InferSmartTargetsFromLocal(LocalFirebaseInspection local)
    {
        var hasHosting = local.ConfiguredTargetTypes.Contains("hosting");
        var hasDb = local.ConfiguredTargetTypes.Contains("firestore") ||
                    local.ConfiguredTargetTypes.Contains("storage") ||
                    local.ConfiguredTargetTypes.Contains("database");
        var hasFn = local.ConfiguredTargetTypes.Contains("functions");

        if (!hasHosting && !hasDb && !hasFn)
            return BuildAllowedTargetsList(hosting: true, dbRules: true, functions: false);

        return BuildAllowedTargetsList(hasHosting, hasDb, hasFn);
    }

    public static void WriteFirebaserc(string targetDir, string projectId)
    {
        var rcPath = Path.Combine(PathUtils.CanonicalDisplayPath(targetDir), ".firebaserc");
        JsonObject rootObj;
        if (File.Exists(rcPath))
        {
            try
            {
                rootObj = JsonNode.Parse(File.ReadAllText(rcPath, Encoding.UTF8)) as JsonObject ?? new JsonObject();
            }
            catch
            {
                rootObj = new JsonObject();
            }
        }
        else
        {
            rootObj = new JsonObject();
        }

        if (rootObj["projects"] is not JsonObject projs)
        {
            projs = new JsonObject();
            rootObj["projects"] = projs;
        }
        projs["default"] = projectId;
        File.WriteAllText(rcPath, rootObj.ToJsonString(JsonDefaults.IndentedOptions) + "\n", Encoding.UTF8);
    }
}
