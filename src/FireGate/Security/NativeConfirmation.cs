using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using FireGate.Core;

namespace FireGate.Security;

public sealed class ApprovalIpcRequest
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Actor { get; set; } = "";
    public string ClientName { get; set; } = "";
    public string ProjectId { get; set; } = "";
    public string Identity { get; set; } = "";
    public string Directory { get; set; } = "";
    public List<string> Targets { get; set; } = new();
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}

public sealed class ApprovalIpcResponse
{
    public string Id { get; set; } = "";
    public bool Approved { get; set; }
}

/// <summary>
/// Displays an out-of-band confirmation dialog on the user's interactive desktop:
/// 1. Primary: Routes via IPC queue to the running `FireGate.exe` desktop/tray app so the dialog renders natively on WinSta0\Default even when `fbm` runs inside a hidden AI console.
/// 2. Fallback: Uses Win32 `MB_SERVICE_NOTIFICATION` (0x00200000) via `csrss.exe` so Windows renders the dialog on the visible interactive desktop even if `STARTUPINFO.wShowWindow == SW_HIDE`.
/// </summary>
public static class NativeConfirmation
{
    private const uint MB_YESNO = 0x00000004;
    private const uint MB_ICONWARNING = 0x00000030;
    private const uint MB_DEFBUTTON2 = 0x00000100; // Default focus on NO
    private const uint MB_SETFOREGROUND = 0x00010000;
    private const uint MB_TOPMOST = 0x00040000;
    private const uint MB_SERVICE_NOTIFICATION = 0x00200000; // Forces csrss.exe to display on visible desktop even from SW_HIDE subprocesses!
    private const int IDYES = 6;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    public static string GetApprovalsDir()
    {
        var dir = Path.Combine(PathUtils.EnsureDataDir(), "runtime", "approvals");
        if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
        return dir;
    }

    public static string GetGuiHeartbeatPath() =>
        Path.Combine(PathUtils.EnsureDataDir(), "runtime", "gui-heartbeat.txt");

    public static bool IsDesktopGuiAlive()
    {
        try
        {
            var hbPath = GetGuiHeartbeatPath();
            if (!File.Exists(hbPath)) return false;
            var raw = File.ReadAllText(hbPath, Encoding.UTF8).Trim();
            if (!long.TryParse(raw, out var unixMs)) return false;
            var ageMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - unixMs;
            return ageMs >= -5000 && ageMs <= 6000;
        }
        catch
        {
            return false;
        }
    }

    public static bool RequestPolicyChangeApproval(
        string actor,
        string operationSummary,
        string directory,
        string details)
    {
        var message =
            $"RICHIESTA MODIFICA POLICY DI SICUREZZA ({actor.ToUpperInvariant()})\n\n" +
            $"Operazione: {operationSummary}\n" +
            $"Directory:  {directory}\n" +
            $"Dettagli:   {details}\n\n" +
            $"Confermi questa modifica alle regole di protezione FireGate?";

        var title = "FireGate™ · Modifica Regole di Sicurezza";

        if (OperatingSystem.IsWindows())
        {
            if (IsDesktopGuiAlive())
            {
                var guiRes = TryRequestViaRunningGui(
                    actor: $"{actor} ({operationSummary})",
                    clientName: Path.GetFileName(directory),
                    projectId: operationSummary,
                    identity: details,
                    directory: directory,
                    targets: new[] { operationSummary });
                if (guiRes.HasValue) return guiRes.Value;
            }

            var flags = MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2 | MB_SETFOREGROUND | MB_TOPMOST | MB_SERVICE_NOTIFICATION;
            return MessageBoxW(IntPtr.Zero, message, title, flags) == IDYES;
        }

        if (OperatingSystem.IsMacOS())
        {
            var escaped = message.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var script = $"display dialog \"{escaped}\" with title \"{title}\" buttons {{\"Blocca\", \"Autorizza\"}} default button \"Blocca\" with icon caution";
            var psi = new ProcessStartInfo("osascript") { UseShellExecute = false, RedirectStandardOutput = true };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);
            using var p = Process.Start(psi);
            if (p is null) return false;
            var outText = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 && outText.Contains("Autorizza", StringComparison.Ordinal);
        }

        if (OperatingSystem.IsLinux())
        {
            try
            {
                var psi = new ProcessStartInfo("zenity") { UseShellExecute = false };
                psi.ArgumentList.Add("--question");
                psi.ArgumentList.Add($"--title={title}");
                psi.ArgumentList.Add($"--text={message}");
                using var p = Process.Start(psi);
                if (p is null) return false;
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    public static bool RequestDeployApproval(
        string actor,
        string clientName,
        string projectId,
        string identity,
        string directory,
        IReadOnlyList<string> targets)
    {
        if (OperatingSystem.IsWindows() && IsDesktopGuiAlive())
        {
            var guiRes = TryRequestViaRunningGui(actor, clientName, projectId, identity, directory, targets);
            if (guiRes.HasValue)
                return guiRes.Value;
        }

        var targetList = targets.Count > 0 ? string.Join(", ", targets) : "(nessun filtro --only)";
        var message =
            $"RICHIESTA DI DEPLOY FIREBASE ({actor.ToUpperInvariant()})\n\n" +
            $"Cliente:    {clientName}\n" +
            $"Progetto:   {projectId}\n" +
            $"Identità:   {identity}\n" +
            $"Directory:  {directory}\n" +
            $"Bersagli:   {targetList}\n\n" +
            $"Confermi l'esecuzione effettiva del deploy?";

        var title = "FireGate™ · Conferma Pre-Operativa";

        if (OperatingSystem.IsWindows())
        {
            var flags = MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2 | MB_SETFOREGROUND | MB_TOPMOST | MB_SERVICE_NOTIFICATION;
            var res = MessageBoxW(IntPtr.Zero, message, title, flags);
            return res == IDYES;
        }

        if (OperatingSystem.IsMacOS())
        {
            var escaped = message.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var script = $"display dialog \"{escaped}\" with title \"{title}\" buttons {{\"Blocca\", \"Autorizza\"}} default button \"Blocca\" with icon caution";
            var psi = new ProcessStartInfo("osascript") { UseShellExecute = false, RedirectStandardOutput = true };
            psi.ArgumentList.Add("-e");
            psi.ArgumentList.Add(script);
            using var p = Process.Start(psi);
            if (p is null) return false;
            var outText = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return p.ExitCode == 0 && outText.Contains("Autorizza", StringComparison.Ordinal);
        }

        if (OperatingSystem.IsLinux())
        {
            try
            {
                var psi = new ProcessStartInfo("zenity") { UseShellExecute = false };
                psi.ArgumentList.Add("--question");
                psi.ArgumentList.Add($"--title={title}");
                psi.ArgumentList.Add($"--text={message}");
                psi.ArgumentList.Add("--extra-button=Cancel");
                using var p = Process.Start(psi);
                if (p is null) return false;
                p.WaitForExit();
                return p.ExitCode == 0;
            }
            catch
            {
                return false;
            }
        }

        return false;
    }

    private static bool? TryRequestViaRunningGui(
        string actor,
        string clientName,
        string projectId,
        string identity,
        string directory,
        IReadOnlyList<string> targets)
    {
        var dir = GetApprovalsDir();
        var id = Guid.NewGuid().ToString("N");
        var reqTmp = Path.Combine(dir, $"req-{id}.tmp");
        var reqPath = Path.Combine(dir, $"req-{id}.json");
        var respPath = Path.Combine(dir, $"resp-{id}.json");

        try
        {
            var payload = new ApprovalIpcRequest
            {
                Id = id,
                Actor = actor,
                ClientName = clientName,
                ProjectId = projectId,
                Identity = identity,
                Directory = directory,
                Targets = targets.ToList()
            };
            File.WriteAllText(reqTmp, JsonSerializer.Serialize(payload, JsonDefaults.IndentedOptions), Encoding.UTF8);
            File.Move(reqTmp, reqPath, overwrite: true);

            // Wait up to 5 minutes for user click in FireGate.exe (abort early if GUI closes)
            var deadline = DateTime.UtcNow.AddMinutes(5);
            while (DateTime.UtcNow < deadline)
            {
                if (File.Exists(respPath))
                {
                    Thread.Sleep(30);
                    var raw = File.ReadAllText(respPath, Encoding.UTF8);
                    var resp = JsonSerializer.Deserialize<ApprovalIpcResponse>(raw, JsonDefaults.Options);
                    try { File.Delete(respPath); } catch { }
                    return resp?.Approved ?? false;
                }

                if (!IsDesktopGuiAlive() && !File.Exists(reqPath))
                {
                    return null;
                }

                Thread.Sleep(200);
            }
            return false;
        }
        catch
        {
            return null;
        }
        finally
        {
            try { if (File.Exists(reqTmp)) File.Delete(reqTmp); } catch { }
            try { if (File.Exists(reqPath)) File.Delete(reqPath); } catch { }
        }
    }
}
