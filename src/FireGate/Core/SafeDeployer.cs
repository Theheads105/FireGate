using System.Diagnostics;
using System.Text;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Core;

public sealed class DeployExecutionResult
{
    public bool Ok { get; set; }
    public bool Blocked { get; set; }
    public bool DryRun { get; set; }
    public int ExitCode { get; set; }
    public string? CommandPreview { get; set; }
    public string HumanOutput { get; set; } = "";
    public string Stdout { get; set; } = "";
    public string Stderr { get; set; } = "";
    public VerificationReport Report { get; set; } = new();
}

public static class SafeDeployer
{
    public static DeployExecutionResult Execute(
        string directory,
        IReadOnlyList<string>? onlyTargets,
        IReadOnlyList<string>? extraArgs = null,
        bool dryRun = false,
        string actor = "cli",
        bool captureOutput = false)
    {
        VaultService.SweepStaleEphemeralCredentials();

        var parsedTargets = GateVerifier.ParseTargets(onlyTargets);
        string? cliProjectOverride = null;

        // Inspect extraArgs to catch forbidden manual --project or --only overrides
        var sanitizedExtra = new List<string>();
        if (extraArgs is not null)
        {
            for (var i = 0; i < extraArgs.Count; i++)
            {
                var arg = extraArgs[i];
                if (arg is "--project" or "-P" && i + 1 < extraArgs.Count)
                {
                    cliProjectOverride = extraArgs[++i];
                    continue;
                }
                if (arg.StartsWith("--project=", StringComparison.Ordinal))
                {
                    cliProjectOverride = arg.Split('=', 2)[1];
                    continue;
                }
                if (arg == "--only" && i + 1 < extraArgs.Count)
                {
                    parsedTargets.AddRange(GateVerifier.ParseTargets(new[] { extraArgs[++i] }));
                    continue;
                }
                if (arg.StartsWith("--only=", StringComparison.Ordinal))
                {
                    parsedTargets.AddRange(GateVerifier.ParseTargets(new[] { arg.Split('=', 2)[1] }));
                    continue;
                }
                if (arg == "--account" && i + 1 < extraArgs.Count)
                {
                    i++;
                    continue;
                }
                if (arg.StartsWith("--account=", StringComparison.Ordinal) || arg.StartsWith("--token", StringComparison.Ordinal))
                {
                    continue;
                }
                sanitizedExtra.Add(arg);
            }
        }
        parsedTargets = parsedTargets.Distinct().ToList();

        var report = GateVerifier.Verify(
            directory,
            requestedOnlyTargets: parsedTargets,
            enforceTargetPolicy: true,
            cliRequestedProjectOverride: cliProjectOverride);

        if (!report.Passed || report.Profile is null)
        {
            RegistryService.AppendAudit(new AuditEntry
            {
                Action = "DEPLOY_BLOCKED",
                Actor = actor,
                ClientName = report.Profile?.ClientName,
                Directory = report.Directory,
                Identity = report.AuthenticatedIdentity,
                ProjectId = report.SelectedProject,
                Targets = parsedTargets,
                Anomalies = report.Anomalies.Select(a => a.Code).ToList(),
                Detail = GateVerifier.OfficialSuspensionQuote
            });

            return new DeployExecutionResult
            {
                Ok = false,
                Blocked = true,
                ExitCode = 2,
                Report = report,
                HumanOutput = GateVerifier.FormatHumanReport(report)
            };
        }

        var profile = report.Profile;
        var cliArgs = new List<string> { "deploy", "--project", profile.ProjectId! };
        if (parsedTargets.Count > 0)
        {
            cliArgs.Add("--only");
            cliArgs.Add(string.Join(",", parsedTargets));
        }
        if (profile.AuthMode == "oauth_account" && !string.IsNullOrWhiteSpace(profile.GoogleAccount))
        {
            cliArgs.Add("--account");
            cliArgs.Add(profile.GoogleAccount!);
        }
        cliArgs.AddRange(sanitizedExtra);

        var preview = $"firebase {string.Join(" ", cliArgs)}";

        if (dryRun)
        {
            RegistryService.AppendAudit(new AuditEntry
            {
                Action = "DEPLOY_DRY_RUN_VERIFIED",
                Actor = actor,
                ClientName = profile.ClientName,
                Directory = report.Directory,
                Identity = report.AuthenticatedIdentity,
                ProjectId = profile.ProjectId,
                Targets = parsedTargets,
                Detail = preview
            });

            return new DeployExecutionResult
            {
                Ok = true,
                Blocked = false,
                DryRun = true,
                ExitCode = 0,
                CommandPreview = preview,
                Report = report,
                HumanOutput = GateVerifier.FormatHumanReport(report) + $"\n[DRY-RUN] Comando autorizzato pronto:\n  {preview}\n"
            };
        }

        // Out-of-band Native OS Confirmation Dialog (holds MCP / CLI in pause until human clicks Yes!)
        var globalApproval = RegistryService.Load().GlobalRequireApproval;
        if (profile.RequireNativeApproval && globalApproval)
        {
            var targetsForPopup = parsedTargets.Count > 0 ? parsedTargets : report.PublishTargetsSummary;
            var approved = NativeConfirmation.RequestDeployApproval(
                actor: actor,
                clientName: profile.ClientName,
                projectId: profile.ProjectId!,
                identity: report.AuthenticatedIdentity,
                directory: report.Directory,
                targets: targetsForPopup);

            if (!approved)
            {
                RegistryService.AppendAudit(new AuditEntry
                {
                    Action = "DEPLOY_REJECTED_BY_HUMAN_POPUP",
                    Actor = actor,
                    ClientName = profile.ClientName,
                    Directory = report.Directory,
                    Identity = report.AuthenticatedIdentity,
                    ProjectId = profile.ProjectId,
                    Targets = parsedTargets,
                    Detail = "Operatore umano ha rifiutato il popup di conferma nativa."
                });

                return new DeployExecutionResult
                {
                    Ok = false,
                    Blocked = true,
                    ExitCode = 3,
                    CommandPreview = preview,
                    Report = report,
                    HumanOutput = "Operazione annullata dall'utente nella finestra di conferma nativa FireGate."
                };
            }
        }

        EphemeralCredentialLease? credLease = null;
        try
        {
            if (profile.AuthMode == "service_account")
            {
                credLease = VaultService.MaterializeEphemeralCredential(profile.VaultKeyId!);
            }

            ProcessStartInfo psi;
            if (OperatingSystem.IsWindows())
            {
                psi = new ProcessStartInfo("cmd.exe")
                {
                    WorkingDirectory = report.Directory,
                    UseShellExecute = false,
                    RedirectStandardOutput = captureOutput,
                    RedirectStandardError = captureOutput
                };
                psi.ArgumentList.Add("/d");
                psi.ArgumentList.Add("/s");
                psi.ArgumentList.Add("/c");
                psi.ArgumentList.Add("firebase " + string.Join(" ", cliArgs.Select(QuoteCmdArg)));
            }
            else
            {
                psi = new ProcessStartInfo("firebase")
                {
                    WorkingDirectory = report.Directory,
                    UseShellExecute = false,
                    RedirectStandardOutput = captureOutput,
                    RedirectStandardError = captureOutput
                };
                foreach (var a in cliArgs) psi.ArgumentList.Add(a);
            }

            psi.Environment["FIREGATE_AUTHORIZED"] = "1";
            if (credLease is not null)
            {
                // Isolate XDG_CONFIG_HOME so firebase-tools NEVER falls back to a signed-in human user!
                psi.Environment["XDG_CONFIG_HOME"] = VaultService.GetIsolatedXdgDir();
                psi.Environment["GOOGLE_APPLICATION_CREDENTIALS"] = credLease.FilePath;
                psi.Environment.Remove("FIREBASE_TOKEN");
            }

            var stdoutSb = new StringBuilder();
            var stderrSb = new StringBuilder();

            using var proc = Process.Start(psi)
                ?? throw new InvalidOperationException("Impossibile avviare il processo 'firebase'. Verifica che firebase-tools sia installato.");

            if (captureOutput)
            {
                proc.OutputDataReceived += (_, e) => { if (e.Data is not null) stdoutSb.AppendLine(e.Data); };
                proc.ErrorDataReceived += (_, e) => { if (e.Data is not null) stderrSb.AppendLine(e.Data); };
                proc.BeginOutputReadLine();
                proc.BeginErrorReadLine();
            }

            proc.WaitForExit();
            var code = proc.ExitCode;

            RegistryService.AppendAudit(new AuditEntry
            {
                Action = code == 0 ? "DEPLOY_SUCCESS" : "DEPLOY_FAILED",
                Actor = actor,
                ClientName = profile.ClientName,
                Directory = report.Directory,
                Identity = report.AuthenticatedIdentity,
                ProjectId = profile.ProjectId,
                Targets = parsedTargets,
                Detail = $"{preview} (exit {code})"
            });

            return new DeployExecutionResult
            {
                Ok = code == 0,
                Blocked = false,
                ExitCode = code,
                CommandPreview = preview,
                Report = report,
                Stdout = stdoutSb.ToString(),
                Stderr = stderrSb.ToString(),
                HumanOutput = GateVerifier.FormatHumanReport(report)
            };
        }
        finally
        {
            credLease?.Dispose();
        }
    }

    private static string QuoteCmdArg(string arg)
    {
        if (string.IsNullOrEmpty(arg)) return "\"\"";
        if (!arg.Any(c => char.IsWhiteSpace(c) || c is '"' or '&' or '|' or '<' or '>' or '^'))
            return arg;
        return "\"" + arg.Replace("\"", "\\\"") + "\"";
    }
}
