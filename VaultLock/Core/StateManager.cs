using System.Text.Json;
using System.Text.Json.Serialization;

namespace VaultLock.Core;

public sealed class VaultRegistry
{
    public int Version { get; set; } = 2;
    public string? MasterPasswordHash { get; set; }
    public string? MasterPasswordSalt { get; set; }
    public int MasterPasswordIterations { get; set; } = CryptoService.DefaultIterations;
    public DateTime? MasterPasswordUpdatedUtc { get; set; }
    public VaultSettings Settings { get; set; } = new();
    public List<LockedFolderRecord> LockedFolders { get; set; } = new();
}

public sealed class VaultSettings
{
    public bool DefaultAllowMasterPasswordOverride { get; set; } = true;
    public bool DefaultStealthHideStub { get; set; } = false;
    public bool OpenExplorerAfterDisableLock { get; set; } = true;
    public bool ShowLockToast { get; set; } = true;
}

public sealed class FolderPermissions
{
    /// <summary>
    /// When true, viewing contents blocks deleting, renaming, or adding files inside the Vault Viewer
    /// and applies a Write/Delete Deny rule during viewing.
    /// </summary>
    public bool ReadOnlyView { get; set; } = false;

    /// <summary>
    /// When true, the Master Password can also unlock/view this folder from Explorer in addition to its custom folder password.
    /// </summary>
    public bool AllowMasterPasswordOverride { get; set; } = true;

    /// <summary>
    /// When true, even the .vlock launcher item is hidden (Hidden + System) in Explorer; accessible from Dashboard.
    /// </summary>
    public bool StealthHideStub { get; set; } = false;
}

public sealed class LockedFolderRecord
{
    public string VaultId { get; set; } = Guid.NewGuid().ToString("N")[..12];

    /// <summary>
    /// Original user-facing folder path (e.g., C:\Users\Name\Documents\TaxReturns).
    /// Retained as 'Path' in JSON as well for backwards compatibility.
    /// </summary>
    public string Path { get; set; } = string.Empty;

    public string FolderName { get; set; } = string.Empty;

    /// <summary>
    /// Path to the hidden NTFS-ACL-protected backing directory when IsLockEnabled is true
    /// (e.g., C:\Users\Name\Documents\.vlk_a1b2c3d4e5f6).
    /// </summary>
    public string BackingVaultPath { get; set; } = string.Empty;

    /// <summary>
    /// Path to the Explorer double-clickable launcher item (e.g., C:\Users\Name\Documents\TaxReturns.vlock).
    /// </summary>
    public string StubFilePath { get; set; } = string.Empty;

    /// <summary>
    /// True when the folder is actively locked; false when lock is currently disabled (unlocked in place),
    /// while preserving the folder's custom password & permissions for effortless re-locking.
    /// </summary>
    public bool IsLockEnabled { get; set; } = true;

    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public DateTime LockedAtUtc { get; set; } = DateTime.UtcNow;
    public string OwnerSid { get; set; } = string.Empty;
    public int OriginalAttributes { get; set; } = (int)FileAttributes.Directory;

    /// <summary>
    /// Folder-specific PBKDF2-SHA256 password hash & salt.
    /// </summary>
    public string PasswordHash { get; set; } = string.Empty;
    public string PasswordSalt { get; set; } = string.Empty;
    public int Iterations { get; set; } = CryptoService.DefaultIterations;

    public FolderPermissions Permissions { get; set; } = new();
}

public sealed class VaultStubPointer
{
    public string VaultId { get; set; } = string.Empty;
    public string FolderName { get; set; } = string.Empty;
    public string OriginalPath { get; set; } = string.Empty;
    public string BackingVaultPath { get; set; } = string.Empty;
}

/// <summary>
/// Manages external VaultLock state, Master Password hash, per-folder custom PBKDF2 password hashes,
/// and per-folder permissions in %LocalAppData%\VaultLock\registry.json.
/// </summary>
public static class StateManager
{
    public const string StubExtension = ".vlock";
    private const string MutexName = @"Local\VaultLock_RegistryState_Mutex";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string DataDirectory
    {
        get
        {
            string? overrideDir = Environment.GetEnvironmentVariable("VAULTLOCK_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
            {
                return System.IO.Path.GetFullPath(overrideDir);
            }

            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return System.IO.Path.Combine(localAppData, "VaultLock");
        }
    }

    public static string InstallDirectory => System.IO.Path.Combine(DataDirectory, "bin");

    public static string InstalledExePath => System.IO.Path.Combine(InstallDirectory, "VaultLock.exe");

    public static string RegistryFilePath => System.IO.Path.Combine(DataDirectory, "registry.json");

    public static string NormalizePath(string rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return string.Empty;
        }

        string cleaned = rawPath.Trim().Trim('"').Trim();
        if (cleaned.EndsWith('"'))
        {
            cleaned = cleaned.TrimEnd('"');
        }

        string fullPath = System.IO.Path.GetFullPath(cleaned);
        string? root = System.IO.Path.GetPathRoot(fullPath);

        if (!string.IsNullOrEmpty(root) &&
            string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase))
        {
            return fullPath;
        }

        return fullPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
    }

    public static VaultRegistry Load() => ExecuteWithMutex(LoadInternal);

    public static bool HasMasterPassword()
    {
        VaultRegistry reg = Load();
        return !string.IsNullOrWhiteSpace(reg.MasterPasswordHash) &&
               !string.IsNullOrWhiteSpace(reg.MasterPasswordSalt);
    }

    public static void SetMasterPassword(string newMasterPassword)
    {
        var (hash, salt, iterations) = CryptoService.HashPassword(newMasterPassword);

        ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            reg.MasterPasswordHash = hash;
            reg.MasterPasswordSalt = salt;
            reg.MasterPasswordIterations = iterations;
            reg.MasterPasswordUpdatedUtc = DateTime.UtcNow;
            SaveInternal(reg);
            return true;
        });
    }

    public static bool VerifyMasterPassword(string candidatePassword)
    {
        VaultRegistry reg = Load();
        if (string.IsNullOrWhiteSpace(reg.MasterPasswordHash) ||
            string.IsNullOrWhiteSpace(reg.MasterPasswordSalt))
        {
            return false;
        }

        return CryptoService.VerifyPassword(
            candidatePassword,
            reg.MasterPasswordHash,
            reg.MasterPasswordSalt,
            reg.MasterPasswordIterations);
    }

    /// <summary>
    /// Verifies a password against a folder's custom PBKDF2 password hash,
    /// and (if allowed by the folder's permissions) against the Master Password.
    /// </summary>
    public static bool VerifyFolderPassword(LockedFolderRecord record, string candidatePassword, bool allowMasterOverride = true)
    {
        if (string.IsNullOrEmpty(candidatePassword))
        {
            return false;
        }

        // 1. Check the folder's own custom password
        if (!string.IsNullOrWhiteSpace(record.PasswordHash) &&
            !string.IsNullOrWhiteSpace(record.PasswordSalt) &&
            CryptoService.VerifyPassword(candidatePassword, record.PasswordHash, record.PasswordSalt, record.Iterations))
        {
            return true;
        }

        // 2. Check Master Password if permitted
        if (allowMasterOverride && record.Permissions.AllowMasterPasswordOverride)
        {
            return VerifyMasterPassword(candidatePassword);
        }

        return false;
    }

    /// <summary>
    /// Finds a managed folder record by its OriginalPath, StubFilePath (.vlock), BackingVaultPath, or VaultId.
    /// Also reads the .vlock pointer file if moved so moved stubs still resolve cleanly.
    /// </summary>
    public static LockedFolderRecord? FindRecord(string pathOrId)
    {
        if (string.IsNullOrWhiteSpace(pathOrId))
        {
            return null;
        }

        VaultRegistry reg = Load();

        // Direct VaultId lookup
        LockedFolderRecord? byId = reg.LockedFolders.FirstOrDefault(
            f => string.Equals(f.VaultId, pathOrId, StringComparison.OrdinalIgnoreCase));
        if (byId is not null)
        {
            return byId;
        }

        string normalized;
        try
        {
            normalized = NormalizePath(pathOrId);
        }
        catch
        {
            return null;
        }

        LockedFolderRecord? direct = reg.LockedFolders.FirstOrDefault(f =>
            string.Equals(NormalizePath(f.Path), normalized, StringComparison.OrdinalIgnoreCase) ||
            (!string.IsNullOrWhiteSpace(f.StubFilePath) &&
             string.Equals(NormalizePath(f.StubFilePath), normalized, StringComparison.OrdinalIgnoreCase)) ||
            (!string.IsNullOrWhiteSpace(f.BackingVaultPath) &&
             string.Equals(NormalizePath(f.BackingVaultPath), normalized, StringComparison.OrdinalIgnoreCase)));

        if (direct is not null)
        {
            return direct;
        }

        // If user clicked a .vlock stub file, inspect its VaultId pointer
        if (normalized.EndsWith(StubExtension, StringComparison.OrdinalIgnoreCase) && File.Exists(normalized))
        {
            VaultStubPointer? stub = TryReadStubFile(normalized);
            if (stub is not null && !string.IsNullOrWhiteSpace(stub.VaultId))
            {
                return reg.LockedFolders.FirstOrDefault(
                    f => string.Equals(f.VaultId, stub.VaultId, StringComparison.OrdinalIgnoreCase));
            }
        }

        return null;
    }

    public static VaultStubPointer? TryReadStubFile(string stubFilePath)
    {
        try
        {
            if (!File.Exists(stubFilePath))
            {
                return null;
            }

            string json = File.ReadAllText(stubFilePath);
            return JsonSerializer.Deserialize<VaultStubPointer>(json, JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    public static void WriteStubFile(string stubFilePath, VaultStubPointer pointer, bool stealthHidden)
    {
        if (File.Exists(stubFilePath))
        {
            try
            {
                AclLockEngine.UnlockStubFileAcl(stubFilePath);
                File.SetAttributes(stubFilePath, FileAttributes.Normal);
            }
            catch
            {
                // Ignore
            }
        }

        string json = JsonSerializer.Serialize(pointer, JsonOptions);
        File.WriteAllText(stubFilePath, json);

        try
        {
            FileAttributes attrs = FileAttributes.ReadOnly;
            if (stealthHidden)
            {
                attrs |= FileAttributes.Hidden | FileAttributes.System;
            }
            File.SetAttributes(stubFilePath, attrs);
            AclLockEngine.LockStubFileAcl(stubFilePath);
        }
        catch
        {
            // Ignore attribute/ACL errors
        }
    }

    public static IReadOnlyList<LockedFolderRecord> GetAllManagedFolders()
    {
        VaultRegistry reg = Load();
        return reg.LockedFolders
            .OrderByDescending(f => f.IsLockEnabled)
            .ThenByDescending(f => f.LockedAtUtc)
            .ToList();
    }

    public static LockedFolderRecord SaveOrUpdateFolderRecord(LockedFolderRecord updated)
    {
        return ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            int index = reg.LockedFolders.FindIndex(f =>
                string.Equals(f.VaultId, updated.VaultId, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(NormalizePath(f.Path), NormalizePath(updated.Path), StringComparison.OrdinalIgnoreCase));

            if (index >= 0)
            {
                reg.LockedFolders[index] = updated;
            }
            else
            {
                reg.LockedFolders.Add(updated);
            }

            SaveInternal(reg);
            return updated;
        });
    }

    public static void UpdateFolderPassword(string vaultId, string newPlaintextPassword)
    {
        var (hash, salt, iterations) = CryptoService.HashPassword(newPlaintextPassword);

        ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            LockedFolderRecord? folder = reg.LockedFolders.FirstOrDefault(
                f => string.Equals(f.VaultId, vaultId, StringComparison.OrdinalIgnoreCase));

            if (folder is null)
            {
                throw new InvalidOperationException("Folder record was not found in registry.json.");
            }

            folder.PasswordHash = hash;
            folder.PasswordSalt = salt;
            folder.Iterations = iterations;
            SaveInternal(reg);
            return true;
        });
    }

    public static void UpdateFolderPermissions(string vaultId, FolderPermissions permissions)
    {
        ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            LockedFolderRecord? folder = reg.LockedFolders.FirstOrDefault(
                f => string.Equals(f.VaultId, vaultId, StringComparison.OrdinalIgnoreCase));

            if (folder is not null)
            {
                folder.Permissions = permissions;
                SaveInternal(reg);
            }

            return true;
        });
    }

    public static bool RemoveFolderRecord(string vaultIdOrPath)
    {
        return ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            string norm = string.Empty;
            try { norm = NormalizePath(vaultIdOrPath); } catch { }

            int removed = reg.LockedFolders.RemoveAll(f =>
                string.Equals(f.VaultId, vaultIdOrPath, StringComparison.OrdinalIgnoreCase) ||
                (!string.IsNullOrEmpty(norm) &&
                 string.Equals(NormalizePath(f.Path), norm, StringComparison.OrdinalIgnoreCase)));

            if (removed > 0)
            {
                SaveInternal(reg);
                return true;
            }

            return false;
        });
    }

    public static VaultSettings GetSettings() => Load().Settings;

    public static void UpdateSettings(Action<VaultSettings> updateAction)
    {
        ExecuteWithMutex(() =>
        {
            VaultRegistry reg = LoadInternal();
            updateAction(reg.Settings);
            SaveInternal(reg);
            return true;
        });
    }

    private static VaultRegistry LoadInternal()
    {
        string path = RegistryFilePath;
        if (!File.Exists(path))
        {
            return new VaultRegistry();
        }

        try
        {
            string json = File.ReadAllText(path);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new VaultRegistry();
            }

            VaultRegistry? parsed = JsonSerializer.Deserialize<VaultRegistry>(json, JsonOptions);
            return parsed ?? new VaultRegistry();
        }
        catch
        {
            try
            {
                string backup = path + ".corrupt." + DateTime.UtcNow.ToString("yyyyMMddHHmmss");
                File.Copy(path, backup, overwrite: true);
            }
            catch
            {
                // Best effort backup
            }

            return new VaultRegistry();
        }
    }

    private static void SaveInternal(VaultRegistry registry)
    {
        Directory.CreateDirectory(DataDirectory);
        string targetPath = RegistryFilePath;
        string tempPath = targetPath + ".tmp";

        string json = JsonSerializer.Serialize(registry, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, targetPath, overwrite: true);
    }

    private static T ExecuteWithMutex<T>(Func<T> action)
    {
        using var mutex = new Mutex(false, MutexName);
        bool acquired = false;
        try
        {
            try
            {
                acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            }
            catch (AbandonedMutexException)
            {
                acquired = true;
            }

            return action();
        }
        finally
        {
            if (acquired)
            {
                mutex.ReleaseMutex();
            }
        }
    }
}
