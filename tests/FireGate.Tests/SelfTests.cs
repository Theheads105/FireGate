using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

var tempRoot = Path.Combine(Path.GetTempPath(), $"firegate-tests-{Guid.NewGuid():N}");
var dataDir = Path.Combine(tempRoot, "data");
var projDir = Path.Combine(tempRoot, "client-b-app");
var oldDir = Path.Combine(tempRoot, "client-b-app_OLD");

Directory.CreateDirectory(dataDir);
Directory.CreateDirectory(Path.Combine(projDir, "functions"));
Directory.CreateDirectory(Path.Combine(projDir, "public"));
Directory.CreateDirectory(oldDir);

Environment.SetEnvironmentVariable("FIREGATE_DATA_DIR", dataDir);

int passed = 0;
void Assert(bool condition, string name)
{
    if (!condition)
        throw new Exception($"TEST FAILED: {name}");
    Console.WriteLine($"  [PASS] {name}");
    passed++;
}

try
{
    Console.WriteLine("Running FireGate security & protocol test suite...");

    // Prepare mock Firebase project directory
    File.WriteAllText(Path.Combine(projDir, ".firebaserc"), """{"projects":{"default":"client-b-prod"}}""");
    File.WriteAllText(Path.Combine(projDir, "firestore.rules"), "rules_version = '2';");
    File.WriteAllText(Path.Combine(projDir, "firebase.json"), """
    {
      "hosting": { "public": "public" },
      "functions": { "source": "functions" },
      "firestore": { "rules": "firestore.rules" }
    }
    """);

    // 1. Unregistered directory must be SUSPENDED
    var unreg = GateVerifier.Verify(projDir);
    Assert(!unreg.Passed && unreg.Anomalies.Any(a => a.Code == "UNREGISTERED_ENVIRONMENT"),
        "Unregistered directory is blocked by default");

    // 2. DPAPI / AES-GCM Vault encryption never writes plaintext private key to disk
    var fakeSaClientB = """
    {
      "type": "service_account",
      "project_id": "client-b-prod",
      "private_key_id": "abcd1234efgh5678",
      "private_key": "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7\n-----END PRIVATE KEY-----\n",
      "client_email": "deployer@client-b-prod.iam.gserviceaccount.com"
    }
    """;

    var keyB = VaultService.ImportServiceAccountJson(fakeSaClientB, "Client B Deployer");
    var rawVaultOnDisk = File.ReadAllText(VaultService.GetVaultPath(), Encoding.UTF8);
    Assert(!rawVaultOnDisk.Contains("BEGIN PRIVATE KEY"), "Vault file on disk never contains plaintext private key");
    if (OperatingSystem.IsWindows())
        Assert(keyB.EncryptionScheme == "windows-dpapi", "Windows uses native crypt32.dll DPAPI encryption");

    // Ephemeral lease materializes & wipes cleanly on Dispose
    string leasedPath;
    using (var lease = VaultService.MaterializeEphemeralCredential(keyB.KeyId))
    {
        leasedPath = lease.FilePath;
        Assert(File.Exists(leasedPath), "Ephemeral credential exists during lease");
    }
    Assert(!File.Exists(leasedPath), "Ephemeral credential securely wiped and deleted after Dispose");

    // 3. Cross-client Service Account mismatch must be caught!
    var fakeSaClientA = """
    {
      "type": "service_account",
      "project_id": "client-a-prod",
      "private_key_id": "9999888877776666",
      "private_key": "-----BEGIN PRIVATE KEY-----\nMIIEvQIBADANBgkqhkiG9w0BAQEFAASCBKcwggSjAgEAAoIBAQC7\n-----END PRIVATE KEY-----\n",
      "client_email": "deployer@client-a-prod.iam.gserviceaccount.com"
    }
    """;
    var keyA = VaultService.ImportServiceAccountJson(fakeSaClientA, "Client A Deployer");

    RegistryService.UpsertProfile(new ProjectProfile
    {
        ClientName = "Client B",
        Directory = projDir,
        ProjectId = "client-b-prod",
        Mode = "authorized",
        AuthMode = "service_account",
        VaultKeyId = keyA.KeyId, // WRONG CLIENT KEY!
        AllowedTargets = new List<string> { "functions", "firestore:rules" }
    });

    I18n.SetLanguage("it");
    var mismatchReport = GateVerifier.Verify(projDir);
    Assert(!mismatchReport.Passed && mismatchReport.Anomalies.Any(a => a.Code == "SERVICE_ACCOUNT_PROJECT_MISMATCH"),
        "Cross-client Service Account <-> Project mismatch is blocked");
    Assert(mismatchReport.OfficialMessage.Contains("pubblichi nuovamente nel posto sbagliato"),
        "Official Italian suspension quote returned when language is 'it'");

    I18n.SetLanguage("en");
    var enMismatch = GateVerifier.Verify(projDir);
    Assert(enMismatch.OfficialMessage.Contains("publishing to the wrong place yet again"),
        "Localized English suspension quote returned when language is 'en'");

    I18n.SetLanguage("ja");
    var jaMismatch = GateVerifier.Verify(projDir);
    Assert(jaMismatch.OfficialMessage.Contains("間違った場所に公開"),
        "Localized Japanese suspension quote returned when language is 'ja'");

    I18n.SetLanguage("it");

    // 4. Bind right key & test `allowed_targets` blocking `--only hosting` and wildcard deploy!
    RegistryService.UpsertProfile(new ProjectProfile
    {
        ClientName = "Client B",
        Directory = projDir,
        ProjectId = "client-b-prod",
        Mode = "authorized",
        AuthMode = "service_account",
        VaultKeyId = keyB.KeyId,
        AllowedTargets = new List<string> { "functions", "firestore:rules" },
        RequireNativeApproval = true
    });

    var noOnlyRes = SafeDeployer.Execute(projDir, Array.Empty<string>(), dryRun: true);
    Assert(!noOnlyRes.Ok && noOnlyRes.Blocked && noOnlyRes.Report.Anomalies.Any(a => a.Code == "UNSPECIFIED_TARGET_BLOCKED"),
        "Deploy without --only is blocked when allowed_targets is restricted");

    var hostingRes = SafeDeployer.Execute(projDir, new[] { "hosting" }, dryRun: true);
    Assert(!hostingRes.Ok && hostingRes.Blocked && hostingRes.Report.Anomalies.Any(a => a.Code == "TARGET_FORBIDDEN_BY_POLICY"),
        "Deploy with --only hosting is blocked when hosting is excluded from allowed_targets");

    var functionsRes = SafeDeployer.Execute(projDir, new[] { "functions" }, dryRun: true);
    Assert(functionsRes.Ok && !functionsRes.Blocked && functionsRes.DryRun,
        "Deploy with --only functions passes all checks in dry-run");

    // 5. Quarantine permanently blocks _OLD directory
    File.WriteAllText(Path.Combine(oldDir, ".firebaserc"), """{"projects":{"default":"client-b-prod"}}""");
    File.WriteAllText(Path.Combine(oldDir, "firebase.json"), """{"firestore":{"rules":"firestore.rules"}}""");
    File.WriteAllText(Path.Combine(oldDir, "firestore.rules"), "rules_version = '2';");

    RegistryService.UpsertProfile(new ProjectProfile
    {
        ClientName = "Client B OLD",
        Directory = oldDir,
        ProjectId = "client-b-prod",
        Mode = "quarantined",
        Notes = "Archived v1"
    });

    var quarReport = GateVerifier.Verify(oldDir);
    Assert(!quarReport.Passed && quarReport.Anomalies.Any(a => a.Code == "DIRECTORY_QUARANTINED"),
        "Quarantined _OLD directory is permanently blocked");

    // 6. Test MCP stdio JSON-RPC server protocol
    var fireGateDll = typeof(FireGate.Program).Assembly.Location;
    var psi = new ProcessStartInfo("dotnet")
    {
        UseShellExecute = false,
        RedirectStandardInput = true,
        RedirectStandardOutput = true
    };
    psi.ArgumentList.Add(fireGateDll);
    psi.ArgumentList.Add("mcp");
    psi.Environment["FIREGATE_DATA_DIR"] = dataDir;

    using (var mcpProc = Process.Start(psi)!)
    {
        mcpProc.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2024-11-05"}}""");
        mcpProc.StandardInput.WriteLine("""{"jsonrpc":"2.0","id":2,"method":"tools/list","params":{}}""");
        var req3 = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 3, method = "tools/call", @params = new { name = "fbm_safe_deploy", arguments = new { directory = projDir, target = "hosting", dryRun = true } } });
        var req4 = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 4, method = "tools/call", @params = new { name = "fbm_safe_deploy", arguments = new { directory = projDir, target = "functions", dryRun = true } } });
        var req5 = JsonSerializer.Serialize(new { jsonrpc = "2.0", id = 5, method = "tools/call", @params = new { name = "fbm_read_audit_log", arguments = new { limit = 5 } } });
        mcpProc.StandardInput.WriteLine(req3);
        mcpProc.StandardInput.WriteLine(req4);
        mcpProc.StandardInput.WriteLine(req5);
        mcpProc.StandardInput.Close();

        var initResp = JsonNode.Parse(mcpProc.StandardOutput.ReadLine()!)!;
        Assert(initResp["result"]?["serverInfo"]?["name"]?.GetValue<string>() == "firegate-mcp", "MCP initialize handshake succeeds");

        var toolsResp = JsonNode.Parse(mcpProc.StandardOutput.ReadLine()!)!;
        var toolsArr = toolsResp["result"]?["tools"]?.AsArray();
        Assert(toolsArr is not null && toolsArr.Count == 10, "MCP tools/list exposes all 10 lifecycle tools");
        Assert(toolsArr!.All(t => t?["annotations"] is not null && t?["outputSchema"] is not null && t?["title"] is not null),
            "Every MCP tool declares annotations, outputSchema, and title for TDQS v1.2");

        var hostCallResp = JsonNode.Parse(mcpProc.StandardOutput.ReadLine()!)!;
        Assert(hostCallResp["result"]?["isError"]?.GetValue<bool>() == true, "MCP fbm_safe_deploy blocks forbidden target 'hosting'");

        var fnCallResp = JsonNode.Parse(mcpProc.StandardOutput.ReadLine()!)!;
        Assert(fnCallResp["result"]?["isError"]?.GetValue<bool>() == false && fnCallResp["result"]?["structuredContent"] is not null,
            "MCP fbm_safe_deploy allows permitted target 'functions' (dryRun) and returns structuredContent");

        var auditCallResp = JsonNode.Parse(mcpProc.StandardOutput.ReadLine()!)!;
        Assert(auditCallResp["result"]?["isError"]?.GetValue<bool>() == false && auditCallResp["result"]?["structuredContent"]?["entries"] is not null,
            "MCP fbm_read_audit_log returns structured forensic audit entries");

        mcpProc.WaitForExit(5000);
    }

    // 7. Verify camelCase JSON serialization for Web Control Room API DTOs
    var scanJson = JsonSerializer.Serialize(new WorkspaceScanResult(), JsonDefaults.Options);
    Assert(scanJson.Contains("\"projects\":") && scanJson.Contains("\"orphanTraps\":"),
        "Control Room API DTOs serialize in camelCase (projects, orphanTraps)");

    // 8. Verify 1-Step Init + JSON Drop auto-creates .firebaserc and turns immediately VERIFIED
    var freshAppDir = Path.Combine(tempRoot, "brand-new-app");
    var pendingProf = ProjectInitializer.InitializeWorkspace(freshAppDir, "Brand New App");
    Assert(pendingProf.Mode == "pending_json" && File.Exists(Path.Combine(freshAppDir, "firebase.json")),
        "ProjectInitializer scaffolds firebase.json and sets pending_json state");
    Assert(!GateVerifier.Verify(freshAppDir).Passed,
        "Pending JSON project cannot deploy before Service Account JSON is dropped");

    ProjectInitializer.BindServiceAccountJsonToDirectory(freshAppDir, fakeSaClientB, "Brand New App");
    Assert(File.Exists(Path.Combine(freshAppDir, ".firebaserc")),
        "Dropping JSON automatically creates .firebaserc with extracted project_id");
    Assert(GateVerifier.Verify(freshAppDir).Passed,
        "After dropping JSON, brand-new folder is immediately 100% VERIFIED");

    Console.WriteLine($"\nAll {passed} FireGate tests passed!");
    return 0;
}
finally
{
    try { Directory.Delete(tempRoot, recursive: true); } catch { }
}
