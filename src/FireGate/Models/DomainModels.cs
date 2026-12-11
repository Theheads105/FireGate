using System.Text.Json.Serialization;

namespace FireGate.Models;

public sealed class RegistryStore
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("updatedAt")]
    public string? UpdatedAt { get; set; }

    [JsonPropertyName("globalRequireApproval")]
    public bool GlobalRequireApproval { get; set; } = true;

    /// <summary>
    /// Selected UI/CLI language code ("auto", "it", "en", "es", "fr", "de", "pt", "ja", "zh", or custom pack code).
    /// </summary>
    [JsonPropertyName("language")]
    public string Language { get; set; } = "auto";

    [JsonPropertyName("profiles")]
    public List<ProjectProfile> Profiles { get; set; } = new();

    [JsonPropertyName("accountLabels")]
    public Dictionary<string, string> AccountLabels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}

public sealed class ProjectProfile
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("clientName")]
    public string ClientName { get; set; } = "";

    [JsonPropertyName("directory")]
    public string Directory { get; set; } = "";

    [JsonPropertyName("projectId")]
    public string? ProjectId { get; set; }

    /// <summary>
    /// "authorized" or "quarantined"
    /// </summary>
    [JsonPropertyName("mode")]
    public string Mode { get; set; } = "authorized";

    /// <summary>
    /// "service_account" (recommended, DPAPI vault) or "oauth_account" (firebase-tools multi-account)
    /// </summary>
    [JsonPropertyName("authMode")]
    public string AuthMode { get; set; } = "service_account";

    /// <summary>
    /// Vault key ID when AuthMode == "service_account"
    /// </summary>
    [JsonPropertyName("vaultKeyId")]
    public string? VaultKeyId { get; set; }

    /// <summary>
    /// Google email when AuthMode == "oauth_account"
    /// </summary>
    [JsonPropertyName("googleAccount")]
    public string? GoogleAccount { get; set; }

    /// <summary>
    /// Explicit list of permitted Firebase deploy targets, e.g. ["functions", "firestore:rules"].
    /// Use ["*"] only when all targets (including hosting) are permitted.
    /// </summary>
    [JsonPropertyName("allowedTargets")]
    public List<string> AllowedTargets { get; set; } = new() { "functions", "firestore:rules" };

    /// <summary>
    /// When true, displays a native OS confirmation dialog before executing a real deploy.
    /// </summary>
    [JsonPropertyName("requireNativeApproval")]
    public bool RequireNativeApproval { get; set; } = true;

    [JsonPropertyName("hostingSites")]
    public List<string> HostingSites { get; set; } = new();

    [JsonPropertyName("notes")]
    public string Notes { get; set; } = "";

    [JsonPropertyName("createdAt")]
    public string CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");

    [JsonPropertyName("updatedAt")]
    public string UpdatedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}

public sealed class VaultStore
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("keys")]
    public List<VaultKeyRecord> Keys { get; set; } = new();
}

public sealed class VaultKeyRecord
{
    [JsonPropertyName("keyId")]
    public string KeyId { get; set; } = Guid.NewGuid().ToString("N");

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("projectId")]
    public string ProjectId { get; set; } = "";

    [JsonPropertyName("clientEmail")]
    public string ClientEmail { get; set; } = "";

    [JsonPropertyName("privateKeyId")]
    public string PrivateKeyId { get; set; } = "";

    /// <summary>
    /// "windows-dpapi" or "aes-256-gcm"
    /// </summary>
    [JsonPropertyName("encryptionScheme")]
    public string EncryptionScheme { get; set; } = "";

    /// <summary>
    /// Base64 ciphertext; private key never touches disk in plaintext inside vault.json.
    /// </summary>
    [JsonPropertyName("ciphertextBase64")]
    public string CiphertextBase64 { get; set; } = "";

    [JsonPropertyName("importedAt")]
    public string ImportedAt { get; set; } = DateTimeOffset.UtcNow.ToString("O");
}

public sealed class VaultKeyMetadata
{
    [JsonPropertyName("keyId")]
    public string KeyId { get; set; } = "";

    [JsonPropertyName("label")]
    public string Label { get; set; } = "";

    [JsonPropertyName("projectId")]
    public string ProjectId { get; set; } = "";

    [JsonPropertyName("clientEmail")]
    public string ClientEmail { get; set; } = "";

    [JsonPropertyName("privateKeyId")]
    public string PrivateKeyId { get; set; } = "";

    [JsonPropertyName("encryptionScheme")]
    public string EncryptionScheme { get; set; } = "";

    [JsonPropertyName("importedAt")]
    public string ImportedAt { get; set; } = "";
}

public sealed class VerificationAnomaly
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("check")]
    public string Check { get; set; } = "";

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";

    [JsonPropertyName("remediation")]
    public string Remediation { get; set; } = "";
}

public sealed class VerificationWarning
{
    [JsonPropertyName("code")]
    public string Code { get; set; } = "";

    [JsonPropertyName("message")]
    public string Message { get; set; } = "";
}

public sealed class CheckSection
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("details")]
    public List<string> Details { get; set; } = new();
}

public sealed class VerificationReport
{
    [JsonPropertyName("passed")]
    public bool Passed { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "SUSPENDED";

    [JsonPropertyName("officialMessage")]
    public string OfficialMessage { get; set; } = "";

    [JsonPropertyName("directory")]
    public string Directory { get; set; } = "";

    [JsonPropertyName("authenticatedIdentity")]
    public string AuthenticatedIdentity { get; set; } = "";

    [JsonPropertyName("identityMode")]
    public string IdentityMode { get; set; } = "";

    [JsonPropertyName("selectedProject")]
    public string? SelectedProject { get; set; }

    [JsonPropertyName("rcDefaultProject")]
    public string? RcDefaultProject { get; set; }

    [JsonPropertyName("requestedTargets")]
    public List<string> RequestedTargets { get; set; } = new();

    [JsonPropertyName("allowedTargets")]
    public List<string> AllowedTargets { get; set; } = new();

    [JsonPropertyName("publishTargetsSummary")]
    public List<string> PublishTargetsSummary { get; set; } = new();

    [JsonPropertyName("hostingSites")]
    public List<string> HostingSites { get; set; } = new();

    [JsonPropertyName("profile")]
    public ProjectProfile? Profile { get; set; }

    [JsonPropertyName("accountCheck")]
    public CheckSection AccountCheck { get; set; } = new();

    [JsonPropertyName("projectCheck")]
    public CheckSection ProjectCheck { get; set; } = new();

    [JsonPropertyName("directoryCheck")]
    public CheckSection DirectoryCheck { get; set; } = new();

    [JsonPropertyName("targetPolicyCheck")]
    public CheckSection TargetPolicyCheck { get; set; } = new();

    [JsonPropertyName("crossCheck")]
    public CheckSection CrossCheck { get; set; } = new();

    [JsonPropertyName("anomalies")]
    public List<VerificationAnomaly> Anomalies { get; set; } = new();

    [JsonPropertyName("warnings")]
    public List<VerificationWarning> Warnings { get; set; } = new();
}

public sealed class AuditEntry
{
    [JsonPropertyName("timestamp")]
    public string Timestamp { get; set; } = DateTimeOffset.UtcNow.ToString("O");

    [JsonPropertyName("action")]
    public string Action { get; set; } = "";

    [JsonPropertyName("actor")]
    public string Actor { get; set; } = "cli";

    [JsonPropertyName("clientName")]
    public string? ClientName { get; set; }

    [JsonPropertyName("directory")]
    public string? Directory { get; set; }

    [JsonPropertyName("identity")]
    public string? Identity { get; set; }

    [JsonPropertyName("projectId")]
    public string? ProjectId { get; set; }

    [JsonPropertyName("targets")]
    public List<string>? Targets { get; set; }

    [JsonPropertyName("anomalies")]
    public List<string>? Anomalies { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }
}
