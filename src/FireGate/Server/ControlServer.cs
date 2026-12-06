using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FireGate.Core;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Server;

/// <summary>
/// Lightweight, zero-dependency loopback HTTP/1.1 Control Server (127.0.0.1)
/// with per-session CSRF token protection. Works on Windows, macOS, and Linux without admin URL ACLs.
/// </summary>
public static class ControlServer
{
    public static async Task RunAsync(int port = 4747, bool openBrowser = true, CancellationToken ct = default)
    {
        VaultService.SweepStaleEphemeralCredentials();

        var sessionToken = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant();
        var listener = new TcpListener(IPAddress.Loopback, port);
        listener.Start();

        var actualPort = ((IPEndPoint)listener.LocalEndpoint).Port;
        var url = $"http://127.0.0.1:{actualPort}";

        Console.WriteLine($"FireGate Control Server active at {url}");
        Console.WriteLine($"Vault encryption: {(OperatingSystem.IsWindows() ? "Windows DPAPI (CurrentUser)" : "AES-256-GCM (0600)")}");
        Console.WriteLine("Press Ctrl+C to stop.");

        if (openBrowser)
        {
            OpenUrlInDefaultBrowser(url);
        }

        using var reg = ct.Register(() => listener.Stop());

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleConnectionAsync(client, sessionToken), CancellationToken.None);
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) when (ct.IsCancellationRequested) { }
        finally
        {
            listener.Stop();
        }
    }

    private static async Task HandleConnectionAsync(TcpClient client, string sessionToken)
    {
        using (client)
        {
            client.ReceiveTimeout = 15000;
            client.SendTimeout = 15000;
            await using var stream = client.GetStream();

            var req = await ReadHttpRequestAsync(stream);
            if (req is null) return;

            try
            {
                if (req.Method == "GET" && req.Path == "/")
                {
                    var html = DashboardHtml.Render(sessionToken);
                    await WriteResponseAsync(stream, 200, "text/html; charset=utf-8", Encoding.UTF8.GetBytes(html));
                    return;
                }

                if (req.Method == "GET" && req.Path == "/favicon.ico")
                {
                    var ico = ReadEmbeddedAsset("firegate.ico");
                    await WriteResponseAsync(stream, 200, "image/x-icon", ico);
                    return;
                }

                if (req.Method == "GET" && req.Path == "/logo.png")
                {
                    var png = ReadEmbeddedAsset("firegate-logo.png");
                    await WriteResponseAsync(stream, 200, "image/png", png);
                    return;
                }

                if (req.Path.StartsWith("/api/", StringComparison.Ordinal))
                {
                    if (!req.Headers.TryGetValue("x-firegate-token", out var tok) || tok != sessionToken)
                    {
                        await WriteJsonAsync(stream, 403, new { ok = false, error = "Invalid session token." });
                        return;
                    }
                }

                if (req.Method == "GET" && req.Path == "/api/overview")
                {
                    var scan = ProjectScanner.Scan();
                    var registry = RegistryService.Load();
                    var vaultKeys = VaultService.ListKeyMetadata();
                    var audit = RegistryService.ReadAudit(40);

                    await WriteJsonAsync(stream, 200, new
                    {
                        ok = true,
                        platform = OperatingSystem.IsWindows() ? "Windows (DPAPI)" : "Unix (AES-256-GCM)",
                        scan,
                        registry,
                        vaultKeys,
                        audit
                    });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/vault/import")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var root = doc.RootElement;
                    var rawJson = root.GetProperty("serviceAccountJson").GetString() ?? "";
                    var label = root.TryGetProperty("label", out var l) ? l.GetString() : null;

                    var meta = VaultService.ImportServiceAccountJson(rawJson, label);
                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "VAULT_KEY_IMPORTED",
                        Actor = "ui",
                        Identity = meta.ClientEmail,
                        ProjectId = meta.ProjectId,
                        Detail = $"Encrypted via {meta.EncryptionScheme} (keyId: {meta.KeyId})"
                    });

                    await WriteJsonAsync(stream, 200, new { ok = true, key = meta });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/vault/delete")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var keyId = doc.RootElement.GetProperty("keyId").GetString() ?? "";
                    var deleted = VaultService.DeleteKey(keyId);
                    await WriteJsonAsync(stream, 200, new { ok = true, deleted });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/profile/save")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var r = doc.RootElement;
                    var dir = r.GetProperty("directory").GetString() ?? "";
                    var local = FirebaseInspector.InspectDirectory(dir);

                    var targets = new List<string>();
                    if (r.TryGetProperty("allowedTargets", out var at) && at.ValueKind == JsonValueKind.Array)
                    {
                        foreach (var item in at.EnumerateArray())
                        {
                            var s = item.GetString();
                            if (!string.IsNullOrWhiteSpace(s)) targets.Add(s);
                        }
                    }

                    var authMode = r.TryGetProperty("authMode", out var am) ? am.GetString() ?? "service_account" : "service_account";
                    var vaultKeyId = r.TryGetProperty("vaultKeyId", out var vk) ? vk.GetString() : null;
                    var rawPid = r.TryGetProperty("projectId", out var pid) ? pid.GetString() : null;
                    if (string.IsNullOrWhiteSpace(rawPid) && authMode == "service_account" && !string.IsNullOrWhiteSpace(vaultKeyId))
                    {
                        rawPid = VaultService.GetKeyMetadata(vaultKeyId)?.ProjectId;
                    }
                    if (string.IsNullOrWhiteSpace(rawPid))
                    {
                        rawPid = local.RcDefaultProject ?? local.EffectiveProject;
                    }
                    var finalProjectId = rawPid?.Trim();

                    var syncRc = r.TryGetProperty("syncFirebaserc", out var sr) && sr.GetBoolean();
                    if (syncRc && !string.IsNullOrWhiteSpace(finalProjectId) && Directory.Exists(dir))
                    {
                        WriteFirebasercDefault(dir, finalProjectId);
                        local = FirebaseInspector.InspectDirectory(dir);
                    }

                    var profile = new ProjectProfile
                    {
                        ClientName = r.TryGetProperty("clientName", out var cn) ? cn.GetString() ?? "" : "",
                        Directory = dir,
                        ProjectId = finalProjectId,
                        Mode = "authorized",
                        AuthMode = authMode,
                        VaultKeyId = vaultKeyId,
                        GoogleAccount = r.TryGetProperty("googleAccount", out var ga) ? ga.GetString() : null,
                        AllowedTargets = targets,
                        RequireNativeApproval = !r.TryGetProperty("requireNativeApproval", out var rna) || rna.GetBoolean(),
                        HostingSites = local.HostingSites,
                        Notes = r.TryGetProperty("notes", out var nt) ? nt.GetString() ?? "" : ""
                    };

                    var saved = RegistryService.UpsertProfile(profile);
                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "PROFILE_SAVED",
                        Actor = "ui",
                        ClientName = saved.ClientName,
                        Directory = saved.Directory,
                        ProjectId = saved.ProjectId,
                        Targets = saved.AllowedTargets,
                        Detail = $"authMode={saved.AuthMode}, popup={saved.RequireNativeApproval}"
                    });

                    await WriteJsonAsync(stream, 200, new { ok = true, profile = saved, report = GateVerifier.Verify(saved.Directory) });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/profile/quarantine")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var r = doc.RootElement;
                    var dir = r.GetProperty("directory").GetString() ?? "";
                    var notes = r.TryGetProperty("notes", out var n) ? n.GetString() ?? "" : "Quarantined obsolete directory";
                    var local = FirebaseInspector.InspectDirectory(dir);

                    var saved = RegistryService.UpsertProfile(new ProjectProfile
                    {
                        ClientName = Path.GetFileName(PathUtils.CanonicalDisplayPath(dir)),
                        Directory = dir,
                        ProjectId = local.EffectiveProject,
                        Mode = "quarantined",
                        HostingSites = local.HostingSites,
                        Notes = notes
                    });

                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "PROFILE_QUARANTINED",
                        Actor = "ui",
                        ClientName = saved.ClientName,
                        Directory = saved.Directory,
                        Detail = notes
                    });

                    await WriteJsonAsync(stream, 200, new { ok = true, profile = saved });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/profile/remove")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var dir = doc.RootElement.GetProperty("directory").GetString() ?? "";
                    var removed = RegistryService.RemoveByDirectory(dir);
                    await WriteJsonAsync(stream, 200, new { ok = true, removed });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/clean-trap")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var rawPath = doc.RootElement.GetProperty("path").GetString() ?? "";
                    var count = FirebaseInspector.RemoveOrphanActiveProject(rawPath);
                    RegistryService.AppendAudit(new AuditEntry
                    {
                        Action = "ORPHAN_TRAP_REMOVED",
                        Actor = "ui",
                        Directory = rawPath,
                        Detail = $"Removed {count} entry(s)"
                    });
                    await WriteJsonAsync(stream, 200, new { ok = true, removedCount = count });
                    return;
                }

                if (req.Method == "POST" && req.Path == "/api/simulate-deploy")
                {
                    using var doc = JsonDocument.Parse(req.Body);
                    var dir = doc.RootElement.GetProperty("directory").GetString() ?? "";
                    var target = doc.RootElement.TryGetProperty("target", out var t) ? t.GetString() : null;
                    var targets = string.IsNullOrWhiteSpace(target) ? Array.Empty<string>() : new[] { target };
                    var sim = SafeDeployer.Execute(dir, targets, dryRun: true, actor: "ui-simulation");
                    await WriteJsonAsync(stream, 200, new { ok = true, result = sim });
                    return;
                }

                await WriteJsonAsync(stream, 404, new { ok = false, error = "Not found" });
            }
            catch (Exception ex)
            {
                await WriteJsonAsync(stream, 500, new { ok = false, error = ex.Message });
            }
        }
    }

    private sealed record ParsedHttpRequest(string Method, string Path, Dictionary<string, string> Headers, string Body);

    private static async Task<ParsedHttpRequest?> ReadHttpRequestAsync(NetworkStream stream)
    {
        var buffer = new byte[8192];
        using var headerMem = new MemoryStream();
        var headerEndIdx = -1;

        while (headerEndIdx < 0 && headerMem.Length < 65536)
        {
            var read = await stream.ReadAsync(buffer);
            if (read <= 0) return null;
            headerMem.Write(buffer, 0, read);
            var span = headerMem.GetBuffer().AsSpan(0, (int)headerMem.Length);
            headerEndIdx = FindHeaderDelimiter(span);
        }

        if (headerEndIdx < 0) return null;

        var fullBuf = headerMem.GetBuffer();
        var headerText = Encoding.ASCII.GetString(fullBuf, 0, headerEndIdx);
        var lines = headerText.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        if (lines.Length == 0) return null;

        var reqLine = lines[0].Split(' ');
        if (reqLine.Length < 2) return null;
        var method = reqLine[0].ToUpperInvariant();
        var rawPath = reqLine[1].Split('?')[0];

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 1; i < lines.Length; i++)
        {
            var colon = lines[i].IndexOf(':');
            if (colon > 0)
            {
                headers[lines[i][..colon].Trim()] = lines[i][(colon + 1)..].Trim();
            }
        }

        var contentLength = headers.TryGetValue("Content-Length", out var clStr) && int.TryParse(clStr, out var cl) ? cl : 0;
        if (contentLength > 5 * 1024 * 1024) throw new InvalidOperationException("Payload too large.");

        var bodyStart = headerEndIdx + 4;
        var alreadyReadBody = (int)headerMem.Length - bodyStart;
        var bodyBytes = new byte[contentLength];
        if (alreadyReadBody > 0)
        {
            Buffer.BlockCopy(fullBuf, bodyStart, bodyBytes, 0, Math.Min(alreadyReadBody, contentLength));
        }

        var offset = Math.Min(alreadyReadBody, contentLength);
        while (offset < contentLength)
        {
            var r = await stream.ReadAsync(bodyBytes.AsMemory(offset, contentLength - offset));
            if (r <= 0) break;
            offset += r;
        }

        return new ParsedHttpRequest(method, rawPath, headers, Encoding.UTF8.GetString(bodyBytes, 0, offset));
    }

    private static int FindHeaderDelimiter(ReadOnlySpan<byte> data)
    {
        for (var i = 0; i <= data.Length - 4; i++)
        {
            if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static Task WriteJsonAsync(NetworkStream stream, int statusCode, object payload)
    {
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonDefaults.Options));
        return WriteResponseAsync(stream, statusCode, "application/json; charset=utf-8", bytes);
    }

    private static async Task WriteResponseAsync(NetworkStream stream, int statusCode, string contentType, byte[] body)
    {
        var statusText = statusCode switch
        {
            200 => "OK",
            400 => "Bad Request",
            403 => "Forbidden",
            404 => "Not Found",
            _ => "Internal Server Error"
        };

        var header =
            $"HTTP/1.1 {statusCode} {statusText}\r\n" +
            $"Content-Type: {contentType}\r\n" +
            $"Content-Length: {body.Length}\r\n" +
            "Cache-Control: no-store\r\n" +
            "Connection: close\r\n\r\n";

        var headerBytes = Encoding.ASCII.GetBytes(header);
        await stream.WriteAsync(headerBytes);
        await stream.WriteAsync(body);
        await stream.FlushAsync();
    }

    private static void WriteFirebasercDefault(string targetDir, string projectId)
    {
        var rcPath = Path.Combine(PathUtils.CanonicalDisplayPath(targetDir), ".firebaserc");
        System.Text.Json.Nodes.JsonObject rootObj;
        if (File.Exists(rcPath))
        {
            try
            {
                rootObj = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(rcPath, Encoding.UTF8)) as System.Text.Json.Nodes.JsonObject
                          ?? new System.Text.Json.Nodes.JsonObject();
            }
            catch
            {
                rootObj = new System.Text.Json.Nodes.JsonObject();
            }
        }
        else
        {
            rootObj = new System.Text.Json.Nodes.JsonObject();
        }

        if (rootObj["projects"] is not System.Text.Json.Nodes.JsonObject projs)
        {
            projs = new System.Text.Json.Nodes.JsonObject();
            rootObj["projects"] = projs;
        }
        projs["default"] = projectId;
        File.WriteAllText(rcPath, rootObj.ToJsonString(JsonDefaults.IndentedOptions) + "\n", Encoding.UTF8);
    }

    private static byte[] ReadEmbeddedAsset(string logicalName)
    {
        using var s = typeof(ControlServer).Assembly.GetManifestResourceStream(logicalName);
        if (s is null) return Array.Empty<byte>();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static void OpenUrlInDefaultBrowser(string url)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo("cmd", $"/c start \"\" \"{url}\"") { CreateNoWindow = true, UseShellExecute = false });
            else if (OperatingSystem.IsMacOS())
                Process.Start("open", url);
            else
                Process.Start("xdg-open", url);
        }
        catch { }
    }
}
