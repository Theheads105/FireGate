using System.Diagnostics;
using System.Runtime.InteropServices;

namespace FireGate.Security;

/// <summary>
/// Displays an out-of-band native OS confirmation dialog so AI agents cannot self-approve deployments from the terminal.
/// Default focused button is always NO / BLOCK.
/// </summary>
public static class NativeConfirmation
{
    private const uint MB_YESNO = 0x00000004;
    private const uint MB_ICONWARNING = 0x00000030;
    private const uint MB_DEFBUTTON2 = 0x00000100; // Default focus on NO
    private const uint MB_SYSTEMMODAL = 0x00001000;
    private const uint MB_SETFOREGROUND = 0x00010000;
    private const uint MB_TOPMOST = 0x00040000;
    private const int IDYES = 6;

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr hWnd, string lpText, string lpCaption, uint uType);

    public static bool RequestDeployApproval(
        string actor,
        string clientName,
        string projectId,
        string identity,
        string directory,
        IReadOnlyList<string> targets)
    {
        var targetList = targets.Count > 0 ? string.Join(", ", targets) : "(nessun filtro --only)";
        var message =
            $"RICHIESTA DI DEPLOY FIREBASE ({actor.ToUpperInvariant()})\n\n" +
            $"Cliente:    {clientName}\n" +
            $"Progetto:   {projectId}\n" +
            $"Identità:   {identity}\n" +
            $"Directory:  {directory}\n" +
            $"Bersagli:   {targetList}\n\n" +
            $"Confermi l'esecuzione effettiva del deploy?";

        var title = "FireGate · Conferma Pre-Operativa";

        if (OperatingSystem.IsWindows())
        {
            var flags = MB_YESNO | MB_ICONWARNING | MB_DEFBUTTON2 | MB_SYSTEMMODAL | MB_SETFOREGROUND | MB_TOPMOST;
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
}
