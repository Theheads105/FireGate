using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using FireGate.Core;
using FireGate.Models;

namespace FireGate.Security;

/// <summary>
/// Encrypts Firebase Service Account JSON credentials at rest.
/// - Windows: Native Win32 DPAPI (CryptProtectData / CryptUnprotectData in crypt32.dll) bound to CurrentUser + application entropy.
/// - macOS / Linux: AES-256-GCM bound to a 0600 user-only master key.
/// Zero third-party NuGet packages required.
/// </summary>
public static class VaultService
{
    private static readonly byte[] AppEntropy = Encoding.UTF8.GetBytes("FireGate.ServiceAccountVault.v1");

    public static string GetVaultPath() => Path.Combine(PathUtils.EnsureDataDir(), "vault.json");

    public static string GetRuntimeCredsDir()
    {
        var dir = Path.Combine(PathUtils.EnsureDataDir(), "runtime", "creds");
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
            RestrictDirectoryPermissions(dir);
        }
        return dir;
    }

    public static string GetIsolatedXdgDir()
    {
        var dir = Path.Combine(PathUtils.EnsureDataDir(), "runtime", "isolated-xdg");
        var cfgStore = Path.Combine(dir, "configstore");
        if (!Directory.Exists(cfgStore))
        {
            Directory.CreateDirectory(cfgStore);
        }
        return dir;
    }

    /// <summary>
    /// Sweeps and zeroes any leftover ephemeral credential files on startup in case of a prior power loss.
    /// </summary>
    public static void SweepStaleEphemeralCredentials()
    {
        try
        {
            var dir = Path.Combine(PathUtils.EnsureDataDir(), "runtime", "creds");
            if (!Directory.Exists(dir)) return;
            foreach (var file in Directory.GetFiles(dir, "*.json"))
            {
                SecureWipeAndDelete(file);
            }
        }
        catch
        {
            // Ignore sweep errors
        }
    }

    public static VaultStore LoadVault()
    {
        var path = GetVaultPath();
        if (!File.Exists(path)) return new VaultStore();
        var raw = File.ReadAllText(path, Encoding.UTF8);
        return JsonSerializer.Deserialize<VaultStore>(raw, JsonDefaults.Options) ?? new VaultStore();
    }

    private static void SaveVault(VaultStore store)
    {
        var path = GetVaultPath();
        var tmp = path + ".tmp";
        var json = JsonSerializer.Serialize(store, JsonDefaults.IndentedOptions);
        File.WriteAllText(tmp, json, Encoding.UTF8);
        File.Move(tmp, path, overwrite: true);
    }

    public static List<VaultKeyMetadata> ListKeyMetadata()
    {
        var store = LoadVault();
        return store.Keys.Select(ToMetadata).ToList();
    }

    public static VaultKeyMetadata? GetKeyMetadata(string? keyId)
    {
        if (string.IsNullOrWhiteSpace(keyId)) return null;
        var store = LoadVault();
        var found = store.Keys.FirstOrDefault(k => string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase));
        return found is null ? null : ToMetadata(found);
    }

    /// <summary>
    /// Validates a Firebase Service Account JSON string, encrypts it immediately, and stores only ciphertext + safe metadata.
    /// </summary>
    public static VaultKeyMetadata ImportServiceAccountJson(string rawServiceAccountJson, string? customLabel = null)
    {
        if (string.IsNullOrWhiteSpace(rawServiceAccountJson))
            throw new InvalidOperationException("Service Account JSON is empty.");

        using var doc = JsonDocument.Parse(rawServiceAccountJson);
        var root = doc.RootElement;

        var type = root.TryGetProperty("type", out var tProp) ? tProp.GetString() : null;
        var projectId = root.TryGetProperty("project_id", out var pProp) ? pProp.GetString() : null;
        var clientEmail = root.TryGetProperty("client_email", out var eProp) ? eProp.GetString() : null;
        var privateKey = root.TryGetProperty("private_key", out var kProp) ? kProp.GetString() : null;
        var privateKeyId = root.TryGetProperty("private_key_id", out var kidProp) ? kidProp.GetString() ?? "" : "";

        if (!string.Equals(type, "service_account", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid JSON: 'type' must be 'service_account'.");
        if (string.IsNullOrWhiteSpace(projectId))
            throw new InvalidOperationException("Invalid Service Account JSON: missing 'project_id'.");
        if (string.IsNullOrWhiteSpace(clientEmail))
            throw new InvalidOperationException("Invalid Service Account JSON: missing 'client_email'.");
        if (string.IsNullOrWhiteSpace(privateKey) || !privateKey.Contains("PRIVATE KEY"))
            throw new InvalidOperationException("Invalid Service Account JSON: missing PEM 'private_key'.");

        var plainBytes = Encoding.UTF8.GetBytes(rawServiceAccountJson);
        try
        {
            var (cipherBytes, scheme) = ProtectBytes(plainBytes);
            var store = LoadVault();

            // Replace existing key if same privateKeyId or same clientEmail + projectId
            var existingIdx = store.Keys.FindIndex(k =>
                (!string.IsNullOrEmpty(privateKeyId) && k.PrivateKeyId == privateKeyId) ||
                (string.Equals(k.ProjectId, projectId, StringComparison.OrdinalIgnoreCase) &&
                 string.Equals(k.ClientEmail, clientEmail, StringComparison.OrdinalIgnoreCase)));

            var record = new VaultKeyRecord
            {
                KeyId = existingIdx >= 0 ? store.Keys[existingIdx].KeyId : Guid.NewGuid().ToString("N")[..12],
                Label = string.IsNullOrWhiteSpace(customLabel) ? $"{projectId} ({clientEmail.Split('@')[0]})" : customLabel.Trim(),
                ProjectId = projectId.Trim(),
                ClientEmail = clientEmail.Trim(),
                PrivateKeyId = privateKeyId.Length > 8 ? privateKeyId[..8] : privateKeyId,
                EncryptionScheme = scheme,
                CiphertextBase64 = Convert.ToBase64String(cipherBytes),
                ImportedAt = DateTimeOffset.UtcNow.ToString("O")
            };

            if (existingIdx >= 0)
                store.Keys[existingIdx] = record;
            else
                store.Keys.Add(record);

            SaveVault(store);
            return ToMetadata(record);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public static bool DeleteKey(string keyId)
    {
        var store = LoadVault();
        var removed = store.Keys.RemoveAll(k => string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase));
        if (removed > 0)
        {
            SaveVault(store);
            return true;
        }
        return false;
    }

    /// <summary>
    /// Decrypts a vault key into a user-restricted ephemeral file ONLY for the duration of a single verified deploy,
    /// then cryptographically wipes and deletes the file on Dispose.
    /// </summary>
    public static EphemeralCredentialLease MaterializeEphemeralCredential(string keyId)
    {
        var store = LoadVault();
        var record = store.Keys.FirstOrDefault(k => string.Equals(k.KeyId, keyId, StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException($"Vault key '{keyId}' not found.");

        var cipherBytes = Convert.FromBase64String(record.CiphertextBase64);
        var plainBytes = UnprotectBytes(cipherBytes, record.EncryptionScheme);
        var filePath = Path.Combine(GetRuntimeCredsDir(), $"fg-{Guid.NewGuid():N}.json");

        try
        {
            using (var fs = new FileStream(filePath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(plainBytes, 0, plainBytes.Length);
                fs.Flush(flushToDisk: true);
            }
            RestrictFilePermissions(filePath);
            return new EphemeralCredentialLease(filePath, record.ProjectId, record.ClientEmail);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plainBytes);
        }
    }

    public static (byte[] CipherBytes, string Scheme) ProtectBytes(byte[] plaintext)
    {
        if (OperatingSystem.IsWindows())
        {
            return (DpapiProtect(plaintext, AppEntropy), "windows-dpapi");
        }
        return (AesGcmProtect(plaintext, AppEntropy), "aes-256-gcm");
    }

    public static byte[] UnprotectBytes(byte[] ciphertext, string scheme)
    {
        if (scheme == "windows-dpapi")
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("This vault entry was encrypted with Windows DPAPI and can only be decrypted on Windows.");
            return DpapiUnprotect(ciphertext, AppEntropy);
        }
        return AesGcmUnprotect(ciphertext, AppEntropy);
    }

    private static VaultKeyMetadata ToMetadata(VaultKeyRecord r) => new()
    {
        KeyId = r.KeyId,
        Label = r.Label,
        ProjectId = r.ProjectId,
        ClientEmail = r.ClientEmail,
        PrivateKeyId = r.PrivateKeyId,
        EncryptionScheme = r.EncryptionScheme,
        ImportedAt = r.ImportedAt
    };

    public static void SecureWipeAndDelete(string filePath)
    {
        try
        {
            if (!File.Exists(filePath)) return;
            var len = new FileInfo(filePath).Length;
            if (len > 0 && len < 1024 * 1024)
            {
                var zeros = new byte[len];
                File.WriteAllBytes(filePath, zeros);
            }
            File.Delete(filePath);
        }
        catch
        {
            try { File.Delete(filePath); } catch { }
        }
    }

    private static void RestrictDirectoryPermissions(string dirPath)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var dirInfo = new DirectoryInfo(dirPath);
                var security = dirInfo.GetAccessControl();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                var currentUser = WindowsIdentity.GetCurrent().User;
                if (currentUser is not null)
                {
                    security.AddAccessRule(new FileSystemAccessRule(
                        currentUser,
                        FileSystemRights.FullControl,
                        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                        PropagationFlags.None,
                        AccessControlType.Allow));
                    dirInfo.SetAccessControl(security);
                }
            }
            else
            {
                File.SetUnixFileMode(dirPath, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch
        {
            // Best-effort ACL tightening
        }
    }

    private static void RestrictFilePermissions(string filePath)
    {
        try
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(filePath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }
        }
        catch
        {
            // Best-effort
        }
    }

    // --- Native Windows DPAPI via crypt32.dll ---
    private const uint CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        ref DATA_BLOB pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        uint dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private static byte[] DpapiProtect(byte[] plaintext, byte[] entropy)
    {
        var inHandle = GCHandle.Alloc(plaintext, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DATA_BLOB { cbData = plaintext.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DATA_BLOB { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptProtectData(ref dataIn, "FireGate ServiceAccount", ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var dataOut))
            {
                throw new InvalidOperationException($"Windows DPAPI CryptProtectData failed (Win32 error {Marshal.GetLastWin32Error()}).");
            }
            try
            {
                var result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                if (dataOut.pbData != IntPtr.Zero) LocalFree(dataOut.pbData);
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }

    private static byte[] DpapiUnprotect(byte[] ciphertext, byte[] entropy)
    {
        var inHandle = GCHandle.Alloc(ciphertext, GCHandleType.Pinned);
        var entHandle = GCHandle.Alloc(entropy, GCHandleType.Pinned);
        try
        {
            var dataIn = new DATA_BLOB { cbData = ciphertext.Length, pbData = inHandle.AddrOfPinnedObject() };
            var entBlob = new DATA_BLOB { cbData = entropy.Length, pbData = entHandle.AddrOfPinnedObject() };
            if (!CryptUnprotectData(ref dataIn, IntPtr.Zero, ref entBlob, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out var dataOut))
            {
                throw new InvalidOperationException($"Windows DPAPI CryptUnprotectData failed (Win32 error {Marshal.GetLastWin32Error()}). Vault belongs to another Windows user or machine.");
            }
            try
            {
                var result = new byte[dataOut.cbData];
                Marshal.Copy(dataOut.pbData, result, 0, dataOut.cbData);
                return result;
            }
            finally
            {
                if (dataOut.pbData != IntPtr.Zero)
                {
                    unsafe
                    {
                        var span = new Span<byte>((void*)dataOut.pbData, dataOut.cbData);
                        CryptographicOperations.ZeroMemory(span);
                    }
                    LocalFree(dataOut.pbData);
                }
            }
        }
        finally
        {
            inHandle.Free();
            entHandle.Free();
        }
    }

    // --- Cross-platform AES-256-GCM fallback (macOS / Linux) ---
    private static byte[] GetOrCreateUnixMasterKey()
    {
        var keyPath = Path.Combine(PathUtils.EnsureDataDir(), ".master.key");
        if (File.Exists(keyPath))
        {
            return Convert.FromBase64String(File.ReadAllText(keyPath, Encoding.UTF8).Trim());
        }
        var key = RandomNumberGenerator.GetBytes(32);
        File.WriteAllText(keyPath, Convert.ToBase64String(key), Encoding.UTF8);
        if (!OperatingSystem.IsWindows())
        {
            try { File.SetUnixFileMode(keyPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); } catch { }
        }
        return key;
    }

    private static byte[] AesGcmProtect(byte[] plaintext, byte[] aad)
    {
        var key = GetOrCreateUnixMasterKey();
        try
        {
            var nonce = RandomNumberGenerator.GetBytes(12);
            var tag = new byte[16];
            var cipher = new byte[plaintext.Length];
            using var aes = new AesGcm(key, 16);
            aes.Encrypt(nonce, plaintext, cipher, tag, aad);

            var combined = new byte[12 + 16 + cipher.Length];
            Buffer.BlockCopy(nonce, 0, combined, 0, 12);
            Buffer.BlockCopy(tag, 0, combined, 12, 16);
            Buffer.BlockCopy(cipher, 0, combined, 28, cipher.Length);
            return combined;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    private static byte[] AesGcmUnprotect(byte[] combined, byte[] aad)
    {
        if (combined.Length < 28) throw new InvalidOperationException("Corrupted AES-GCM vault entry.");
        var key = GetOrCreateUnixMasterKey();
        try
        {
            var nonce = combined.AsSpan(0, 12);
            var tag = combined.AsSpan(12, 16);
            var cipher = combined.AsSpan(28);
            var plain = new byte[cipher.Length];
            using var aes = new AesGcm(key, 16);
            aes.Decrypt(nonce, cipher, tag, plain, aad);
            return plain;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }
}

public sealed class EphemeralCredentialLease : IDisposable
{
    public string FilePath { get; }
    public string ProjectId { get; }
    public string ClientEmail { get; }
    private bool _disposed;

    public EphemeralCredentialLease(string filePath, string projectId, string clientEmail)
    {
        FilePath = filePath;
        ProjectId = projectId;
        ClientEmail = clientEmail;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        VaultService.SecureWipeAndDelete(FilePath);
    }
}
