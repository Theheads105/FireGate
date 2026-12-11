using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Mcp;

/// <summary>
/// Built-in Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio.
/// Includes full MCP tool annotations, outputSchema, structuredContent, and TDQS v1.2 disambiguated tool contracts.
/// </summary>
public static class McpStdioServer
{
    private const string SupportedProtocolVersion = "2025-06-18";

    private static readonly JsonSerializerOptions StructuredJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static int Run()
    {
        Console.InputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        string? line;
        while ((line = Console.In.ReadLine()) is not null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            try
            {
                var msg = JsonNode.Parse(line) as JsonObject;
                if (msg is null) continue;

                var method = msg["method"]?.GetValue<string>() ?? "";
                var hasId = msg.ContainsKey("id") && msg["id"] is not null;
                var idNode = hasId ? msg["id"]!.DeepClone() : null;
                var @params = msg["params"] as JsonObject;

                if (!hasId) continue;

                var response = HandleRequest(method, @params, idNode!);
                WriteJsonLine(response);
            }
            catch (Exception ex)
            {
                var errObj = new JsonObject
                {
                    ["jsonrpc"] = "2.0",
                    ["id"] = null,
                    ["error"] = new JsonObject
                    {
                        ["code"] = -32700,
                        ["message"] = $"Parse error: {ex.Message}"
                    }
                };
                WriteJsonLine(errObj);
            }
        }

        return 0;
    }

    private static JsonObject HandleRequest(string method, JsonObject? @params, JsonNode idNode)
    {
        try
        {
            return method switch
            {
                "initialize" => OkResponse(idNode, new JsonObject
                {
                    ["protocolVersion"] = @params?["protocolVersion"]?.GetValue<string>() ?? SupportedProtocolVersion,
                    ["capabilities"] = new JsonObject
                    {
                        ["tools"] = new JsonObject { ["listChanged"] = false }
                    },
                    ["serverInfo"] = new JsonObject
                    {
                        ["name"] = "firegate-mcp",
                        ["version"] = "2.1.0"
                    }
                }),

                "ping" => OkResponse(idNode, new JsonObject()),
                "tools/list" => OkResponse(idNode, BuildToolsList()),
                "resources/list" => OkResponse(idNode, new JsonObject { ["resources"] = new JsonArray() }),
                "resources/templates/list" => OkResponse(idNode, new JsonObject { ["resourceTemplates"] = new JsonArray() }),
                "prompts/list" => OkResponse(idNode, new JsonObject { ["prompts"] = new JsonArray() }),
                "tools/call" => HandleToolCall(idNode, @params),

                _ => ErrorResponse(idNode, -32601, $"Method not found: {method}")
            };
        }
        catch (Exception ex)
        {
            return ErrorResponse(idNode, -32603, ex.Message);
        }
    }

    private static JsonObject BuildToolsList()
    {
        var tools = new JsonArray
        {
            // 1. fbm_get_active_project
            BuildToolSchema(
                name: "fbm_get_active_project",
                title: "Get Active Firebase Project State",
                description:
                    "Reads the current Firebase project binding, credential metadata, allowedTargets policy, and quarantine status for a single local project directory. " +
                    "Use this tool when answering status questions about one known project folder; to enumerate all registered profiles across the machine use `fbm_list_profiles`, to discover unregistered Firebase folders in a directory tree use `fbm_scan_workspace`, or to validate a specific `--only` deploy target against policy use `fbm_verify_context`. " +
                    "Performs local filesystem and encrypted-vault metadata reads only (redacting private keys) and succeeds with `status: SUSPENDED` rather than throwing when the folder is unregistered or misconfigured.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path to the Firebase project root containing `firebase.json` or `.firebaserc`. When omitted, defaults to the MCP server's current working directory."
                    }
                },
                required: Array.Empty<string>(),
                annotations: Annotations(readOnly: true, destructive: false, idempotent: true, openWorld: false),
                outputSchema: VerificationReportOutputSchema()),

            // 2. fbm_verify_context
            BuildToolSchema(
                name: "fbm_verify_context",
                title: "Verify Pre-Deployment Policy & 3-Way Match",
                description:
                    "Validates that a local directory's bound credential, `.firebaserc` project ID, build artifacts, and requested deploy target(s) satisfy FireGate's safety policy without executing a deployment or opening an OS approval prompt. " +
                    "Use this tool to test whether specific target(s) such as `hosting` or `functions` are permitted before calling `fbm_safe_deploy`; for passive status inspection without target-policy enforcement use `fbm_get_active_project` instead. " +
                    "Returns `isError: true` with machine-readable anomaly codes (`UNREGISTERED_ENVIRONMENT`, `PENDING_SERVICE_ACCOUNT_JSON`, `TARGET_FORBIDDEN_BY_POLICY`, `DIRECTORY_QUARANTINED`, `MISSING_BUILD_ARTIFACT`) whenever any check fails.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path to the Firebase project root to validate. Defaults to the server's current working directory when omitted."
                    },
                    ["target"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Comma-separated Firebase `--only` deploy selector(s) to check against `allowedTargets`, such as `functions`, `firestore:rules`, `hosting`, or `hosting:site-id`. When provided, target-policy rules are strictly enforced."
                    }
                },
                required: Array.Empty<string>(),
                annotations: Annotations(readOnly: true, destructive: false, idempotent: true, openWorld: false),
                outputSchema: VerificationReportOutputSchema()),

            // 3. fbm_list_profiles
            BuildToolSchema(
                name: "fbm_list_profiles",
                title: "List Registered FireGate Project Profiles",
                description:
                    "Returns all project profiles stored in FireGate's local registry (`authorized`, `pending_json`, and `quarantined`), including each folder's bound project ID and `allowedTargets` whitelist while redacting all secret credential material. " +
                    "Use this tool to review configured project policies across the workstation; to inspect live `.firebaserc` and build-artifact status for one folder use `fbm_get_active_project`, or to find untracked Firebase folders on disk use `fbm_scan_workspace`. " +
                    "Returns an empty `profiles` array when no projects have been registered yet.",
                properties: new JsonObject(),
                required: Array.Empty<string>(),
                annotations: Annotations(readOnly: true, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["count"] = new JsonObject { ["type"] = "integer", ["description"] = "Total number of registered project profiles." },
                        ["globalRequireApproval"] = new JsonObject { ["type"] = "boolean", ["description"] = "Whether native OS confirmation popups are enforced globally." },
                        ["profiles"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["description"] = "Registered project profile records (credential secrets omitted).",
                            ["items"] = new JsonObject { ["type"] = "object" }
                        }
                    },
                    ["required"] = new JsonArray("count", "globalRequireApproval", "profiles")
                }),

            // 4. fbm_scan_workspace
            BuildToolSchema(
                name: "fbm_scan_workspace",
                title: "Scan Workspace Tree for Firebase Projects & Traps",
                description:
                    "Recursively scans a directory tree (up to 4 levels deep, skipping `node_modules`, `.git`, and build output folders) to discover Firebase projects, `.firebaserc` split-brain mismatches, `_OLD` backup copies, and orphan parent-folder `activeProjects` traps. " +
                    "Use this tool for broad multi-folder discovery when you do not know every Firebase directory path; use `fbm_list_profiles` to query already-registered profiles without scanning disk, or `fbm_get_active_project` when the exact project folder path is already known. " +
                    "Read-only filesystem walk; when `root` is omitted, scans default workspace roots (`C:\\Roby` on Windows if present, plus the current working directory).",
                properties: new JsonObject
                {
                    ["root"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute path of the parent workspace directory to scan recursively (max depth 4). Omit to scan the default workspace roots."
                    }
                },
                required: Array.Empty<string>(),
                annotations: Annotations(readOnly: true, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["scannedAt"] = new JsonObject { ["type"] = "string", ["description"] = "ISO-8601 UTC timestamp of the scan." },
                        ["projectCount"] = new JsonObject { ["type"] = "integer", ["description"] = "Number of Firebase directories discovered." },
                        ["orphanTrapCount"] = new JsonObject { ["type"] = "integer", ["description"] = "Number of orphan activeProjects entries lacking local config files." },
                        ["projects"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } },
                        ["orphanTraps"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } }
                    },
                    ["required"] = new JsonArray("scannedAt", "projectCount", "orphanTrapCount", "projects", "orphanTraps")
                }),

            // 5. fbm_init_project
            BuildToolSchema(
                name: "fbm_init_project",
                title: "Initialize FireGate-Managed Firebase Workspace",
                description:
                    "Initializes a new or existing local directory as a FireGate-managed Firebase project, scaffolding missing `firebase.json`, `firestore.rules`, and `.gitignore` secret-exclusion entries without overwriting existing files, and registering the folder in `pending_json` state. " +
                    "Use this tool when starting a new Firebase application or onboarding an unregistered folder so it appears in the user's FireGate Desktop window ready for Service Account `.json` drag-and-drop; to change permissions on an already-authorized folder use `fbm_set_target_policy` instead. " +
                    "Idempotent on already-authorized folders (preserves existing vault key bindings); deployments remain blocked with `PENDING_SERVICE_ACCOUNT_JSON` until the user binds a Service Account `.json` in FireGate.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path for the Firebase project workspace. Created automatically if it does not yet exist."
                    },
                    ["clientName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Human-readable client or application label displayed in the FireGate Desktop UI and approval popups. Defaults to the folder name when omitted."
                    },
                    ["enableHosting"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Include `hosting` in `allowedTargets` and scaffold a minimal `public/index.html` if `firebase.json` does not exist (defaults to `true`)."
                    },
                    ["enableDatabaseRules"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Include Firestore/Storage/Realtime Database rules (`firestore:rules`, `firestore:indexes`, `storage`, `database`) in `allowedTargets` and scaffold a locked-down `firestore.rules` if absent (defaults to `true`)."
                    },
                    ["enableFunctions"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Include `functions` in `allowedTargets` and scaffold the `functions/` directory when creating a fresh `firebase.json` (defaults to `false`)."
                    },
                    ["publicDir"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Relative path inside `directory` served by Firebase Hosting, such as `public`, `dist`, or `build` (defaults to `public`; ignored if `firebase.json` already exists)."
                    }
                },
                required: new[] { "directory" },
                annotations: Annotations(readOnly: false, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["initialized"] = new JsonObject { ["type"] = "boolean" },
                        ["mode"] = new JsonObject { ["type"] = "string", ["description"] = "Resulting profile mode (`pending_json` or `authorized`)." },
                        ["directory"] = new JsonObject { ["type"] = "string" },
                        ["allowedTargets"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                        ["nextStep"] = new JsonObject { ["type"] = "string" }
                    },
                    ["required"] = new JsonArray("initialized", "mode", "directory", "allowedTargets", "nextStep")
                }),

            // 6. fbm_set_target_policy
            BuildToolSchema(
                name: "fbm_set_target_policy",
                title: "Update Project Allowed Deploy Targets Policy",
                description:
                    "Updates the `allowedTargets` deployment whitelist (for example `[\"functions\", \"firestore:rules\"]`) on an existing registered project profile, pausing for out-of-band human approval via a native OS confirmation dialog whenever permissions are added or widened. " +
                    "Use this tool when the user asks to enable or restrict specific Firebase targets on an existing profile; to lock down an entire obsolete backup folder permanently use `fbm_set_quarantine`, or to onboard a brand-new folder use `fbm_init_project`. " +
                    "Returns `isError: true` without modifying the registry if the folder is unregistered, quarantined, or if the user declines the native OS confirmation dialog.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path of the registered Firebase project folder whose target policy should be updated."
                    },
                    ["allowedTargets"] = new JsonObject
                    {
                        ["type"] = "array",
                        ["description"] = "Non-empty list of permitted Firebase deploy selectors (e.g. `hosting`, `hosting:site-id`, `functions`, `firestore:rules`, `firestore:indexes`, `storage`, `database`). Avoid `*` unless unrestricted deploys are explicitly requested.",
                        ["items"] = new JsonObject { ["type"] = "string" }
                    }
                },
                required: new[] { "directory", "allowedTargets" },
                annotations: Annotations(readOnly: false, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["updated"] = new JsonObject { ["type"] = "boolean" },
                        ["directory"] = new JsonObject { ["type"] = "string" },
                        ["allowedTargets"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
                        ["message"] = new JsonObject { ["type"] = "string" }
                    },
                    ["required"] = new JsonArray("updated", "directory", "allowedTargets", "message")
                }),

            // 7. fbm_set_quarantine
            BuildToolSchema(
                name: "fbm_set_quarantine",
                title: "Quarantine or Release a Project Directory",
                description:
                    "Places an archived or duplicate Firebase directory (such as an `_OLD` backup copy) into permanent `quarantined` lockdown (`quarantined: true`), or releases a quarantined directory back to `pending_json` state (`quarantined: false`) after out-of-band human confirmation via a native OS dialog. " +
                    "Use this tool to block or unblock deployments for an entire folder; to restrict individual services like `hosting` while keeping `functions` deployable on an active folder use `fbm_set_target_policy`, or to delete a profile entry completely use `fbm_remove_profile`. " +
                    "Enabling quarantine succeeds immediately and records an audit event; releasing quarantine blocks until the human clicks Approve on the native OS dialog and returns `isError: true` if declined.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path of the local directory to quarantine or release."
                    },
                    ["quarantined"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Set `true` to permanently block all deployments from this directory, or `false` to request human OS approval to lift an existing quarantine."
                    },
                    ["reason"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Audit note explaining why the folder is being quarantined or released (for example, `'Archived v1 backup copy'`)."
                    }
                },
                required: new[] { "directory", "quarantined" },
                annotations: Annotations(readOnly: false, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["ok"] = new JsonObject { ["type"] = "boolean" },
                        ["directory"] = new JsonObject { ["type"] = "string" },
                        ["mode"] = new JsonObject { ["type"] = "string" },
                        ["message"] = new JsonObject { ["type"] = "string" }
                    },
                    ["required"] = new JsonArray("ok", "directory", "mode", "message")
                }),

            // 8. fbm_remove_profile
            BuildToolSchema(
                name: "fbm_remove_profile",
                title: "Remove Project Profile from FireGate Registry",
                description:
                    "Removes a directory's profile registration from FireGate's local `registry.json` after out-of-band human confirmation on a native OS dialog, without deleting any project source files on disk or encrypted keys in `vault.json`. " +
                    "Use this tool only when decommissioning or unlinking a moved directory; to keep a backup folder visible while preventing accidental deployments use `fbm_set_quarantine` with `quarantined: true` instead. " +
                    "Returns `isError: true` if the human declines the native OS confirmation dialog.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path of the registered directory profile to unlink from FireGate."
                    }
                },
                required: new[] { "directory" },
                annotations: Annotations(readOnly: false, destructive: true, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["removed"] = new JsonObject { ["type"] = "boolean" },
                        ["directory"] = new JsonObject { ["type"] = "string" },
                        ["message"] = new JsonObject { ["type"] = "string" }
                    },
                    ["required"] = new JsonArray("removed", "directory", "message")
                }),

            // 9. fbm_safe_deploy
            BuildToolSchema(
                name: "fbm_safe_deploy",
                title: "Execute Guarded Firebase Deployment",
                description:
                    "Executes a scoped `firebase deploy --project <id> --only <target>` run inside an isolated `XDG_CONFIG_HOME` environment using a short-lived DPAPI/AES-256-GCM vault credential lease, after passing 4-point pre-flight verification and receiving an explicit human click on a top-most native OS approval dialog. " +
                    "Use this tool to publish permitted Firebase targets (or pass `dryRun: true` to preview the exact CLI command without prompting or deploying); for read-only pre-flight checks without deployment side effects use `fbm_verify_context` instead. " +
                    "Cryptographically zeroes and deletes the ephemeral credential file immediately upon process exit, records the outcome in `audit.jsonl`, and returns `isError: true` if policy checks fail, the human rejects the OS popup (exit code 3, do not auto-retry), or Firebase CLI exits non-zero.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute filesystem path to the authorized Firebase project root. Defaults to the server's current working directory when omitted."
                    },
                    ["target"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Explicit comma-separated Firebase `--only` selector(s) to deploy, such as `functions`, `firestore:rules`, or `hosting:site-id`. Wildcard deploys without a specific target are rejected unless `*` is explicitly enabled on the profile."
                    },
                    ["dryRun"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "When `true`, runs all 4 verification gates and returns the exact `commandPreview` without opening the OS confirmation dialog or contacting Firebase servers (defaults to `false`)."
                    }
                },
                required: new[] { "target" },
                annotations: Annotations(readOnly: false, destructive: true, idempotent: false, openWorld: true),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["ok"] = new JsonObject { ["type"] = "boolean" },
                        ["blocked"] = new JsonObject { ["type"] = "boolean" },
                        ["dryRun"] = new JsonObject { ["type"] = "boolean" },
                        ["exitCode"] = new JsonObject { ["type"] = "integer", ["description"] = "0 on success, 2 on policy/verification block, 3 when rejected by human on native OS popup, or Firebase CLI exit code." },
                        ["commandPreview"] = new JsonObject { ["type"] = "string" },
                        ["status"] = new JsonObject { ["type"] = "string" }
                    },
                    ["required"] = new JsonArray("ok", "blocked", "dryRun", "exitCode", "status")
                }),

            // 10. fbm_read_audit_log
            BuildToolSchema(
                name: "fbm_read_audit_log",
                title: "Read Forensic Deployment & Block Audit Log",
                description:
                    "Reads recent timestamped entries from FireGate's local `audit.jsonl` forensic log, including succeeded deployments, policy-blocked attempts, human popup rejections, and profile changes (with secret keys redacted). " +
                    "Use this tool for post-deploy verification, incident triage, or checking why a prior operation was blocked; to inspect current live configuration of a folder use `fbm_get_active_project` instead. " +
                    "Read-only operation returning entries in reverse chronological order (newest first), optionally filtered to a single project directory.",
                properties: new JsonObject
                {
                    ["limit"] = new JsonObject
                    {
                        ["type"] = "integer",
                        ["description"] = "Maximum number of most-recent audit entries to return (1 to 200, defaults to 25)."
                    },
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Optional absolute directory path to filter audit events to a single project folder. Omit to return events across all projects."
                    }
                },
                required: Array.Empty<string>(),
                annotations: Annotations(readOnly: true, destructive: false, idempotent: true, openWorld: false),
                outputSchema: new JsonObject
                {
                    ["type"] = "object",
                    ["properties"] = new JsonObject
                    {
                        ["count"] = new JsonObject { ["type"] = "integer" },
                        ["entries"] = new JsonObject
                        {
                            ["type"] = "array",
                            ["items"] = new JsonObject { ["type"] = "object" }
                        }
                    },
                    ["required"] = new JsonArray("count", "entries")
                })
        };

        return new JsonObject { ["tools"] = tools };
    }

    private static JsonObject HandleToolCall(JsonNode idNode, JsonObject? @params)
    {
        var toolName = @params?["name"]?.GetValue<string>() ?? "";
        var args = @params?["arguments"] as JsonObject ?? new JsonObject();
        var dir = args["directory"]?.GetValue<string>() ?? Directory.GetCurrentDirectory();

        switch (toolName)
        {
            case "fbm_get_active_project":
            {
                var report = GateVerifier.Verify(dir);
                var node = JsonSerializer.SerializeToNode(report, StructuredJsonOptions)!;
                var json = JsonSerializer.Serialize(report, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, json, node, isError: false);
            }

            case "fbm_verify_context":
            {
                var targetStr = args["target"]?.GetValue<string>();
                var targets = string.IsNullOrWhiteSpace(targetStr) ? null : new[] { targetStr };
                var report = GateVerifier.Verify(dir, targets, enforceTargetPolicy: targets is not null);
                var node = JsonSerializer.SerializeToNode(report, StructuredJsonOptions)!;
                var text = GateVerifier.FormatHumanReport(report) + "\n\n" + JsonSerializer.Serialize(report, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, text, node, isError: !report.Passed);
            }

            case "fbm_list_profiles":
            {
                var store = RegistryService.Load();
                var structured = new JsonObject
                {
                    ["count"] = store.Profiles.Count,
                    ["globalRequireApproval"] = store.GlobalRequireApproval,
                    ["profiles"] = JsonSerializer.SerializeToNode(store.Profiles, JsonDefaults.Options)
                };
                return ToolResult(idNode, structured.ToJsonString(JsonDefaults.IndentedOptions), structured, isError: false);
            }

            case "fbm_scan_workspace":
            {
                var root = args["root"]?.GetValue<string>();
                var roots = string.IsNullOrWhiteSpace(root) ? null : new[] { root };
                var scan = ProjectScanner.Scan(roots);
                var structured = new JsonObject
                {
                    ["scannedAt"] = scan.ScannedAt,
                    ["projectCount"] = scan.Projects.Count,
                    ["orphanTrapCount"] = scan.OrphanTraps.Count,
                    ["projects"] = JsonSerializer.SerializeToNode(scan.Projects, JsonDefaults.Options),
                    ["orphanTraps"] = JsonSerializer.SerializeToNode(scan.OrphanTraps, JsonDefaults.Options)
                };
                return ToolResult(idNode, structured.ToJsonString(JsonDefaults.IndentedOptions), structured, isError: false);
            }

            case "fbm_init_project":
            {
                var name = args["clientName"]?.GetValue<string>();
                var hosting = args["enableHosting"]?.GetValue<bool>() ?? true;
                var dbRules = args["enableDatabaseRules"]?.GetValue<bool>() ?? true;
                var functions = args["enableFunctions"]?.GetValue<bool>() ?? false;
                var pubDir = args["publicDir"]?.GetValue<string>() ?? "public";

                var prof = ProjectInitializer.InitializeWorkspace(dir, name, hosting, dbRules, functions, pubDir);
                var nextStep = prof.Mode == "authorized"
                    ? "Folder is already authorized with a Vault key; allowedTargets updated."
                    : "Open FireGate Desktop and drag-and-drop the Firebase Service Account .json file onto this project row.";

                var structured = new JsonObject
                {
                    ["initialized"] = true,
                    ["mode"] = prof.Mode,
                    ["directory"] = prof.Directory,
                    ["allowedTargets"] = JsonSerializer.SerializeToNode(prof.AllowedTargets, JsonDefaults.Options),
                    ["nextStep"] = nextStep
                };
                return ToolResult(idNode, structured.ToJsonString(JsonDefaults.IndentedOptions), structured, isError: false);
            }

            case "fbm_set_target_policy":
            {
                var dispDir = PathUtils.CanonicalDisplayPath(dir);
                var existing = RegistryService.FindByDirectory(dispDir);
                if (existing is null)
                {
                    var errStruct = new JsonObject
                    {
                        ["updated"] = false,
                        ["directory"] = dispDir,
                        ["allowedTargets"] = new JsonArray(),
                        ["message"] = "Directory is not registered in FireGate. Call fbm_init_project first."
                    };
                    return ToolResult(idNode, errStruct.ToJsonString(JsonDefaults.IndentedOptions), errStruct, isError: true);
                }

                if (existing.Mode == "quarantined")
                {
                    var errStruct = new JsonObject
                    {
                        ["updated"] = false,
                        ["directory"] = dispDir,
                        ["allowedTargets"] = JsonSerializer.SerializeToNode(existing.AllowedTargets, JsonDefaults.Options),
                        ["message"] = "Directory is quarantined. Release quarantine via fbm_set_quarantine first."
                    };
                    return ToolResult(idNode, errStruct.ToJsonString(JsonDefaults.IndentedOptions), errStruct, isError: true);
                }

                var rawTargets = new List<string>();
                if (args["allowedTargets"] is JsonArray arr)
                {
                    foreach (var item in arr)
                    {
                        var val = item?.GetValue<string>();
                        if (!string.IsNullOrWhiteSpace(val)) rawTargets.Add(val);
                    }
                }
                var parsed = GateVerifier.ParseTargets(rawTargets);
                if (parsed.Count == 0)
                {
                    var errStruct = new JsonObject
                    {
                        ["updated"] = false,
                        ["directory"] = dispDir,
                        ["allowedTargets"] = JsonSerializer.SerializeToNode(existing.AllowedTargets, JsonDefaults.Options),
                        ["message"] = "allowedTargets must contain at least one valid Firebase deploy target."
                    };
                    return ToolResult(idNode, errStruct.ToJsonString(JsonDefaults.IndentedOptions), errStruct, isError: true);
                }

                // Require human approval whenever adding/widening any target not previously permitted!
                var isNarrowingOnly = parsed.All(t => existing.AllowedTargets.Contains(t, StringComparer.OrdinalIgnoreCase));
                if (!isNarrowingOnly)
                {
                    var approved = NativeConfirmation.RequestPolicyChangeApproval(
                        actor: "mcp-agent",
                        operationSummary: "Aggiornamento Allowed Targets",
                        directory: dispDir,
                        details: $"Da [{string.Join(", ", existing.AllowedTargets)}] a [{string.Join(", ", parsed)}]");

                    if (!approved)
                    {
                        RegistryService.AppendAudit(new AuditEntry
                        {
                            Action = "POLICY_CHANGE_REJECTED_BY_HUMAN",
                            Actor = "mcp-agent",
                            ClientName = existing.ClientName,
                            Directory = dispDir,
                            Targets = parsed,
                            Detail = "Human rejected allowedTargets widening"
                        });
                        var denyStruct = new JsonObject
                        {
                            ["updated"] = false,
                            ["directory"] = dispDir,
                            ["allowedTargets"] = JsonSerializer.SerializeToNode(existing.AllowedTargets, JsonDefaults.Options),
                            ["message"] = "Policy update rejected by user in native OS confirmation dialog. Do not retry automatically."
                        };
                        return ToolResult(idNode, denyStruct.ToJsonString(JsonDefaults.IndentedOptions), denyStruct, isError: true);
                    }
                }

                existing.AllowedTargets = parsed;
                var saved = RegistryService.UpsertProfile(existing);
                RegistryService.AppendAudit(new AuditEntry
                {
                    Action = "POLICY_TARGETS_UPDATED",
                    Actor = "mcp-agent",
                    ClientName = saved.ClientName,
                    Directory = saved.Directory,
                    ProjectId = saved.ProjectId,
                    Targets = saved.AllowedTargets
                });

                var okStruct = new JsonObject
                {
                    ["updated"] = true,
                    ["directory"] = saved.Directory,
                    ["allowedTargets"] = JsonSerializer.SerializeToNode(saved.AllowedTargets, JsonDefaults.Options),
                    ["message"] = $"Updated allowedTargets for '{saved.ClientName}' to [{string.Join(", ", saved.AllowedTargets)}]."
                };
                return ToolResult(idNode, okStruct.ToJsonString(JsonDefaults.IndentedOptions), okStruct, isError: false);
            }

            case "fbm_set_quarantine":
            {
                var dispDir = PathUtils.CanonicalDisplayPath(dir);
                var quarantine = args["quarantined"]?.GetValue<bool>() ?? true;
                var reason = args["reason"]?.GetValue<string>() ?? "Quarantined via MCP tool";

                if (quarantine)
                {
                    var local = FirebaseInspector.InspectDirectory(dispDir);
                    var existing = RegistryService.FindByDirectory(dispDir);
                    var saved = RegistryService.UpsertProfile(new ProjectProfile
                    {
                        ClientName = existing?.ClientName is { Length: > 0 } cn ? cn : Path.GetFileName(dispDir),
                        Directory = dispDir,
                        ProjectId = existing?.ProjectId ?? local.EffectiveProject,
                        Mode = "quarantined",
                        HostingSites = local.HostingSites,
                        Notes = reason
                    });
                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "PROFILE_QUARANTINED",
                        Actor = "mcp-agent",
                        ClientName = saved.ClientName,
                        Directory = saved.Directory,
                        Detail = reason
                    });
                    var qStruct = new JsonObject
                    {
                        ["ok"] = true,
                        ["directory"] = saved.Directory,
                        ["mode"] = "quarantined",
                        ["message"] = $"Directory '{saved.Directory}' is now permanently quarantined from deployments."
                    };
                    return ToolResult(idNode, qStruct.ToJsonString(JsonDefaults.IndentedOptions), qStruct, isError: false);
                }
                else
                {
                    var existing = RegistryService.FindByDirectory(dispDir);
                    if (existing is null || existing.Mode != "quarantined")
                    {
                        var noopStruct = new JsonObject
                        {
                            ["ok"] = true,
                            ["directory"] = dispDir,
                            ["mode"] = existing?.Mode ?? "unregistered",
                            ["message"] = "Directory is not currently quarantined."
                        };
                        return ToolResult(idNode, noopStruct.ToJsonString(JsonDefaults.IndentedOptions), noopStruct, isError: false);
                    }

                    var approved = NativeConfirmation.RequestPolicyChangeApproval(
                        actor: "mcp-agent",
                        operationSummary: "Sblocco Cartella in Quarantena",
                        directory: dispDir,
                        details: reason);

                    if (!approved)
                    {
                        var denyStruct = new JsonObject
                        {
                            ["ok"] = false,
                            ["directory"] = dispDir,
                            ["mode"] = "quarantined",
                            ["message"] = "Quarantine release rejected by user in native OS confirmation dialog."
                        };
                        return ToolResult(idNode, denyStruct.ToJsonString(JsonDefaults.IndentedOptions), denyStruct, isError: true);
                    }

                    existing.Mode = string.IsNullOrWhiteSpace(existing.VaultKeyId) ? "pending_json" : "authorized";
                    existing.Notes = reason;
                    var saved = RegistryService.UpsertProfile(existing);
                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "QUARANTINE_RELEASED_BY_HUMAN",
                        Actor = "mcp-agent",
                        ClientName = saved.ClientName,
                        Directory = saved.Directory,
                        Detail = reason
                    });
                    var relStruct = new JsonObject
                    {
                        ["ok"] = true,
                        ["directory"] = saved.Directory,
                        ["mode"] = saved.Mode,
                        ["message"] = $"Quarantine lifted for '{saved.Directory}' (current mode: {saved.Mode})."
                    };
                    return ToolResult(idNode, relStruct.ToJsonString(JsonDefaults.IndentedOptions), relStruct, isError: false);
                }
            }

            case "fbm_remove_profile":
            {
                var dispDir = PathUtils.CanonicalDisplayPath(dir);
                var existing = RegistryService.FindByDirectory(dispDir);
                if (existing is null)
                {
                    var missStruct = new JsonObject
                    {
                        ["removed"] = false,
                        ["directory"] = dispDir,
                        ["message"] = "No registered profile exists for this directory."
                    };
                    return ToolResult(idNode, missStruct.ToJsonString(JsonDefaults.IndentedOptions), missStruct, isError: false);
                }

                var approved = NativeConfirmation.RequestPolicyChangeApproval(
                    actor: "mcp-agent",
                    operationSummary: "Rimozione Profilo dal Registro FireGate",
                    directory: dispDir,
                    details: $"Cliente: {existing.ClientName} ({existing.ProjectId ?? "senza progetto"})");

                if (!approved)
                {
                    var denyStruct = new JsonObject
                    {
                        ["removed"] = false,
                        ["directory"] = dispDir,
                        ["message"] = "Profile removal rejected by user in native OS confirmation dialog."
                    };
                    return ToolResult(idNode, denyStruct.ToJsonString(JsonDefaults.IndentedOptions), denyStruct, isError: true);
                }

                var removed = RegistryService.RemoveByDirectory(dispDir);
                RegistryService.AppendAudit(new AuditEntry
                {
                    Action = "PROFILE_REMOVED",
                    Actor = "mcp-agent",
                    ClientName = existing.ClientName,
                    Directory = dispDir
                });
                var okStruct = new JsonObject
                {
                    ["removed"] = removed,
                    ["directory"] = dispDir,
                    ["message"] = $"Unlinked profile for '{dispDir}' from FireGate registry."
                };
                return ToolResult(idNode, okStruct.ToJsonString(JsonDefaults.IndentedOptions), okStruct, isError: false);
            }

            case "fbm_safe_deploy":
            {
                var targetStr = args["target"]?.GetValue<string>() ?? "";
                var dryRun = args["dryRun"]?.GetValue<bool>() ?? false;
                var targets = string.IsNullOrWhiteSpace(targetStr) ? Array.Empty<string>() : new[] { targetStr };

                var res = SafeDeployer.Execute(
                    directory: dir,
                    onlyTargets: targets,
                    dryRun: dryRun,
                    actor: "mcp-agent",
                    captureOutput: true);

                var summary = new StringBuilder();
                summary.AppendLine(res.HumanOutput);
                if (!string.IsNullOrWhiteSpace(res.Stdout))
                {
                    summary.AppendLine("\n--- FIREBASE STDOUT ---");
                    summary.AppendLine(res.Stdout.Trim());
                }
                if (!string.IsNullOrWhiteSpace(res.Stderr))
                {
                    summary.AppendLine("\n--- FIREBASE STDERR ---");
                    summary.AppendLine(res.Stderr.Trim());
                }

                var structured = new JsonObject
                {
                    ["ok"] = res.Ok,
                    ["blocked"] = res.Blocked,
                    ["dryRun"] = res.DryRun,
                    ["exitCode"] = res.ExitCode,
                    ["commandPreview"] = res.CommandPreview ?? "",
                    ["status"] = res.Report.Status
                };

                return ToolResult(idNode, summary.ToString(), structured, isError: !res.Ok);
            }

            case "fbm_read_audit_log":
            {
                var rawLimit = args["limit"]?.GetValue<int>() ?? 25;
                var clampedLimit = Math.Clamp(rawLimit, 1, 200);
                var filterDir = args["directory"]?.GetValue<string>();
                var entries = RegistryService.ReadAudit(clampedLimit);
                if (!string.IsNullOrWhiteSpace(filterDir))
                {
                    var norm = PathUtils.NormalizeKey(filterDir);
                    entries = entries.Where(e => !string.IsNullOrWhiteSpace(e.Directory) && PathUtils.NormalizeKey(e.Directory) == norm).ToList();
                }

                var structured = new JsonObject
                {
                    ["count"] = entries.Count,
                    ["entries"] = JsonSerializer.SerializeToNode(entries, JsonDefaults.Options)
                };
                return ToolResult(idNode, structured.ToJsonString(JsonDefaults.IndentedOptions), structured, isError: false);
            }

            default:
                return ErrorResponse(idNode, -32602, $"Unknown tool: {toolName}");
        }
    }

    private static JsonObject Annotations(bool readOnly, bool destructive, bool idempotent, bool openWorld) => new()
    {
        ["readOnlyHint"] = readOnly,
        ["destructiveHint"] = destructive,
        ["idempotentHint"] = idempotent,
        ["openWorldHint"] = openWorld
    };

    private static JsonObject VerificationReportOutputSchema() => new()
    {
        ["type"] = "object",
        ["properties"] = new JsonObject
        {
            ["passed"] = new JsonObject { ["type"] = "boolean", ["description"] = "True only when identity, project, directory, and target policy checks all pass." },
            ["status"] = new JsonObject { ["type"] = "string", ["description"] = "Overall gate verdict (`VERIFIED` or `SUSPENDED`)." },
            ["directory"] = new JsonObject { ["type"] = "string" },
            ["authenticatedIdentity"] = new JsonObject { ["type"] = "string" },
            ["selectedProject"] = new JsonObject { ["type"] = "string", ["description"] = "Resolved Firebase project ID when detected." },
            ["allowedTargets"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "string" } },
            ["anomalies"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } },
            ["warnings"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } }
        },
        ["required"] = new JsonArray("passed", "status", "directory", "authenticatedIdentity", "allowedTargets", "anomalies", "warnings")
    };

    private static JsonObject BuildToolSchema(
        string name,
        string title,
        string description,
        JsonObject properties,
        IEnumerable<string> required,
        JsonObject annotations,
        JsonObject outputSchema)
    {
        var reqArr = new JsonArray();
        foreach (var r in required) reqArr.Add(r);

        return new JsonObject
        {
            ["name"] = name,
            ["title"] = title,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = reqArr
            },
            ["outputSchema"] = outputSchema,
            ["annotations"] = annotations
        };
    }

    private static JsonObject ToolResult(JsonNode idNode, string text, JsonNode structuredContent, bool isError) =>
        OkResponse(idNode, new JsonObject
        {
            ["content"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text
                }
            },
            ["structuredContent"] = structuredContent,
            ["isError"] = isError
        });

    private static JsonObject OkResponse(JsonNode idNode, JsonNode result) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode,
        ["result"] = result
    };

    private static JsonObject ErrorResponse(JsonNode idNode, int code, string message) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = idNode,
        ["error"] = new JsonObject
        {
            ["code"] = code,
            ["message"] = message
        }
    };

    private static void WriteJsonLine(JsonObject obj)
    {
        var raw = obj.ToJsonString(JsonDefaults.Options);
        Console.Out.WriteLine(raw);
        Console.Out.Flush();
    }
}
