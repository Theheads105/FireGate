using System.Text;
using System.Text.RegularExpressions;
using FireGate.Models;
using FireGate.Security;

namespace FireGate.Core;

public static class GateVerifier
{
    public const string OfficialSuspensionQuote =
        "«Il deploy è stato sospeso per evitare che il programmatore pubblichi nuovamente nel posto sbagliato.»";

    /// <summary>
    /// Runs all mandatory checks:
    /// 1. Identity (DPAPI Vault Service Account or OAuth Account)
    /// 2. Firebase Project (.firebaserc, split-brain check, parent traps)
    /// 3. Local Directory (firebase.json, artifacts, quarantine status)
    /// 4. Target Policy (`allowed_targets`, e.g. blocking `hosting` or missing `--only` when restricted)
    /// 5. 3-Way Cross-Verification (Identity <-> Project <-> Directory)
    /// </summary>
    public static VerificationReport Verify(
        string targetDirectory,
        IReadOnlyList<string>? requestedOnlyTargets = null,
        bool enforceTargetPolicy = false,
        string? cliRequestedProjectOverride = null)
    {
        var store = RegistryService.Load();
        var local = FirebaseInspector.InspectDirectory(targetDirectory);
        var profile = RegistryService.FindByDirectory(local.Directory, store);
        var normalizedTargets = ParseTargets(requestedOnlyTargets);

        var report = new VerificationReport
        {
            Directory = local.Directory,
            SelectedProject = local.EffectiveProject,
            RcDefaultProject = local.RcDefaultProject,
            RequestedTargets = normalizedTargets,
            AllowedTargets = profile?.AllowedTargets ?? new List<string>(),
            PublishTargetsSummary = local.TargetsSummary,
            HostingSites = local.HostingSites,
            Profile = profile,
            AccountCheck = new CheckSection { Ok = true },
            ProjectCheck = new CheckSection { Ok = true },
            DirectoryCheck = new CheckSection { Ok = true },
            TargetPolicyCheck = new CheckSection { Ok = true },
            CrossCheck = new CheckSection { Ok = true }
        };

        // --- 1. IDENTITY CHECK ---
        VaultKeyMetadata? boundKey = null;
        if (profile is not null && profile.Mode == "authorized" && profile.AuthMode == "service_account")
        {
            report.IdentityMode = "service_account";
            boundKey = VaultService.GetKeyMetadata(profile.VaultKeyId);
            if (boundKey is null)
            {
                report.AccountCheck.Ok = false;
                report.AuthenticatedIdentity = "CHIAVE SERVICE ACCOUNT MANCANTE NEL VAULT";
                report.Anomalies.Add(new VerificationAnomaly
                {
                    Code = "VAULT_KEY_MISSING",
                    Check = "account",
                    Message = $"Il profilo richiede la chiave Vault '{profile.VaultKeyId ?? "(vuota)"}', che non è presente nella cassaforte DPAPI.",
                    Remediation = "Carica il file JSON del Service Account per questo progetto nel pannello FireGate ('fbm ui')."
                });
            }
            else
            {
                report.AuthenticatedIdentity = $"{boundKey.ClientEmail} [Vault DPAPI: {boundKey.ProjectId}]";
                report.AccountCheck.Details.Add($"Service Account cifrato pronto: {boundKey.ClientEmail}");
            }
        }
        else
        {
            report.IdentityMode = "oauth_account";
            if (string.IsNullOrWhiteSpace(local.EffectiveOAuthEmail))
            {
                report.AccountCheck.Ok = false;
                report.AuthenticatedIdentity = "NESSUN ACCOUNT AUTENTICATO";
                report.Anomalies.Add(new VerificationAnomaly
                {
                    Code = "AUTH_MISSING",
                    Check = "account",
                    Message = "Nessun Service Account nel Vault per questa cartella e nessun account OAuth attivo in Firebase CLI.",
                    Remediation = "Associa un file Service Account JSON nel pannello FireGate ('fbm ui') per operare senza browser."
                });
            }
            else
            {
                report.AuthenticatedIdentity = local.EffectiveOAuthEmail;
                report.AccountCheck.Details.Add($"Account OAuth rilevato: {local.EffectiveOAuthEmail}");
            }
        }

        // --- 2. FIREBASE PROJECT CHECK ---
        if (!string.IsNullOrWhiteSpace(local.FirebasercError))
        {
            report.ProjectCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "FIREBASERC_INVALID",
                Check = "project",
                Message = $".firebaserc non valido: {local.FirebasercError}",
                Remediation = "Correggi la sintassi JSON del file .firebaserc."
            });
        }
        else if (!local.HasFirebaserc || string.IsNullOrWhiteSpace(local.RcDefaultProject))
        {
            report.ProjectCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "FIREBASERC_MISSING",
                Check = "project",
                Message = "File .firebaserc assente o privo di 'projects.default' nella directory corrente.",
                Remediation = "Controlla di trovarti nella root giusta del progetto Firebase."
            });
        }
        else
        {
            report.ProjectCheck.Details.Add($".firebaserc dichiara '{local.RcDefaultProject}'");
        }

        if (local.HasProjectSplitBrain)
        {
            report.ProjectCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "PROJECT_SPLIT_BRAIN",
                Check = "project",
                Message = $"Disallineamento critico: .firebaserc dichiara '{local.RcDefaultProject}', ma firebase-tools ha salvato '{string.Join(", ", local.ActiveProjectMatches)}' in activeProjects!",
                Remediation = "Usa un profilo Service Account isolato oppure riallinea .firebaserc e activeProjects."
            });
        }

        if (!string.IsNullOrWhiteSpace(cliRequestedProjectOverride) &&
            !string.IsNullOrWhiteSpace(local.EffectiveProject) &&
            !string.Equals(cliRequestedProjectOverride, local.EffectiveProject, StringComparison.Ordinal))
        {
            report.ProjectCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "PROJECT_FLAG_MISMATCH",
                Check = "project",
                Message = $"Tentativo di forzare --project '{cliRequestedProjectOverride}' su una directory configurata per '{local.EffectiveProject}'.",
                Remediation = "Rimuovi il flag --project discordante."
            });
        }

        foreach (var trap in local.ParentTraps)
        {
            report.Warnings.Add(new VerificationWarning
            {
                Code = "PARENT_DIR_TRAP",
                Message = trap
            });
        }

        // --- 3. LOCAL DIRECTORY CHECK ---
        if (!local.Exists)
        {
            report.DirectoryCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "DIR_NOT_FOUND",
                Check = "directory",
                Message = $"La cartella '{local.Directory}' non esiste.",
                Remediation = "Verifica il percorso locale."
            });
        }
        else if (!local.HasFirebaseJson)
        {
            report.DirectoryCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "FIREBASE_JSON_MISSING",
                Check = "directory",
                Message = "File firebase.json assente in questa cartella.",
                Remediation = "Posizionati nella directory radice del progetto Firebase."
            });
        }
        else if (!string.IsNullOrWhiteSpace(local.FirebaseJsonError))
        {
            report.DirectoryCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "FIREBASE_JSON_INVALID",
                Check = "directory",
                Message = $"firebase.json corrotto: {local.FirebaseJsonError}",
                Remediation = "Correggi firebase.json."
            });
        }
        else
        {
            report.DirectoryCheck.Details.Add(string.Join(" | ", local.TargetsSummary));
        }

        // Only fail missing artifacts if they belong to targets that might be deployed
        if (local.MissingArtifactPaths.Count > 0)
        {
            foreach (var missing in local.MissingArtifactPaths)
            {
                var targetPrefix = missing.Split(' ')[0];
                var relevant = normalizedTargets.Count == 0 || normalizedTargets.Any(t => TargetMatchesRule(t, targetPrefix));
                if (relevant)
                {
                    report.DirectoryCheck.Ok = false;
                    report.Anomalies.Add(new VerificationAnomaly
                    {
                        Code = "MISSING_BUILD_ARTIFACT",
                        Check = "directory",
                        Message = $"Cartella o file di pubblicazione mancante: {missing}",
                        Remediation = "Esegui prima la build del progetto o controlla firebase.json."
                    });
                }
            }
        }

        if (Regex.IsMatch(local.Directory, @"(^|[\\/._-])(old|backup|bak|archive|archivio|originale|deprecated|temp|tmp)([\\/._-]|$)", RegexOptions.IgnoreCase))
        {
            report.Warnings.Add(new VerificationWarning
            {
                Code = "SUSPICIOUS_BACKUP_DIR",
                Message = $"Il percorso '{local.Directory}' sembra una copia vecchia o di backup!"
            });
        }

        // Hosting site collision check across authorized profiles
        if (local.HostingSites.Count > 0)
        {
            var curNorm = PathUtils.NormalizeKey(local.Directory);
            foreach (var site in local.HostingSites)
            {
                var collisions = store.Profiles
                    .Where(p => p.Mode == "authorized" &&
                                PathUtils.NormalizeKey(p.Directory) != curNorm &&
                                p.HostingSites.Contains(site, StringComparer.OrdinalIgnoreCase))
                    .Select(p => p.Directory)
                    .ToList();

                if (collisions.Count > 0)
                {
                    report.Warnings.Add(new VerificationWarning
                    {
                        Code = "HOSTING_SITE_COLLISION",
                        Message = $"Il sito Hosting '{site}' è condiviso anche con: {string.Join(", ", collisions)}"
                    });
                }
            }
        }

        // --- 4 & 5. CROSS-VERIFICATION & TARGET POLICY ---
        if (profile is null)
        {
            report.CrossCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "UNREGISTERED_ENVIRONMENT",
                Check = "cross_check",
                Message = "Questa directory non è ancora registrata e autorizzata in FireGate.",
                Remediation = "Apri 'fbm ui' per caricare il Service Account del progetto e definire gli allowed_targets."
            });
        }
        else if (profile.Mode == "pending_json")
        {
            report.CrossCheck.Ok = false;
            report.AccountCheck.Ok = false;
            report.AuthenticatedIdentity = "IN ATTESA DI FILE JSON FIREBASE";
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "PENDING_SERVICE_ACCOUNT_JSON",
                Check = "account",
                Message = $"Il progetto '{profile.ClientName}' è inizializzato ma manca ancora il file .json di Firebase.",
                Remediation = "Apri FireGate.exe e clicca sulla riga del progetto (o trascinaci sopra il file .json scaricato da Firebase)."
            });
        }
        else if (profile.Mode == "quarantined")
        {
            report.CrossCheck.Ok = false;
            report.DirectoryCheck.Ok = false;
            report.Anomalies.Add(new VerificationAnomaly
            {
                Code = "DIRECTORY_QUARANTINED",
                Check = "cross_check",
                Message = $"CARTELLA IN QUARANTENA ({profile.ClientName}): qualsiasi deploy da qui è vietato permanentemente. {profile.Notes}".Trim(),
                Remediation = "Spostati nella directory attiva ufficiale del progetto."
            });
        }
        else
        {
            // Profile is authorized: verify 3-way match!
            if (!string.Equals(local.RcDefaultProject, profile.ProjectId, StringComparison.Ordinal))
            {
                report.CrossCheck.Ok = false;
                report.ProjectCheck.Ok = false;
                report.Anomalies.Add(new VerificationAnomaly
                {
                    Code = "PROJECT_DIRECTORY_MISMATCH",
                    Check = "cross_check",
                    Message = $"Il progetto locale in .firebaserc ('{local.RcDefaultProject ?? "nessuno"}') NON corrisponde al progetto autorizzato per '{profile.ClientName}' ('{profile.ProjectId}').",
                    Remediation = $"Controlla .firebaserc (atteso '{profile.ProjectId}')."
                });
            }

            if (profile.AuthMode == "service_account")
            {
                if (boundKey is not null && !string.Equals(boundKey.ProjectId, profile.ProjectId, StringComparison.Ordinal))
                {
                    report.CrossCheck.Ok = false;
                    report.AccountCheck.Ok = false;
                    report.Anomalies.Add(new VerificationAnomaly
                    {
                        Code = "SERVICE_ACCOUNT_PROJECT_MISMATCH",
                        Check = "cross_check",
                        Message = $"ANOMALIA CRITICA: il Service Account associato appartiene al progetto '{boundKey.ProjectId}', mentre la cartella punta a '{profile.ProjectId}'!",
                        Remediation = "Associa il file Service Account JSON appartenente allo stesso progetto."
                    });
                }
            }
            else
            {
                if (string.IsNullOrWhiteSpace(local.EffectiveOAuthEmail) ||
                    !string.Equals(local.EffectiveOAuthEmail, profile.GoogleAccount, StringComparison.OrdinalIgnoreCase))
                {
                    report.CrossCheck.Ok = false;
                    report.AccountCheck.Ok = false;
                    report.Anomalies.Add(new VerificationAnomaly
                    {
                        Code = "ACCOUNT_PROJECT_MISMATCH",
                        Check = "cross_check",
                        Message = $"Account OAuth attivo ('{local.EffectiveOAuthEmail ?? "nessuno"}') diverso dall'account autorizzato per '{profile.ClientName}' ('{profile.GoogleAccount}').",
                        Remediation = "Passa al Service Account nel Vault DPAPI oppure cambia account OAuth."
                    });
                }
            }

            // Target Policy Check (`allowed_targets`)
            var allowsWildcard = profile.AllowedTargets.Contains("*", StringComparer.OrdinalIgnoreCase);
            if (enforceTargetPolicy || normalizedTargets.Count > 0)
            {
                if (normalizedTargets.Count == 0 && !allowsWildcard)
                {
                    report.TargetPolicyCheck.Ok = false;
                    report.Anomalies.Add(new VerificationAnomaly
                    {
                        Code = "UNSPECIFIED_TARGET_BLOCKED",
                        Check = "target_policy",
                        Message = $"Deploy senza '--only' bloccato! Senza filtro pubblicherebbe anche Hosting o altri servizi. Target consentiti per '{profile.ClientName}': [{string.Join(", ", profile.AllowedTargets)}].",
                        Remediation = $"Specifica esplicitamente --only {string.Join(",", profile.AllowedTargets)}"
                    });
                }
                else if (!allowsWildcard)
                {
                    foreach (var reqTarget in normalizedTargets)
                    {
                        var permitted = profile.AllowedTargets.Any(rule => TargetMatchesRule(reqTarget, rule));
                        if (!permitted)
                        {
                            report.TargetPolicyCheck.Ok = false;
                            report.Anomalies.Add(new VerificationAnomaly
                            {
                                Code = "TARGET_FORBIDDEN_BY_POLICY",
                                Check = "target_policy",
                                Message = $"Il bersaglio '--only {reqTarget}' è VIETATO per '{profile.ClientName}'. Consentiti esclusivamente: [{string.Join(", ", profile.AllowedTargets)}].",
                                Remediation = "Rimuovi il target vietato o aggiorna consapevolmente la policy dal pannello FireGate."
                            });
                        }
                    }
                }
            }

            if (report.CrossCheck.Ok && report.TargetPolicyCheck.Ok)
            {
                report.CrossCheck.Details.Add($"Triade verificata per '{profile.ClientName}' ({profile.ProjectId})");
            }
        }

        report.Passed =
            report.AccountCheck.Ok &&
            report.ProjectCheck.Ok &&
            report.DirectoryCheck.Ok &&
            report.TargetPolicyCheck.Ok &&
            report.CrossCheck.Ok &&
            report.Anomalies.Count == 0;

        report.Status = report.Passed ? "VERIFIED" : "SUSPENDED";
        report.OfficialMessage = report.Passed
            ? "Ambiente verificato. Identità, progetto, directory e policy target coincidono."
            : OfficialSuspensionQuote;

        return report;
    }

    public static List<string> ParseTargets(IReadOnlyList<string>? raw)
    {
        if (raw is null || raw.Count == 0) return new List<string>();
        return raw
            .SelectMany(x => x.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(x => x.ToLowerInvariant())
            .Distinct()
            .ToList();
    }

    /// <summary>
    /// Checks whether a requested Firebase target (e.g. "hosting", "hosting:siteA", "firestore:rules", "functions:myFn")
    /// is permitted by an allowed_targets rule (e.g. "functions", "firestore:rules", "*").
    /// Note: rule "firestore:rules" allows "firestore:rules", NOT broad "firestore" (which would also deploy indexes).
    /// Rule "functions" allows "functions" and "functions:myFn".
    /// </summary>
    public static bool TargetMatchesRule(string requestedTarget, string allowedRule)
    {
        if (allowedRule == "*") return true;
        if (string.Equals(requestedTarget, allowedRule, StringComparison.OrdinalIgnoreCase)) return true;
        if (requestedTarget.StartsWith(allowedRule + ":", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    public static string FormatHumanReport(VerificationReport r)
    {
        var sb = new StringBuilder();
        var bar = new string('═', 68);
        var thin = new string('─', 68);

        if (!r.Passed)
        {
            sb.AppendLine(bar);
            sb.AppendLine("VERIFICA PRE-OPERATIVA");
            sb.AppendLine("Anomalia");
            sb.AppendLine();
            sb.AppendLine("ACCOUNT AUTENTICATO");
            sb.AppendLine($"  {r.AuthenticatedIdentity}");
            sb.AppendLine();
            sb.AppendLine("PROGETTO SELEZIONATO");
            sb.AppendLine($"  {r.SelectedProject ?? "NESSUN PROGETTO RILEVATO"}");
            if (r.Profile?.ProjectId is not null && r.Profile.Mode == "authorized")
                sb.AppendLine($"  (Atteso per {r.Profile.ClientName}: {r.Profile.ProjectId})");
            sb.AppendLine();
            sb.AppendLine("DIRECTORY LOCALE");
            sb.AppendLine($"  {r.Directory}");
            if (r.PublishTargetsSummary.Count > 0)
                sb.AppendLine($"  Bersagli rilevati: {string.Join(" | ", r.PublishTargetsSummary)}");
            if (r.AllowedTargets.Count > 0)
                sb.AppendLine($"  Target consentiti: [{string.Join(", ", r.AllowedTargets)}]");
            sb.AppendLine();
            sb.AppendLine("CORRISPONDENZA NON VERIFICATA");
            sb.AppendLine();
            sb.AppendLine("Operazione sospesa. Prima di procedere, verificare l'identità dell'ambiente.");
            sb.AppendLine();
            sb.AppendLine(OfficialSuspensionQuote);
            sb.AppendLine(thin);
            sb.AppendLine("Anomalie bloccanti:");
            foreach (var a in r.Anomalies)
            {
                sb.AppendLine($"  [X] ({a.Code}) {a.Message}");
                if (!string.IsNullOrWhiteSpace(a.Remediation))
                    sb.AppendLine($"      -> Rimedio: {a.Remediation}");
            }
            if (r.Warnings.Count > 0)
            {
                sb.AppendLine(thin);
                foreach (var w in r.Warnings)
                    sb.AppendLine($"  [!] {w.Message}");
            }
            sb.Append(bar);
            return sb.ToString();
        }

        sb.AppendLine(bar);
        sb.AppendLine("VERIFICA PRE-OPERATIVA: CONFORME [OK]");
        sb.AppendLine(thin);
        sb.AppendLine($"  1. Identità         : [OK] {r.AuthenticatedIdentity}");
        sb.AppendLine($"  2. Progetto Firebase: [OK] {r.SelectedProject} ({r.Profile?.ClientName})");
        sb.AppendLine($"  3. Directory Locale : [OK] {r.Directory}");
        sb.AppendLine($"  4. Policy Target    : [OK] Consentiti [{string.Join(", ", r.AllowedTargets)}]");
        if (r.RequestedTargets.Count > 0)
            sb.AppendLine($"     Richiesti ora    : --only {string.Join(",", r.RequestedTargets)}");
        if (r.Warnings.Count > 0)
        {
            sb.AppendLine(thin);
            foreach (var w in r.Warnings)
                sb.AppendLine($"  [!] Avviso: {w.Message}");
        }
        sb.Append(bar);
        return sb.ToString();
    }
}
