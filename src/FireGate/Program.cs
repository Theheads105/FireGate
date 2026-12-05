using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FireGate.Core;
using FireGate.Mcp;
using FireGate.Models;
using FireGate.Security;
using FireGate.Server;

namespace FireGate;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        VaultService.SweepStaleEphemeralCredentials();

        // Double-clicking FireGate.exe on Windows with no arguments launches the Control Room UI & Server!
        if (args.Length == 0 && !Console.IsInputRedirected)
        {
            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            await ControlServer.RunAsync(port: 4747, openBrowser: true, ct: cts.Token);
            return 0;
        }

        var (positional, flags, passthrough) = ParseCliArgs(args);
        var cmd = positional.Count > 0 ? positional[0].ToLowerInvariant() : "help";
        var asJson = flags.ContainsKey("json");
        var dir = flags.TryGetValue("dir", out var dVal) && !string.IsNullOrWhiteSpace(dVal)
            ? PathUtils.CanonicalDisplayPath(dVal)
            : PathUtils.CanonicalDisplayPath(Directory.GetCurrentDirectory());

        if (flags.ContainsKey("help") || cmd is "help" or "-h" or "--help")
        {
            PrintHelp();
            return 0;
        }

        try
        {
            switch (cmd)
            {
                case "mcp":
                    return McpStdioServer.Run();

                case "hook-antigravity":
                case "hook":
                    return RunPreToolUseHook();

                case "ui":
                case "serve":
                case "server":
                case "dashboard":
                {
                    var port = flags.TryGetValue("port", out var pStr) && int.TryParse(pStr, out var pNum) ? pNum : 4747;
                    var openBrowser = !flags.ContainsKey("no-open");
                    using var cts = new CancellationTokenSource();
                    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
                    await ControlServer.RunAsync(port, openBrowser, cts.Token);
                    return 0;
                }

                case "verify":
                case "status":
                case "check":
                case "check-context":
                {
                    var onlyTargets = flags.TryGetValue("only", out var oStr) && !string.IsNullOrWhiteSpace(oStr)
                        ? new[] { oStr }
                        : null;
                    var reqProj = flags.TryGetValue("project", out var pj) ? pj : null;
                    var report = GateVerifier.Verify(
                        dir,
                        requestedOnlyTargets: onlyTargets,
                        enforceTargetPolicy: onlyTargets is not null,
                        cliRequestedProjectOverride: reqProj);

                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(report, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine(GateVerifier.FormatHumanReport(report));

                    return report.Passed ? 0 : 2;
                }

                case "deploy":
                {
                    var onlyTargets = flags.TryGetValue("only", out var oStr) && !string.IsNullOrWhiteSpace(oStr)
                        ? new[] { oStr }
                        : Array.Empty<string>();
                    var dryRun = flags.ContainsKey("dry-run") || flags.ContainsKey("dryrun");
                    var actor = flags.TryGetValue("actor", out var act) && !string.IsNullOrWhiteSpace(act) ? act : "cli";

                    var res = SafeDeployer.Execute(
                        directory: dir,
                        onlyTargets: onlyTargets,
                        extraArgs: passthrough,
                        dryRun: dryRun,
                        actor: actor,
                        captureOutput: asJson);

                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(res, JsonDefaults.IndentedOptions));
                    else if (!string.IsNullOrWhiteSpace(res.HumanOutput))
                        Console.WriteLine(res.HumanOutput);

                    return res.ExitCode;
                }

                case "vault":
                {
                    var sub = positional.Count > 1 ? positional[1].ToLowerInvariant() : "list";
                    if (sub == "list")
                    {
                        var keys = VaultService.ListKeyMetadata();
                        if (asJson)
                            Console.WriteLine(JsonSerializer.Serialize(keys, JsonDefaults.IndentedOptions));
                        else if (keys.Count == 0)
                            Console.WriteLine("Vault is empty. Import a Service Account JSON with: fbm vault import --file <path.json>");
                        else
                            foreach (var k in keys)
                                Console.WriteLine($"[{k.KeyId}] {k.Label} | project: {k.ProjectId} | {k.ClientEmail} ({k.EncryptionScheme})");
                        return 0;
                    }
                    if (sub == "import")
                    {
                        if (!flags.TryGetValue("file", out var filePath) || string.IsNullOrWhiteSpace(filePath))
                            throw new InvalidOperationException("Specify --file <service-account.json>.");
                        var raw = File.ReadAllText(filePath, Encoding.UTF8);
                        var label = flags.TryGetValue("label", out var lbl) ? lbl : null;
                        var meta = VaultService.ImportServiceAccountJson(raw, label);
                        RegistryService.AppendAudit(new AuditEntry
                        {
                            Action = "VAULT_KEY_IMPORTED",
                            Actor = "cli",
                            Identity = meta.ClientEmail,
                            ProjectId = meta.ProjectId,
                            Detail = $"keyId={meta.KeyId} ({meta.EncryptionScheme})"
                        });
                        if (asJson)
                            Console.WriteLine(JsonSerializer.Serialize(meta, JsonDefaults.IndentedOptions));
                        else
                            Console.WriteLine($"Encrypted and stored Service Account '{meta.ClientEmail}' for project '{meta.ProjectId}' [KeyId: {meta.KeyId}, {meta.EncryptionScheme}].");
                        return 0;
                    }
                    if (sub is "remove" or "delete")
                    {
                        if (!flags.TryGetValue("id", out var keyId) || string.IsNullOrWhiteSpace(keyId))
                            throw new InvalidOperationException("Specify --id <keyId>.");
                        var removed = VaultService.DeleteKey(keyId);
                        if (asJson)
                            Console.WriteLine(JsonSerializer.Serialize(new { ok = removed, keyId }, JsonDefaults.IndentedOptions));
                        else
                            Console.WriteLine(removed ? $"Removed vault key {keyId}." : $"Vault key {keyId} not found.");
                        return 0;
                    }
                    throw new InvalidOperationException($"Unknown vault subcommand: {sub}");
                }

                case "register":
                case "authorize":
                {
                    var local = FirebaseInspector.InspectDirectory(dir);
                    var projectId = flags.TryGetValue("project", out var pId) && !string.IsNullOrWhiteSpace(pId)
                        ? pId
                        : local.RcDefaultProject ?? local.EffectiveProject
                          ?? throw new InvalidOperationException("Specify --project <firebase-project-id>.");

                    var vaultKeyId = flags.TryGetValue("vault-key", out var vk) ? vk : null;
                    var oauthEmail = flags.TryGetValue("oauth", out var oa) ? oa : null;
                    var authMode = !string.IsNullOrWhiteSpace(vaultKeyId) ? "service_account"
                        : !string.IsNullOrWhiteSpace(oauthEmail) ? "oauth_account"
                        : throw new InvalidOperationException("Specify either --vault-key <keyId> (recommended) or --oauth <email>.");

                    var targetsStr = flags.TryGetValue("allowed-targets", out var at) && !string.IsNullOrWhiteSpace(at)
                        ? at
                        : "functions,firestore:rules";
                    var allowedTargets = GateVerifier.ParseTargets(new[] { targetsStr });
                    var clientName = flags.TryGetValue("client", out var cn) && !string.IsNullOrWhiteSpace(cn)
                        ? cn
                        : projectId;

                    var saved = RegistryService.UpsertProfile(new ProjectProfile
                    {
                        ClientName = clientName,
                        Directory = dir,
                        ProjectId = projectId,
                        Mode = "authorized",
                        AuthMode = authMode,
                        VaultKeyId = vaultKeyId,
                        GoogleAccount = oauthEmail,
                        AllowedTargets = allowedTargets,
                        RequireNativeApproval = !flags.ContainsKey("no-popup"),
                        HostingSites = local.HostingSites,
                        Notes = flags.TryGetValue("notes", out var nts) ? nts ?? "" : ""
                    });

                    var report = GateVerifier.Verify(dir);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, profile = saved, report }, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"Authorized profile saved for '{saved.ClientName}' (allowed_targets: [{string.Join(", ", saved.AllowedTargets)}]).\n\n{GateVerifier.FormatHumanReport(report)}");
                    return 0;
                }

                case "quarantine":
                case "block":
                {
                    var local = FirebaseInspector.InspectDirectory(dir);
                    var notes = flags.TryGetValue("notes", out var nts) && !string.IsNullOrWhiteSpace(nts)
                        ? nts
                        : "Quarantined obsolete or backup directory";
                    var saved = RegistryService.UpsertProfile(new ProjectProfile
                    {
                        ClientName = flags.TryGetValue("client", out var cn) && !string.IsNullOrWhiteSpace(cn) ? cn : Path.GetFileName(dir),
                        Directory = dir,
                        ProjectId = local.EffectiveProject,
                        Mode = "quarantined",
                        HostingSites = local.HostingSites,
                        Notes = notes
                    });
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(saved, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"[QUARANTINED] {saved.Directory} permanently blocked from deployment.");
                    return 0;
                }

                case "unregister":
                case "remove":
                {
                    var removed = RegistryService.RemoveByDirectory(dir);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(new { ok = removed, directory = dir }, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine(removed ? $"Removed profile for {dir}" : $"No profile registered for {dir}");
                    return 0;
                }

                case "scan":
                {
                    var roots = flags.TryGetValue("root", out var r) && !string.IsNullOrWhiteSpace(r) ? new[] { r } : null;
                    var scan = ProjectScanner.Scan(roots);
                    if (asJson)
                    {
                        Console.WriteLine(JsonSerializer.Serialize(scan, JsonDefaults.IndentedOptions));
                        return 0;
                    }
                    Console.WriteLine($"FireGate Scan complete ({scan.Projects.Count} Firebase folders found)");
                    if (scan.OrphanTraps.Count > 0)
                    {
                        Console.WriteLine("\nORPHAN PARENT TRAPS IN firebase-tools:");
                        foreach (var t in scan.OrphanTraps)
                            Console.WriteLine($"  [!] {t.RawDirectory} -> {t.ProjectId} (remove with: fbm clean-traps --path \"{t.RawDirectory}\")");
                    }
                    Console.WriteLine();
                    foreach (var p in scan.Projects)
                    {
                        var badge = p.Report.Passed ? "[VERIFIED]   "
                            : p.Report.Profile?.Mode == "quarantined" ? "[QUARANTINED]"
                            : "[SUSPENDED]  ";
                        Console.WriteLine($"{badge} {p.Directory} -> project: {p.Report.SelectedProject ?? "-"}");
                        foreach (var a in p.Report.Anomalies)
                            Console.WriteLine($"              X ({a.Code}) {a.Message}");
                    }
                    return 0;
                }

                case "clean-traps":
                {
                    if (!flags.TryGetValue("path", out var rawPath) || string.IsNullOrWhiteSpace(rawPath))
                        throw new InvalidOperationException("Specify --path <directory>.");
                    var count = FirebaseInspector.RemoveOrphanActiveProject(rawPath);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, removedCount = count }, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"Removed {count} orphan activeProjects mapping(s) for '{rawPath}'.");
                    return 0;
                }

                case "list":
                case "profiles":
                {
                    var store = RegistryService.Load();
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(store.Profiles, JsonDefaults.IndentedOptions));
                    else if (store.Profiles.Count == 0)
                        Console.WriteLine("No profiles configured. Run 'fbm ui' to set up projects.");
                    else
                        foreach (var p in store.Profiles)
                            Console.WriteLine($"[{p.Mode.ToUpperInvariant()}] {p.ClientName} | {p.ProjectId ?? "-"} | allowed: [{string.Join(",", p.AllowedTargets)}] | {p.Directory}");
                    return 0;
                }

                case "audit":
                case "log":
                {
                    var lim = flags.TryGetValue("limit", out var lStr) && int.TryParse(lStr, out var lNum) ? lNum : 25;
                    var entries = RegistryService.ReadAudit(lim);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(entries, JsonDefaults.IndentedOptions));
                    else
                        foreach (var e in entries)
                            Console.WriteLine($"[{e.Timestamp}] {e.Action} ({e.Actor}) | {e.ClientName ?? "-"} | {e.ProjectId ?? "-"} | {e.Directory ?? ""}");
                    return 0;
                }

                default:
                    throw new InvalidOperationException($"Unknown command '{cmd}'. Run 'fbm --help' for usage.");
            }
        }
        catch (Exception ex)
        {
            if (asJson)
                Console.WriteLine(JsonSerializer.Serialize(new { ok = false, error = ex.Message }, JsonDefaults.IndentedOptions));
            else
                Console.Error.WriteLine($"FireGate error: {ex.Message}");
            return 1;
        }
    }

    /// <summary>
    /// Built-in PreToolUse hook handler for AI agents (Antigravity, Claude Code) to block raw `firebase deploy` shell bypasses!
    /// </summary>
    private static int RunPreToolUseHook()
    {
        try
        {
            var stdin = Console.In.ReadToEnd();
            if (string.IsNullOrWhiteSpace(stdin))
            {
                Console.Out.Write("{\"decision\":\"allow\"}");
                return 0;
            }

            var root = JsonNode.Parse(stdin) as JsonObject;
            var cmdLine = root?["toolCall"]?["args"]?["CommandLine"]?.GetValue<string>()
                          ?? root?["tool_input"]?["command"]?.GetValue<string>()
                          ?? "";

            // Allow fbm / firegate invocations (they enforce their own checks + native popup)
            if (Regex.IsMatch(cmdLine, @"\b(fbm|firegate)(?:\.exe|\.cmd)?\s+deploy\b", RegexOptions.IgnoreCase))
            {
                Console.Out.Write("{\"decision\":\"allow\"}");
                return 0;
            }

            // Detect raw `firebase deploy`
            if (!Regex.IsMatch(cmdLine, @"\bfirebase(?:\.cmd|\.ps1|\.exe)?\s+(?:[^\n;|&]*\s+)?deploy\b", RegexOptions.IgnoreCase))
            {
                Console.Out.Write("{\"decision\":\"allow\"}");
                return 0;
            }

            var cwd = root?["cwd"]?.GetValue<string>() ?? Directory.GetCurrentDirectory();
            var cdMatch = Regex.Match(cmdLine, @"^\s*(?:cd|Set-Location|sl)\s+(?:/d\s+)?(?:""([^""]+)""|'([^']+)'|([^\s;&|]+))", RegexOptions.IgnoreCase);
            if (cdMatch.Success)
            {
                var sub = cdMatch.Groups[1].Value is { Length: > 0 } g1 ? g1
                    : cdMatch.Groups[2].Value is { Length: > 0 } g2 ? g2
                    : cdMatch.Groups[3].Value;
                cwd = Path.GetFullPath(Path.Combine(cwd, sub));
            }

            var onlyMatch = Regex.Match(cmdLine, @"--only(?:=|\s+)(?:""([^""]+)""|'([^']+)'|([^\s;&|]+))", RegexOptions.IgnoreCase);
            var onlyTargets = onlyMatch.Success
                ? new[] { onlyMatch.Groups[1].Value + onlyMatch.Groups[2].Value + onlyMatch.Groups[3].Value }
                : Array.Empty<string>();

            var report = GateVerifier.Verify(cwd, onlyTargets, enforceTargetPolicy: true);

            RegistryService.AppendAudit(new AuditEntry
            {
                Action = "RAW_FIREBASE_DEPLOY_INTERCEPTED",
                Actor = "pre-tool-hook",
                ClientName = report.Profile?.ClientName,
                Directory = report.Directory,
                ProjectId = report.SelectedProject,
                Targets = report.RequestedTargets,
                Detail = cmdLine
            });

            var reason =
                GateVerifier.FormatHumanReport(report) +
                "\n\n[FIREGATE INTERCEPT] Direct 'firebase deploy' execution by AI agents is blocked. Use the FireGate MCP tool 'fbm_safe_deploy' or run 'fbm deploy --only <target>'.";

            var denyObj = new JsonObject
            {
                ["decision"] = "deny",
                ["reason"] = reason
            };
            Console.Out.Write(denyObj.ToJsonString(JsonDefaults.Options));
            return 0;
        }
        catch
        {
            Console.Out.Write("{\"decision\":\"allow\"}");
            return 0;
        }
    }

    private static (List<string> Positional, Dictionary<string, string?> Flags, List<string> Passthrough) ParseCliArgs(string[] argv)
    {
        var positional = new List<string>();
        var flags = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        var passthrough = new List<string>();
        var inPass = false;

        for (var i = 0; i < argv.Length; i++)
        {
            var tok = argv[i];
            if (inPass) { passthrough.Add(tok); continue; }
            if (tok == "--") { inPass = true; continue; }
            if (tok.StartsWith("--", StringComparison.Ordinal))
            {
                var eq = tok.IndexOf('=');
                if (eq > 2)
                {
                    flags[tok[2..eq]] = tok[(eq + 1)..];
                }
                else
                {
                    var key = tok[2..];
                    if (i + 1 < argv.Length && !argv[i + 1].StartsWith('-'))
                        flags[key] = argv[++i];
                    else
                        flags[key] = "true";
                }
            }
            else if (tok == "-h")
            {
                flags["help"] = "true";
            }
            else
            {
                positional.Add(tok);
            }
        }
        return (positional, flags, passthrough);
    }

    private static void PrintHelp()
    {
        Console.WriteLine("""
FireGate (fbm) v1.0 - Cryptographic Firebase Deploy Safety Gate, DPAPI Vault & MCP Server

Usage:
  FireGate.exe                      Opens the local Web Control Room & Server (http://127.0.0.1:4747)
  fbm ui [--port 4747] [--no-open]  Starts the local Web Control Room & REST API
  fbm mcp                           Starts the Model Context Protocol (MCP) server over stdio

  fbm verify [--dir <path>] [--only <targets>] [--json]
      Runs mandatory 3-way check (Identity <-> Project <-> Directory) + allowed_targets policy.

  fbm deploy --only <targets> [--dir <path>] [--dry-run] [--json] [-- <extra firebase flags>]
      Executes guarded deploy using isolated DPAPI Service Account + Native OS confirmation popup.

  fbm vault import --file <service-account.json> [--label "Client B"] [--json]
  fbm vault list [--json]
  fbm vault remove --id <keyId> [--json]
      Manages Service Account credentials encrypted with Windows DPAPI (or AES-256-GCM on Unix).

  fbm register --dir <path> --client "Name" --project <id> --vault-key <keyId> [--allowed-targets functions,firestore:rules]
  fbm quarantine --dir <path> [--notes "Obsolete backup"]
  fbm unregister --dir <path>
  fbm list [--json]
  fbm scan [--root <path>] [--json]
  fbm clean-traps --path <rawPath> [--json]
  fbm audit [--limit 25] [--json]
""");
    }
}
