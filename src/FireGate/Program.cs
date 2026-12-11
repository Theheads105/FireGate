using System.Diagnostics;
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
    [STAThread]
    public static int Main(string[] args)
    {
        VaultService.SweepStaleEphemeralCredentials();

#if WINDOWS_GUI
        if (args.Length == 0 || args[0] is "--tray" or "ui" or "gui")
        {
            using var mutex = new Mutex(initiallyOwned: true, "Local\\FireGateDesktopSingleton_v2", out var createdNew);
            if (!createdNew)
            {
                MessageBox.Show(
                    "FireGate è già aperto (controlla l'icona vicino all'orologio nella System Tray in basso a destra!).",
                    "FireGate già attivo",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return 0;
            }

            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            var startTray = args.Any(a => string.Equals(a, "--tray", StringComparison.OrdinalIgnoreCase));
            Application.Run(new Gui.MainForm(startTray));
            return 0;
        }
#endif

        Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

        // If console build (`fbm.exe`) is launched with no arguments on Windows, open FireGate.exe GUI!
        if (args.Length == 0 && !Console.IsInputRedirected)
        {
            if (TryLaunchSiblingWindowsGui())
                return 0;

            using var cts = new CancellationTokenSource();
            Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
            ControlServer.RunAsync(port: 4747, openBrowser: true, ct: cts.Token).GetAwaiter().GetResult();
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
                case "gui":
                case "dashboard":
                {
                    if (!flags.ContainsKey("web") && TryLaunchSiblingWindowsGui())
                    {
                        Console.WriteLine("Avviata la finestra nativa FireGate.exe.");
                        return 0;
                    }
                    var port = flags.TryGetValue("port", out var pStr) && int.TryParse(pStr, out var pNum) ? pNum : 4747;
                    var openBrowser = !flags.ContainsKey("no-open");
                    using var cts = new CancellationTokenSource();
                    Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };
                    ControlServer.RunAsync(port, openBrowser, cts.Token).GetAwaiter().GetResult();
                    return 0;
                }

                case "init":
                {
                    var name = flags.TryGetValue("name", out var nm) ? nm : flags.TryGetValue("client", out var cl) ? cl : null;
                    var hosting = !flags.ContainsKey("no-hosting");
                    var db = !flags.ContainsKey("no-db");
                    var functions = flags.ContainsKey("functions");
                    var pub = flags.TryGetValue("public", out var pb) && !string.IsNullOrWhiteSpace(pb) ? pb : "public";

                    var prof = ProjectInitializer.InitializeWorkspace(dir, name, hosting, db, functions, pub);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(prof, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"Progetto '{prof.ClientName}' inizializzato in {prof.Directory}.\nOra apri FireGate e trascina il file .json sulla riga del progetto!");
                    return 0;
                }

                case "bind":
                {
                    if (!flags.TryGetValue("file", out var jsonPath) || string.IsNullOrWhiteSpace(jsonPath))
                        throw new InvalidOperationException("Specifica --file <percorso-chiave.json>.");
                    var raw = File.ReadAllText(jsonPath, Encoding.UTF8);
                    var name = flags.TryGetValue("name", out var nm) ? nm : flags.TryGetValue("client", out var cl) ? cl : null;
                    var (prof, key) = ProjectInitializer.BindServiceAccountJsonToDirectory(dir, raw, name);
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(new { ok = true, profile = prof, key }, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"[PROTETTO] '{prof.ClientName}' collegato al progetto '{prof.ProjectId}' con chiave cifrata ({key.EncryptionScheme}).");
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
                            Console.WriteLine("Vault vuoto. Trascina un file .json su una riga dentro FireGate.exe.");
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
                        if (asJson)
                            Console.WriteLine(JsonSerializer.Serialize(meta, JsonDefaults.IndentedOptions));
                        else
                            Console.WriteLine($"Encrypted Service Account '{meta.ClientEmail}' for project '{meta.ProjectId}' [KeyId: {meta.KeyId}].");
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
                        : throw new InvalidOperationException("Specify either --vault-key <keyId> or --oauth <email>.");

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
                        Console.WriteLine(GateVerifier.FormatHumanReport(report));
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
                    foreach (var p in scan.Projects)
                    {
                        var badge = p.Report.Passed ? "[PROTECTED]  "
                            : p.Report.Profile?.Mode == "quarantined" ? "[QUARANTINED]"
                            : p.Report.Profile?.Mode == "pending_json" ? "[WAIT JSON]  "
                            : "[UNLINKED]   ";
                        Console.WriteLine($"{badge} {p.Directory} -> project: {p.Report.SelectedProject ?? "-"}");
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
                        Console.WriteLine("No profiles configured. Open FireGate.exe to connect your projects.");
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

                case "lang":
                case "language":
                {
                    if (positional.Count > 1)
                    {
                        I18n.SetLanguage(positional[1], persist: true);
                    }
                    var langs = I18n.GetAvailableLanguages();
                    if (asJson)
                        Console.WriteLine(JsonSerializer.Serialize(new { current = I18n.CurrentLanguage, available = langs }, JsonDefaults.IndentedOptions));
                    else
                        Console.WriteLine($"Active language: {I18n.CurrentLanguage} (available: {string.Join(", ", langs.Select(l => $"{l.Code}={l.DisplayName}"))})");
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

    private static bool TryLaunchSiblingWindowsGui()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var selfPath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(selfPath)) return false;
            var dir = Path.GetDirectoryName(selfPath)!;
            var guiExe = Path.Combine(dir, "FireGate.exe");
            if (!File.Exists(guiExe) || string.Equals(selfPath, guiExe, StringComparison.OrdinalIgnoreCase))
                return false;

            Process.Start(new ProcessStartInfo(guiExe) { UseShellExecute = true });
            return true;
        }
        catch
        {
            return false;
        }
    }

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

            if (Regex.IsMatch(cmdLine, @"\b(fbm|firegate)(?:\.exe|\.cmd)?\s+deploy\b", RegexOptions.IgnoreCase))
            {
                Console.Out.Write("{\"decision\":\"allow\"}");
                return 0;
            }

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
FireGate (fbm) v2.0 - Native Windows Desktop & System Tray Firebase Safety Gate + MCP Server

Usage:
  FireGate.exe                      Opens the native Windows Desktop & System Tray app (no console window)
  fbm ui                            Opens FireGate.exe Desktop app on Windows (or web UI on Unix)
  fbm mcp                           Starts the Model Context Protocol (MCP) server over stdio

  fbm init [--dir <path>] [--name "Project Name"] [--functions] [--json]
      Initializes a folder and registers it in FireGate in 'Waiting for JSON' state.

  fbm bind --file <service-account.json> [--dir <path>] [--name "Project Name"] [--json]
      One-step bind: encrypts JSON via DPAPI, aligns .firebaserc automatically, and protects the folder.

  fbm verify [--dir <path>] [--only <targets>] [--json]
      Runs mandatory 4-point check (Identity <-> Project <-> Directory <-> Allowed Targets).

  fbm deploy --only <targets> [--dir <path>] [--dry-run] [--json]
      Executes guarded deploy using isolated DPAPI Service Account + Native OS confirmation popup.

  fbm quarantine --dir <path> [--notes "Obsolete backup"]
  fbm scan [--root <path>] [--json]
  fbm list [--json]
  fbm audit [--limit 25] [--json]
""");
    }
}
