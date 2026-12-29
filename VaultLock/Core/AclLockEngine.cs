using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace VaultLock.Core;

public enum FolderLockState
{
    Missing,
    Unlocked,
    Locked
}

/// <summary>
/// Dual-layer sub-50ms NTFS ACL + Shell Stub (.vlock) locking engine.
/// Protects backing directories with explicit NTFS Deny ACLs + Hidden/System attributes
/// while placing a zero-secret .vlock shell item so double-clicking in Explorer prompts for the password.
/// </summary>
public static class AclLockEngine
{
    /// <summary>
    /// Blocks all data read/write/traverse/delete access while preserving ReadPermissions | ChangePermissions
    /// so VaultLock can unlock cleanly without Administrator / UAC elevation.
    /// </summary>
    public const FileSystemRights VaultDenyRights =
        FileSystemRights.ReadData |
        FileSystemRights.WriteData |
        FileSystemRights.AppendData |
        FileSystemRights.ExecuteFile |
        FileSystemRights.DeleteSubdirectoriesAndFiles |
        FileSystemRights.Delete |
        FileSystemRights.ReadAttributes |
        FileSystemRights.ReadExtendedAttributes;

    /// <summary>
    /// Enforces Read-Only viewing when FolderPermissions.ReadOnlyView is enabled.
    /// </summary>
    public const FileSystemRights ReadOnlyWriteDenyRights =
        FileSystemRights.WriteData |
        FileSystemRights.AppendData |
        FileSystemRights.DeleteSubdirectoriesAndFiles |
        FileSystemRights.Delete;

    /// <summary>
    /// Blocks copying, modifying, and deleting the .vlock launcher stub while preserving
    /// ExecuteFile (for VaultGuardService move/rename pinning) and ReadAttributes (for Explorer double-click).
    /// </summary>
    public const FileSystemRights StubDenyRights =
        FileSystemRights.ReadData |
        FileSystemRights.WriteData |
        FileSystemRights.AppendData |
        FileSystemRights.WriteAttributes |
        FileSystemRights.WriteExtendedAttributes |
        FileSystemRights.Delete;

    private const InheritanceFlags DefaultInheritance =
        InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;

    public static SecurityIdentifier GetCurrentUserSid()
    {
        using WindowsIdentity identity = WindowsIdentity.GetCurrent();
        return identity.User
            ?? throw new InvalidOperationException("Unable to resolve current WindowsIdentity user SID.");
    }

    public static bool DirectoryExistsSafe(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string normalized;
        try
        {
            normalized = StateManager.NormalizePath(path);
        }
        catch
        {
            return false;
        }

        if (Directory.Exists(normalized))
        {
            return true;
        }

        try
        {
            var dirInfo = new DirectoryInfo(normalized);
            _ = dirInfo.GetAccessControl(AccessControlSections.Access);
            return true;
        }
        catch (DirectoryNotFoundException)
        {
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static bool ValidateTargetDirectory(
        string rawPath,
        bool allowProtectedCheckBypassForUnlock,
        out string normalizedPath,
        out string errorMessage)
    {
        normalizedPath = string.Empty;
        errorMessage = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            errorMessage = "Folder path cannot be empty.";
            return false;
        }

        try
        {
            normalizedPath = StateManager.NormalizePath(rawPath);
        }
        catch (Exception ex)
        {
            errorMessage = $"Invalid folder path: {ex.Message}";
            return false;
        }

        if (!DirectoryExistsSafe(normalizedPath))
        {
            errorMessage = $"The folder does not exist:\n{normalizedPath}";
            return false;
        }

        if (allowProtectedCheckBypassForUnlock)
        {
            return true;
        }

        if (IsProtectedSystemDirectory(normalizedPath, out string reason))
        {
            errorMessage = reason;
            return false;
        }

        return true;
    }

    public static bool IsProtectedSystemDirectory(string path, out string reason)
    {
        reason = string.Empty;
        string normalized = StateManager.NormalizePath(path);

        string? root = Path.GetPathRoot(normalized);
        if (!string.IsNullOrEmpty(root) &&
            string.Equals(normalized, root, StringComparison.OrdinalIgnoreCase))
        {
            reason = $"Cannot lock an entire drive root ({root}). Please choose a personal subfolder.";
            return true;
        }

        string userProfile = StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
        string? usersParent = string.IsNullOrEmpty(userProfile) ? null : Path.GetDirectoryName(userProfile);

        string[] exactProtectedPaths =
        {
            userProfile,
            usersParent ?? string.Empty,
            StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)),
            StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)),
            StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures)),
            StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.MyMusic)),
            StateManager.NormalizePath(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos)),
            !string.IsNullOrEmpty(userProfile) ? Path.Combine(userProfile, "Downloads") : string.Empty
        };

        foreach (string exact in exactProtectedPaths)
        {
            if (!string.IsNullOrWhiteSpace(exact) &&
                string.Equals(normalized, exact, StringComparison.OrdinalIgnoreCase))
            {
                reason = $"Locking top-level profile folder \"{normalized}\" is blocked for safety.\nCreate and lock a subfolder inside it instead.";
                return true;
            }
        }

        string? appDataRoot = !string.IsNullOrEmpty(userProfile) ? Path.Combine(userProfile, "AppData") : null;
        string[] treeProtectedRoots =
        {
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.System),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            appDataRoot ?? string.Empty,
            StateManager.DataDirectory
        };

        foreach (string rawProtectedRoot in treeProtectedRoots)
        {
            if (string.IsNullOrWhiteSpace(rawProtectedRoot))
            {
                continue;
            }

            string protectedRoot = StateManager.NormalizePath(rawProtectedRoot);
            if (IsSameOrSubdirectory(normalized, protectedRoot))
            {
                reason = $"Locking critical Windows or application directory \"{normalized}\" is blocked.";
                return true;
            }

            if (IsSameOrSubdirectory(protectedRoot, normalized))
            {
                reason = $"Cannot lock \"{normalized}\" because it contains critical system or VaultLock state directories.";
                return true;
            }
        }

        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath))
        {
            string? exeDir = Path.GetDirectoryName(processPath);
            if (!string.IsNullOrWhiteSpace(exeDir))
            {
                string normalizedExeDir = StateManager.NormalizePath(exeDir);
                if (IsSameOrSubdirectory(normalizedExeDir, normalized))
                {
                    reason = $"Cannot lock \"{normalized}\" because VaultLock is running from inside it.";
                    return true;
                }
            }
        }

        return false;
    }

    public static bool IsDirectoryLockedByAcl(string? path, string? additionalSid = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !DirectoryExistsSafe(path))
        {
            return false;
        }

        string normalized = StateManager.NormalizePath(path);
        SecurityIdentifier currentSid = GetCurrentUserSid();

        try
        {
            var dirInfo = new DirectoryInfo(normalized);
            DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);
            AuthorizationRuleCollection rules = security.GetAccessRules(
                includeExplicit: true,
                includeInherited: false,
                targetType: typeof(SecurityIdentifier));

            foreach (FileSystemAccessRule rule in rules.OfType<FileSystemAccessRule>())
            {
                if (rule.AccessControlType != AccessControlType.Deny)
                {
                    continue;
                }

                bool matchesUser = rule.IdentityReference.Equals(currentSid) ||
                    (!string.IsNullOrWhiteSpace(additionalSid) &&
                     string.Equals(rule.IdentityReference.Value, additionalSid, StringComparison.OrdinalIgnoreCase));

                if (matchesUser && (rule.FileSystemRights & FileSystemRights.ReadData) != 0)
                {
                    return true;
                }
            }

            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    /// <summary>
    /// Locks a normal directory using its custom password (or existing saved password),
    /// moving the folder to a hidden+system+NTFS-ACL-Denied backing vault and placing a .vlock launcher item.
    /// </summary>
    public static LockedFolderRecord EnableFolderLock(
        string originalFolderPath,
        string? newPlaintextPassword = null,
        FolderPermissions? customPermissions = null)
    {
        string normalizedOriginal = StateManager.NormalizePath(originalFolderPath);
        if (!DirectoryExistsSafe(normalizedOriginal))
        {
            throw new DirectoryNotFoundException($"Folder not found: {normalizedOriginal}");
        }

        LockedFolderRecord? existing = StateManager.FindRecord(normalizedOriginal);
        string vaultId = existing?.VaultId ?? Guid.NewGuid().ToString("N")[..12];

        string parentDir = Path.GetDirectoryName(normalizedOriginal)
            ?? throw new InvalidOperationException("Cannot lock a directory without a parent folder.");
        string folderName = Path.GetFileName(normalizedOriginal);
        string backingVaultPath = Path.Combine(parentDir, $".vlk_{vaultId}");
        string stubFilePath = normalizedOriginal + StateManager.StubExtension;

        // Ensure password hash exists or compute new PBKDF2-SHA256 hash
        string passwordHash;
        string passwordSalt;
        int iterations;

        if (!string.IsNullOrEmpty(newPlaintextPassword))
        {
            (passwordHash, passwordSalt, iterations) = CryptoService.HashPassword(newPlaintextPassword);
        }
        else if (existing is not null &&
                 !string.IsNullOrWhiteSpace(existing.PasswordHash) &&
                 !string.IsNullOrWhiteSpace(existing.PasswordSalt))
        {
            passwordHash = existing.PasswordHash;
            passwordSalt = existing.PasswordSalt;
            iterations = existing.Iterations;
        }
        else
        {
            throw new InvalidOperationException("A password is required to lock this folder.");
        }

        VaultSettings globalSettings = StateManager.GetSettings();
        FolderPermissions effectivePermissions = customPermissions ?? existing?.Permissions ?? new FolderPermissions
        {
            AllowMasterPasswordOverride = globalSettings.DefaultAllowMasterPasswordOverride,
            StealthHideStub = globalSettings.DefaultStealthHideStub,
            ReadOnlyView = false
        };

        FileAttributes originalAttributes = FileAttributes.Directory;
        try
        {
            originalAttributes = File.GetAttributes(normalizedOriginal);
        }
        catch
        {
            // Keep default
        }

        // Clear any temporary Read-Only write-deny ACLs before moving, and close any open Explorer window inside normalizedOriginal
        try
        {
            RemoveAllExplicitDenyRulesForUser(normalizedOriginal, existing?.OwnerSid);
        }
        catch
        {
            // Ignore if none present
        }

        TryCloseExplorerWindowsForPath(normalizedOriginal);

        // Move folder to hidden backing vault directory (atomic rename on same volume, <1ms)
        if (!string.Equals(normalizedOriginal, backingVaultPath, StringComparison.OrdinalIgnoreCase))
        {
            if (DirectoryExistsSafe(backingVaultPath))
            {
                backingVaultPath = Path.Combine(parentDir, $".vlk_{Guid.NewGuid():N}"[..17]);
            }

            try
            {
                Directory.Move(normalizedOriginal, backingVaultPath);
            }
            catch (IOException ex)
            {
                throw new IOException(
                    $"Could not lock \"{folderName}\" because a file or window inside it is currently open in another program.\n\n" +
                    $"Close any open files inside \"{folderName}\" and try again.\n({ex.Message})",
                    ex);
            }
        }

        // Apply Hidden | System + NTFS Explicit Deny ACL on the backing vault directory
        string ownerSid = ApplyBackingVaultLock(backingVaultPath);

        // Create the .vlock Explorer item so double-clicking prompts for password
        var pointer = new VaultStubPointer
        {
            VaultId = vaultId,
            FolderName = folderName,
            OriginalPath = normalizedOriginal,
            BackingVaultPath = backingVaultPath
        };
        StateManager.WriteStubFile(stubFilePath, pointer, effectivePermissions.StealthHideStub);

        var record = new LockedFolderRecord
        {
            VaultId = vaultId,
            Path = normalizedOriginal,
            FolderName = folderName,
            BackingVaultPath = backingVaultPath,
            StubFilePath = stubFilePath,
            IsLockEnabled = true,
            CreatedAtUtc = existing?.CreatedAtUtc ?? DateTime.UtcNow,
            LockedAtUtc = DateTime.UtcNow,
            OwnerSid = ownerSid,
            OriginalAttributes = (int)originalAttributes,
            PasswordHash = passwordHash,
            PasswordSalt = passwordSalt,
            Iterations = iterations,
            Permissions = effectivePermissions
        };

        StateManager.SaveOrUpdateFolderRecord(record);
        VaultGuardService.EnsureRunningAndSync();
        NotifyExplorerPathUpdated(parentDir);
        return record;
    }

    /// <summary>
    /// Disables the lock on a VaultLock folder, removing the NTFS Deny ACL, deleting the .vlock stub,
    /// and restoring the original folder in-place. Keeps the folder's password/permissions saved in Dashboard
    /// when keepRecordInDashboard is true so re-enabling the lock later is effortless.
    /// </summary>
    public static string DisableFolderLock(LockedFolderRecord record, bool keepRecordInDashboard = true)
    {
        VaultGuardService.ReleaseHandlesForUnlock();
        try
        {
            string backingPath = !string.IsNullOrWhiteSpace(record.BackingVaultPath) && DirectoryExistsSafe(record.BackingVaultPath)
                ? StateManager.NormalizePath(record.BackingVaultPath)
                : StateManager.NormalizePath(record.Path);

            string restoredPath = StateManager.NormalizePath(record.Path);

            if (!DirectoryExistsSafe(backingPath))
            {
                if (DirectoryExistsSafe(restoredPath) && !IsDirectoryLockedByAcl(restoredPath, record.OwnerSid))
                {
                    TryDeleteStubFile(record.StubFilePath);
                    if (keepRecordInDashboard)
                    {
                        record.IsLockEnabled = false;
                        StateManager.SaveOrUpdateFolderRecord(record);
                    }
                    else
                    {
                        StateManager.RemoveFolderRecord(record.VaultId);
                    }
                    return restoredPath;
                }

                throw new DirectoryNotFoundException($"Backing vault folder could not be found at:\n{backingPath}");
            }

            // 1. Remove NTFS Deny ACLs & restore attributes on backing directory
            UnlockDirectory(backingPath, (FileAttributes)record.OriginalAttributes, record.OwnerSid);

            // 2. Remove .vlock stub file before restoring directory name
            TryDeleteStubFile(record.StubFilePath);
            string inferredStub = restoredPath + StateManager.StubExtension;
            TryDeleteStubFile(inferredStub);

            // 3. Move backing directory back to original folder name
            if (!string.Equals(backingPath, restoredPath, StringComparison.OrdinalIgnoreCase))
            {
                if (Directory.Exists(restoredPath))
                {
                    restoredPath = $"{restoredPath}_Unlocked_{DateTime.Now:HHmmss}";
                }

                TryCloseExplorerWindowsForPath(backingPath);
                Directory.Move(backingPath, restoredPath);
            }

            // Ensure normal directory attributes (not Hidden/System)
            try
            {
                FileAttributes orig = ((FileAttributes)record.OriginalAttributes | FileAttributes.Directory)
                                      & ~(FileAttributes.Hidden | FileAttributes.System);
                File.SetAttributes(restoredPath, orig);
            }
            catch
            {
                // Ignore
            }

            if (keepRecordInDashboard)
            {
                record.Path = restoredPath;
                record.IsLockEnabled = false;
                StateManager.SaveOrUpdateFolderRecord(record);
            }
            else
            {
                StateManager.RemoveFolderRecord(record.VaultId);
            }

            string? parentDir = Path.GetDirectoryName(restoredPath);
            if (!string.IsNullOrEmpty(parentDir))
            {
                NotifyExplorerPathUpdated(parentDir);
            }

            return restoredPath;
        }
        finally
        {
            VaultGuardService.NotifyResyncAfterUnlock();
        }
    }

    /// <summary>
    /// Temporarily grants read (or read/write) access to the hidden backing vault directory
    /// while FolderViewerForm is open, enforcing Read-Only write-deny ACL if configured.
    /// </summary>
    public static string BeginTemporaryViewSession(LockedFolderRecord record)
    {
        string targetDir = !string.IsNullOrWhiteSpace(record.BackingVaultPath) && DirectoryExistsSafe(record.BackingVaultPath)
            ? StateManager.NormalizePath(record.BackingVaultPath)
            : StateManager.NormalizePath(record.Path);

        if (!DirectoryExistsSafe(targetDir))
        {
            throw new DirectoryNotFoundException($"Vault storage folder not found:\n{targetDir}");
        }

        // Remove full lock ACL while keeping Hidden | System on backing folder
        RemoveAllExplicitDenyRulesForUser(targetDir, record.OwnerSid);

        if (record.Permissions.ReadOnlyView)
        {
            SecurityIdentifier sid = GetCurrentUserSid();
            var dirInfo = new DirectoryInfo(targetDir);
            DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);
            var readOnlyRule = new FileSystemAccessRule(
                sid,
                ReadOnlyWriteDenyRights,
                DefaultInheritance,
                PropagationFlags.None,
                AccessControlType.Deny);
            security.AddAccessRule(readOnlyRule);
            dirInfo.SetAccessControl(security);
        }

        return targetDir;
    }

    /// <summary>
    /// Re-applies full NTFS Deny ACL protection immediately when FolderViewerForm closes.
    /// </summary>
    public static void EndTemporaryViewSession(LockedFolderRecord record)
    {
        if (!record.IsLockEnabled)
        {
            return;
        }

        string targetDir = !string.IsNullOrWhiteSpace(record.BackingVaultPath) && DirectoryExistsSafe(record.BackingVaultPath)
            ? StateManager.NormalizePath(record.BackingVaultPath)
            : StateManager.NormalizePath(record.Path);

        if (!DirectoryExistsSafe(targetDir))
        {
            return;
        }

        TryCloseExplorerWindowsForPath(targetDir);
        RemoveAllExplicitDenyRulesForUser(targetDir, record.OwnerSid);
        ApplyBackingVaultLock(targetDir);
    }

    /// <summary>
    /// Syncs stub visibility if StealthHideStub permission is toggled on an already-locked folder.
    /// </summary>
    public static void SyncStubVisibility(LockedFolderRecord record)
    {
        if (!record.IsLockEnabled || string.IsNullOrWhiteSpace(record.StubFilePath) || !File.Exists(record.StubFilePath))
        {
            return;
        }

        try
        {
            UnlockStubFileAcl(record.StubFilePath);
            FileAttributes attrs = FileAttributes.ReadOnly;
            if (record.Permissions.StealthHideStub)
            {
                attrs |= FileAttributes.Hidden | FileAttributes.System;
            }
            File.SetAttributes(record.StubFilePath, attrs);
            LockStubFileAcl(record.StubFilePath);
            string? parent = Path.GetDirectoryName(record.StubFilePath);
            if (!string.IsNullOrEmpty(parent))
            {
                NotifyExplorerPathUpdated(parent);
            }
        }
        catch
        {
            // Ignore
        }
    }

    /// <summary>
    /// Low-level direct NTFS ACL lock on a directory.
    /// </summary>
    public static (string OwnerSid, FileAttributes OriginalAttributes, bool HiddenApplied) LockDirectory(
        string path,
        bool applyHiddenSystemAttributes)
    {
        string normalized = StateManager.NormalizePath(path);
        if (!DirectoryExistsSafe(normalized))
        {
            throw new DirectoryNotFoundException($"Directory not found: {normalized}");
        }

        FileAttributes originalAttributes = FileAttributes.Directory;
        try
        {
            originalAttributes = File.GetAttributes(normalized);
        }
        catch { }

        bool hiddenApplied = false;
        if (applyHiddenSystemAttributes)
        {
            FileAttributes stealthAttrs = (originalAttributes & ~FileAttributes.Normal)
                | FileAttributes.Hidden
                | FileAttributes.System;
            File.SetAttributes(normalized, stealthAttrs);
            hiddenApplied = true;
        }

        SecurityIdentifier sid = GetCurrentUserSid();
        var dirInfo = new DirectoryInfo(normalized);
        DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);
        var denyRule = new FileSystemAccessRule(
            sid,
            VaultDenyRights,
            DefaultInheritance,
            PropagationFlags.None,
            AccessControlType.Deny);

        security.AddAccessRule(denyRule);
        dirInfo.SetAccessControl(security);
        NotifyExplorerPathUpdated(normalized);

        return (sid.Value, originalAttributes, hiddenApplied);
    }

    /// <summary>
    /// Low-level direct NTFS ACL unlock & attribute restoration (also used by Emergency Restore).
    /// </summary>
    public static void UnlockDirectory(
        string path,
        FileAttributes? originalAttributes = null,
        string? recordedSid = null)
    {
        string normalized = StateManager.NormalizePath(path);
        if (!DirectoryExistsSafe(normalized))
        {
            throw new DirectoryNotFoundException($"The locked folder could not be found at:\n{normalized}");
        }

        RemoveAllExplicitDenyRulesForUser(normalized, recordedSid);

        try
        {
            if (originalAttributes.HasValue)
            {
                FileAttributes restored = (originalAttributes.Value | FileAttributes.Directory)
                                          & ~(FileAttributes.Hidden | FileAttributes.System);
                File.SetAttributes(normalized, restored);
            }
            else
            {
                FileAttributes current = File.GetAttributes(normalized);
                FileAttributes cleaned = current & ~(FileAttributes.Hidden | FileAttributes.System);
                if (cleaned == 0)
                {
                    cleaned = FileAttributes.Directory;
                }
                File.SetAttributes(normalized, cleaned);
            }
        }
        catch
        {
            // Ignore attribute errors
        }

        NotifyExplorerPathUpdated(normalized);
    }

    private static string ApplyBackingVaultLock(string backingVaultPath)
    {
        try
        {
            File.SetAttributes(backingVaultPath, FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System);
        }
        catch
        {
            // Ignore if already hidden
        }

        SecurityIdentifier sid = GetCurrentUserSid();
        var dirInfo = new DirectoryInfo(backingVaultPath);
        DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);

        var denyRule = new FileSystemAccessRule(
            sid,
            VaultDenyRights,
            DefaultInheritance,
            PropagationFlags.None,
            AccessControlType.Deny);

        security.AddAccessRule(denyRule);
        dirInfo.SetAccessControl(security);
        return sid.Value;
    }

    private static void RemoveAllExplicitDenyRulesForUser(string directoryPath, string? recordedSid)
    {
        SecurityIdentifier currentSid = GetCurrentUserSid();
        var dirInfo = new DirectoryInfo(directoryPath);
        DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);

        var exactDenyRule = new FileSystemAccessRule(
            currentSid,
            VaultDenyRights,
            DefaultInheritance,
            PropagationFlags.None,
            AccessControlType.Deny);
        security.RemoveAccessRuleSpecific(exactDenyRule);

        AuthorizationRuleCollection rules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: false,
            targetType: typeof(SecurityIdentifier));

        foreach (FileSystemAccessRule rule in rules.OfType<FileSystemAccessRule>().ToList())
        {
            if (rule.AccessControlType != AccessControlType.Deny)
            {
                continue;
            }

            bool matchesSid = rule.IdentityReference.Equals(currentSid) ||
                (!string.IsNullOrWhiteSpace(recordedSid) &&
                 string.Equals(rule.IdentityReference.Value, recordedSid, StringComparison.OrdinalIgnoreCase));

            if (matchesSid)
            {
                security.RemoveAccessRuleSpecific(rule);
                security.RemoveAccessRule(rule);
            }
        }

        dirInfo.SetAccessControl(security);
    }

    public static void LockStubFileAcl(string stubPath)
    {
        if (string.IsNullOrWhiteSpace(stubPath) || !File.Exists(stubPath))
        {
            return;
        }

        SecurityIdentifier currentSid = GetCurrentUserSid();
        var fileInfo = new FileInfo(stubPath);
        FileSecurity security = fileInfo.GetAccessControl(AccessControlSections.Access);
        var denyRule = new FileSystemAccessRule(
            currentSid,
            StubDenyRights,
            InheritanceFlags.None,
            PropagationFlags.None,
            AccessControlType.Deny);

        security.AddAccessRule(denyRule);
        fileInfo.SetAccessControl(security);
    }

    public static void UnlockStubFileAcl(string? stubPath)
    {
        if (string.IsNullOrWhiteSpace(stubPath) || !File.Exists(stubPath))
        {
            return;
        }

        SecurityIdentifier currentSid = GetCurrentUserSid();
        var fileInfo = new FileInfo(stubPath);
        FileSecurity security = fileInfo.GetAccessControl(AccessControlSections.Access);

        AuthorizationRuleCollection rules = security.GetAccessRules(
            includeExplicit: true,
            includeInherited: false,
            targetType: typeof(SecurityIdentifier));

        foreach (FileSystemAccessRule rule in rules.OfType<FileSystemAccessRule>().ToList())
        {
            if (rule.AccessControlType == AccessControlType.Deny &&
                rule.IdentityReference.Equals(currentSid))
            {
                security.RemoveAccessRuleSpecific(rule);
                security.RemoveAccessRule(rule);
            }
        }

        fileInfo.SetAccessControl(security);
    }

    private static void TryDeleteStubFile(string? stubPath)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(stubPath) && File.Exists(stubPath))
            {
                UnlockStubFileAcl(stubPath);
                File.SetAttributes(stubPath, FileAttributes.Normal);
                File.Delete(stubPath);
            }
        }
        catch
        {
            // Ignore cleanup failure
        }
    }

    /// <summary>
    /// Closes any open Windows File Explorer window viewing targetFolderPath (or a child folder)
    /// so Directory.Move succeeds cleanly without handle contention.
    /// </summary>
    public static void TryCloseExplorerWindowsForPath(string targetFolderPath)
    {
        try
        {
            string normalizedTarget = StateManager.NormalizePath(targetFolderPath);
            Type? shellAppType = Type.GetTypeFromProgID("Shell.Application");
            if (shellAppType is null)
            {
                return;
            }

            object? shellApp = Activator.CreateInstance(shellAppType);
            if (shellApp is null)
            {
                return;
            }

            try
            {
                object? windows = shellAppType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shellApp, Array.Empty<object>());
                if (windows is null)
                {
                    return;
                }

                Type windowsType = windows.GetType();
                int count = Convert.ToInt32(windowsType.InvokeMember("Count", BindingFlags.GetProperty, null, windows, Array.Empty<object>()));

                for (int i = count - 1; i >= 0; i--)
                {
                    object? win = null;
                    try
                    {
                        win = windowsType.InvokeMember("Item", BindingFlags.InvokeMethod, null, windows, new object[] { i });
                        if (win is null)
                        {
                            continue;
                        }

                        Type winType = win.GetType();
                        string? locUrl = winType.InvokeMember("LocationURL", BindingFlags.GetProperty, null, win, Array.Empty<object>()) as string;
                        if (string.IsNullOrWhiteSpace(locUrl) || !Uri.TryCreate(locUrl, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
                        {
                            continue;
                        }

                        string winPath = StateManager.NormalizePath(uri.LocalPath);
                        if (IsSameOrSubdirectory(winPath, normalizedTarget))
                        {
                            winType.InvokeMember("Quit", BindingFlags.InvokeMethod, null, win, Array.Empty<object>());
                        }
                    }
                    catch
                    {
                        // Ignore individual window inspection errors
                    }
                    finally
                    {
                        if (win is not null && Marshal.IsComObject(win))
                        {
                            Marshal.FinalReleaseComObject(win);
                        }
                    }
                }

                if (Marshal.IsComObject(windows))
                {
                    Marshal.FinalReleaseComObject(windows);
                }
            }
            finally
            {
                if (Marshal.IsComObject(shellApp))
                {
                    Marshal.FinalReleaseComObject(shellApp);
                }
            }
        }
        catch
        {
            // Non-fatal
        }
    }

    private static bool IsSameOrSubdirectory(string candidatePath, string baseRootPath)
    {
        if (string.Equals(candidatePath, baseRootPath, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        string prefix = baseRootPath.EndsWith(Path.DirectorySeparatorChar)
            ? baseRootPath
            : baseRootPath + Path.DirectorySeparatorChar;

        return candidatePath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Unlocks a VaultLock folder directly in-place for native Windows File Explorer viewing,
    /// applying a Read-Only write-deny ACL if ReadOnlyView permission is configured.
    /// </summary>
    public static string UnlockForExplorerSession(LockedFolderRecord record)
    {
        string restoredPath = DisableFolderLock(record, keepRecordInDashboard: true);

        if (record.Permissions.ReadOnlyView && DirectoryExistsSafe(restoredPath))
        {
            SecurityIdentifier sid = GetCurrentUserSid();
            var dirInfo = new DirectoryInfo(restoredPath);
            DirectorySecurity security = dirInfo.GetAccessControl(AccessControlSections.Access);
            var readOnlyRule = new FileSystemAccessRule(
                sid,
                ReadOnlyWriteDenyRights,
                DefaultInheritance,
                PropagationFlags.None,
                AccessControlType.Deny);
            security.AddAccessRule(readOnlyRule);
            dirInfo.SetAccessControl(security);
        }

        return restoredPath;
    }

    /// <summary>
    /// Navigates the existing File Explorer window (where the user just double-clicked the locked folder)
    /// directly into targetFolderPath so browsing continues seamlessly in the same Explorer window,
    /// falling back to launching explorer.exe if no matching Explorer window is open.
    /// </summary>
    public static void NavigateOrOpenInExplorer(string targetFolderPath)
    {
        string normalizedTarget = StateManager.NormalizePath(targetFolderPath);
        string? parentPath = Path.GetDirectoryName(normalizedTarget);
        string? normalizedParent = string.IsNullOrEmpty(parentPath) ? null : StateManager.NormalizePath(parentPath);

        try
        {
            Type? shellAppType = Type.GetTypeFromProgID("Shell.Application");
            if (shellAppType is not null)
            {
                object? shellApp = Activator.CreateInstance(shellAppType);
                if (shellApp is not null)
                {
                    try
                    {
                        object? windows = shellAppType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shellApp, Array.Empty<object>());
                        if (windows is not null)
                        {
                            Type windowsType = windows.GetType();
                            int count = Convert.ToInt32(windowsType.InvokeMember("Count", BindingFlags.GetProperty, null, windows, Array.Empty<object>()));
                            IntPtr fgHwnd = GetForegroundWindow();

                            object? bestMatchWin = null;
                            IntPtr bestHwnd = IntPtr.Zero;

                            for (int i = 0; i < count; i++)
                            {
                                object? win = null;
                                bool keepRef = false;
                                try
                                {
                                    win = windowsType.InvokeMember("Item", BindingFlags.InvokeMethod, null, windows, new object[] { i });
                                    if (win is null)
                                    {
                                        continue;
                                    }

                                    Type winType = win.GetType();
                                    string? locUrl = winType.InvokeMember("LocationURL", BindingFlags.GetProperty, null, win, Array.Empty<object>()) as string;
                                    if (string.IsNullOrWhiteSpace(locUrl) || !Uri.TryCreate(locUrl, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
                                    {
                                        continue;
                                    }

                                    string winPath = StateManager.NormalizePath(uri.LocalPath);
                                    bool matchesTarget = string.Equals(winPath, normalizedTarget, StringComparison.OrdinalIgnoreCase);
                                    bool matchesParent = !string.IsNullOrEmpty(normalizedParent) &&
                                                         string.Equals(winPath, normalizedParent, StringComparison.OrdinalIgnoreCase);

                                    if (matchesTarget)
                                    {
                                        long rawHwnd = Convert.ToInt64(winType.InvokeMember("HWND", BindingFlags.GetProperty, null, win, Array.Empty<object>()));
                                        SetForegroundWindow((IntPtr)rawHwnd);
                                        if (bestMatchWin is not null && Marshal.IsComObject(bestMatchWin))
                                        {
                                            Marshal.FinalReleaseComObject(bestMatchWin);
                                        }
                                        if (Marshal.IsComObject(windows)) Marshal.FinalReleaseComObject(windows);
                                        return;
                                    }

                                    if (matchesParent)
                                    {
                                        long rawHwnd = Convert.ToInt64(winType.InvokeMember("HWND", BindingFlags.GetProperty, null, win, Array.Empty<object>()));
                                        IntPtr winHwnd = (IntPtr)rawHwnd;

                                        if (bestMatchWin is null || winHwnd == fgHwnd)
                                        {
                                            if (bestMatchWin is not null && Marshal.IsComObject(bestMatchWin))
                                            {
                                                Marshal.FinalReleaseComObject(bestMatchWin);
                                            }
                                            bestMatchWin = win;
                                            bestHwnd = winHwnd;
                                            keepRef = true;

                                            if (winHwnd == fgHwnd)
                                            {
                                                break;
                                            }
                                        }
                                    }
                                }
                                catch
                                {
                                    // Ignore individual window inspection errors
                                }
                                finally
                                {
                                    if (!keepRef && win is not null && Marshal.IsComObject(win))
                                    {
                                        Marshal.FinalReleaseComObject(win);
                                    }
                                }
                            }

                            if (bestMatchWin is not null)
                            {
                                try
                                {
                                    bestMatchWin.GetType().InvokeMember(
                                        "Navigate2",
                                        BindingFlags.InvokeMethod,
                                        null,
                                        bestMatchWin,
                                        new object[] { normalizedTarget });

                                    if (bestHwnd != IntPtr.Zero)
                                    {
                                        SetForegroundWindow(bestHwnd);
                                    }

                                    if (Marshal.IsComObject(windows))
                                    {
                                        Marshal.FinalReleaseComObject(windows);
                                    }
                                    return;
                                }
                                finally
                                {
                                    if (Marshal.IsComObject(bestMatchWin))
                                    {
                                        Marshal.FinalReleaseComObject(bestMatchWin);
                                    }
                                }
                            }

                            if (Marshal.IsComObject(windows))
                            {
                                Marshal.FinalReleaseComObject(windows);
                            }
                        }
                    }
                    finally
                    {
                        if (Marshal.IsComObject(shellApp))
                        {
                            Marshal.FinalReleaseComObject(shellApp);
                        }
                    }
                }
            }
        }
        catch
        {
            // Fall through to explorer.exe process launch
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{normalizedTarget}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore
        }
    }

    /// <summary>
    /// Returns true if any open Windows File Explorer window/tab is currently browsing targetFolderPath or any subfolder inside it.
    /// </summary>
    public static bool IsAnyExplorerWindowViewingPath(string targetFolderPath)
    {
        try
        {
            string normalizedTarget = StateManager.NormalizePath(targetFolderPath);
            Type? shellAppType = Type.GetTypeFromProgID("Shell.Application");
            if (shellAppType is null)
            {
                return false;
            }

            object? shellApp = Activator.CreateInstance(shellAppType);
            if (shellApp is null)
            {
                return false;
            }

            try
            {
                object? windows = shellAppType.InvokeMember("Windows", BindingFlags.InvokeMethod, null, shellApp, Array.Empty<object>());
                if (windows is null)
                {
                    return false;
                }

                Type windowsType = windows.GetType();
                int count = Convert.ToInt32(windowsType.InvokeMember("Count", BindingFlags.GetProperty, null, windows, Array.Empty<object>()));

                for (int i = 0; i < count; i++)
                {
                    object? win = null;
                    try
                    {
                        win = windowsType.InvokeMember("Item", BindingFlags.InvokeMethod, null, windows, new object[] { i });
                        if (win is null)
                        {
                            continue;
                        }

                        Type winType = win.GetType();
                        string? locUrl = winType.InvokeMember("LocationURL", BindingFlags.GetProperty, null, win, Array.Empty<object>()) as string;
                        if (string.IsNullOrWhiteSpace(locUrl) || !Uri.TryCreate(locUrl, UriKind.Absolute, out Uri? uri) || !uri.IsFile)
                        {
                            continue;
                        }

                        string winPath = StateManager.NormalizePath(uri.LocalPath);
                        if (IsSameOrSubdirectory(winPath, normalizedTarget))
                        {
                            if (Marshal.IsComObject(windows)) Marshal.FinalReleaseComObject(windows);
                            return true;
                        }
                    }
                    catch
                    {
                        // Ignore
                    }
                    finally
                    {
                        if (win is not null && Marshal.IsComObject(win))
                        {
                            Marshal.FinalReleaseComObject(win);
                        }
                    }
                }

                if (Marshal.IsComObject(windows))
                {
                    Marshal.FinalReleaseComObject(windows);
                }
            }
            finally
            {
                if (Marshal.IsComObject(shellApp))
                {
                    Marshal.FinalReleaseComObject(shellApp);
                }
            }
        }
        catch
        {
            // Ignore
        }

        return false;
    }

    public static void NotifyExplorerPathUpdated(string folderPath)
    {
        try
        {
            const uint SHCNE_UPDATEDIR = 0x00001000;
            const uint SHCNE_ATTRIBUTES = 0x00000800;
            const uint SHCNF_PATHW = 0x0005;

            SHChangeNotify(SHCNE_ATTRIBUTES, SHCNF_PATHW, folderPath, IntPtr.Zero);
            SHChangeNotify(SHCNE_UPDATEDIR, SHCNF_PATHW, folderPath, IntPtr.Zero);
        }
        catch
        {
            // Ignore
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, string? dwItem1, IntPtr dwItem2);
}
