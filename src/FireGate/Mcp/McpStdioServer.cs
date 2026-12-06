using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FireGate.Core;

namespace FireGate.Mcp;

/// <summary>
/// Built-in Model Context Protocol (MCP) JSON-RPC 2.0 server over stdio.
/// Compatible with Antigravity, Codex, Claude Code, Cursor, Windsurf, and VS Code Copilot.
/// </summary>
public static class McpStdioServer
{
    private const string SupportedProtocolVersion = "2024-11-05";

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

                // Notifications do not expect a response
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
                        ["version"] = "1.0.0"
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
            BuildToolSchema(
                name: "fbm_get_active_project",
                description: "Inspects a local directory and returns the active Firebase project, bound DPAPI Service Account or OAuth identity, allowed_targets policy, quarantine status, and pre-operative verification status.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute path to the Firebase project folder. Defaults to current working directory."
                    }
                },
                required: Array.Empty<string>()),

            BuildToolSchema(
                name: "fbm_verify_context",
                description: "Runs FireGate's mandatory 3-way check (Account <-> Project <-> Directory) plus allowed_targets enforcement without deploying.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute path to the Firebase project folder."
                    },
                    ["target"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Comma-separated Firebase deploy target(s) to validate against allowed_targets, e.g. 'functions' or 'firestore:rules'."
                    }
                },
                required: Array.Empty<string>()),

            BuildToolSchema(
                name: "fbm_list_profiles",
                description: "Lists all authorized and quarantined project profiles in FireGate along with their allowed_targets rules (never exposes secret keys).",
                properties: new JsonObject(),
                required: Array.Empty<string>()),

            BuildToolSchema(
                name: "fbm_scan_workspace",
                description: "Scans a workspace root directory for Firebase projects (.firebaserc / firebase.json), split-brain states, backup folders, and orphan activeProjects traps.",
                properties: new JsonObject
                {
                    ["root"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Root directory to scan (optional)."
                    }
                },
                required: Array.Empty<string>()),

            BuildToolSchema(
                name: "fbm_init_project",
                description: "Initializes a new or existing local folder as a FireGate-managed Firebase project (creates minimal firebase.json / .gitignore if absent and adds it to the FireGate desktop app in 'Waiting for JSON' state so the user can drop the Service Account .json onto it).",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute path to the project directory (created if it does not exist)."
                    },
                    ["clientName"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Human-friendly project or client name."
                    },
                    ["enableHosting"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Whether this project uses Firebase Hosting (default true)."
                    },
                    ["enableDatabaseRules"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Whether this project uses Firestore / Storage security rules (default true)."
                    },
                    ["enableFunctions"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "Whether this project uses Cloud Functions (default false)."
                    },
                    ["publicDir"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Hosting public directory relative path, e.g. 'public' or 'dist' (default 'public')."
                    }
                },
                required: new[] { "directory" }),

            BuildToolSchema(
                name: "fbm_safe_deploy",
                description: "Executes a guarded Firebase deployment ONLY if 3-way verification and allowed_targets policy pass, and holds until the human approves the native OS confirmation dialog.",
                properties: new JsonObject
                {
                    ["directory"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Absolute path to the Firebase project folder."
                    },
                    ["target"] = new JsonObject
                    {
                        ["type"] = "string",
                        ["description"] = "Explicit Firebase deploy target(s), e.g. 'functions', 'firestore:rules', or 'hosting'. Blocked if not listed in the project's allowed_targets."
                    },
                    ["dryRun"] = new JsonObject
                    {
                        ["type"] = "boolean",
                        ["description"] = "If true, validates everything and previews the command without invoking Firebase CLI or prompting the user."
                    }
                },
                required: new[] { "target" })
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
                var json = JsonSerializer.Serialize(report, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, json, isError: false);
            }

            case "fbm_verify_context":
            {
                var targetStr = args["target"]?.GetValue<string>();
                var targets = string.IsNullOrWhiteSpace(targetStr) ? null : new[] { targetStr };
                var report = GateVerifier.Verify(dir, targets, enforceTargetPolicy: targets is not null);
                var text = GateVerifier.FormatHumanReport(report) + "\n\n" + JsonSerializer.Serialize(report, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, text, isError: !report.Passed);
            }

            case "fbm_list_profiles":
            {
                var store = RegistryService.Load();
                var json = JsonSerializer.Serialize(store.Profiles, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, json, isError: false);
            }

            case "fbm_scan_workspace":
            {
                var root = args["root"]?.GetValue<string>();
                var roots = string.IsNullOrWhiteSpace(root) ? null : new[] { root };
                var scan = ProjectScanner.Scan(roots);
                var json = JsonSerializer.Serialize(scan, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, json, isError: false);
            }

            case "fbm_init_project":
            {
                var name = args["clientName"]?.GetValue<string>();
                var hosting = args["enableHosting"]?.GetValue<bool>() ?? true;
                var dbRules = args["enableDatabaseRules"]?.GetValue<bool>() ?? true;
                var functions = args["enableFunctions"]?.GetValue<bool>() ?? false;
                var pubDir = args["publicDir"]?.GetValue<string>() ?? "public";

                var prof = ProjectInitializer.InitializeWorkspace(dir, name, hosting, dbRules, functions, pubDir);
                var msg = $"Initialized FireGate workspace '{prof.ClientName}' at {prof.Directory} (status: {prof.Mode}). " +
                          "Tell the user they can now drop the Firebase Service Account .json file onto this project row inside FireGate.";
                var payload = msg + "\n\n" + JsonSerializer.Serialize(prof, JsonDefaults.IndentedOptions);
                return ToolResult(idNode, payload, isError: false);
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

                return ToolResult(idNode, summary.ToString(), isError: !res.Ok);
            }

            default:
                return ErrorResponse(idNode, -32602, $"Unknown tool: {toolName}");
        }
    }

    private static JsonObject BuildToolSchema(string name, string description, JsonObject properties, IEnumerable<string> required)
    {
        var reqArr = new JsonArray();
        foreach (var r in required) reqArr.Add(r);

        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = reqArr
            }
        };
    }

    private static JsonObject ToolResult(JsonNode idNode, string text, bool isError) =>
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
