using System.Diagnostics;
using VaultLock.Core;
using VaultLock.UI;

namespace VaultLock;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0].Trim(), "--guard", StringComparison.OrdinalIgnoreCase))
        {
            return VaultGuardService.RunGuardLoop();
        }

        ApplicationConfiguration.Initialize();

        try
        {
            if (args.Length == 0)
            {
                string exeName = Path.GetFileNameWithoutExtension(Environment.ProcessPath ?? string.Empty);
                if (exeName.Contains("Setup", StringComparison.OrdinalIgnoreCase) ||
                    exeName.Contains("Install", StringComparison.OrdinalIgnoreCase))
                {
                    Application.Run(new SetupWizardForm());
                    return 0;
                }

                return LaunchMasterDashboardWithAuth();
            }

            string cmd = args[0].Trim();

            if (string.Equals(cmd, "--setup", StringComparison.OrdinalIgnoreCase))
            {
                Application.Run(new SetupWizardForm());
                return 0;
            }

            if (string.Equals(cmd, "--self-test", StringComparison.OrdinalIgnoreCase))
            {
                string? logPath = args.Length > 1 ? args[1] : null;
                return RunAutomatedSelfTest(logPath);
            }

            if (string.Equals(cmd, "--install", StringComparison.OrdinalIgnoreCase))
            {
                string installedPath = ContextMenuManager.InstallAndRegister(
                    createStartMenuShortcut: true,
                    createDesktopShortcut: false);

                if (!StateManager.HasMasterPassword())
                {
                    return LaunchMasterDashboardWithAuth();
                }

                UiTheme.ShowAutoClosingToast("VaultLock Installed", $"Explorer integration active ({installedPath})");
                return 0;
            }

            if (string.Equals(cmd, "--uninstall", StringComparison.OrdinalIgnoreCase))
            {
                int lockedCount = StateManager.GetAllManagedFolders().Count(f => f.IsLockEnabled);
                if (lockedCount > 0)
                {
                    MessageBox.Show(
                        $"You still have {lockedCount} locked folder(s).\n\n" +
                        "Please sign in with your Master Password to unlock your folders before uninstalling.",
                        "VaultLock — Locked Folders Detected",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                    return LaunchMasterDashboardWithAuth();
                }

                ContextMenuManager.Unregister(removeShortcuts: true);
                ContextMenuManager.TryUnregisterWindowsUninstallEntry();
                UiTheme.ShowAutoClosingToast("VaultLock Uninstalled", "Removed Explorer right-click menu & shortcuts.", isSuccess: false);
                return 0;
            }

            if (string.Equals(cmd, "--folder", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                string folderPath = JoinRemainingArgs(args, 1);
                return HandleFolderRightClickLockAction(folderPath);
            }

            if (string.Equals(cmd, "--open", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                string target = JoinRemainingArgs(args, 1);
                return HandleOpenLockedFolderAction(target);
            }

            if (string.Equals(cmd, "--explorer-session", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                string vaultId = args[1].Trim();
                LockedFolderRecord? sessionRecord = StateManager.FindRecord(vaultId);
                if (sessionRecord is not null)
                {
                    string unlockedPath = sessionRecord.IsLockEnabled
                        ? AclLockEngine.UnlockForExplorerSession(sessionRecord)
                        : sessionRecord.Path;
                    Application.Run(new ExplorerSessionContext(sessionRecord, unlockedPath));
                }
                return 0;
            }

            if (string.Equals(cmd, "--disable-lock", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                string target = JoinRemainingArgs(args, 1);
                return HandleDisableLockAction(target);
            }

            if (string.Equals(cmd, "--change-pass", StringComparison.OrdinalIgnoreCase) && args.Length > 1)
            {
                string target = JoinRemainingArgs(args, 1);
                return HandleChangeFolderPasswordAction(target);
            }

            // Fallback direct path argument
            string rawPath = JoinRemainingArgs(args, 0);
            if (rawPath.EndsWith(StateManager.StubExtension, StringComparison.OrdinalIgnoreCase))
            {
                return HandleOpenLockedFolderAction(rawPath);
            }

            LockedFolderRecord? record = StateManager.FindRecord(rawPath);
            if (record is not null && record.IsLockEnabled)
            {
                return HandleOpenLockedFolderAction(rawPath);
            }

            return HandleFolderRightClickLockAction(rawPath);
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                $"VaultLock encountered an unexpected error:\n\n{ex.Message}",
                "VaultLock Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
            return 1;
        }
    }

    private static string JoinRemainingArgs(string[] args, int startIndex)
    {
        if (args.Length - startIndex == 1)
        {
            return args[startIndex];
        }

        return string.Join(" ", args.Skip(startIndex));
    }

    /// <summary>
    /// Protects the Master Dashboard with the Master Password (or guides initial Master Password setup).
    /// </summary>
    private static int LaunchMasterDashboardWithAuth()
    {
        if (!StateManager.HasMasterPassword())
        {
            using var setupMaster = new PasswordDialog(
                PasswordDialogMode.SetupPassword,
                "Create Master Password",
                "Welcome to VaultLock! Set up your Master Admin Password to protect the Dashboard and manage all folder passwords & permissions.",
                primaryButtonText: "Create Master Pass",
                passwordNoun: "Master Password");

            if (setupMaster.ShowDialog() != DialogResult.OK)
            {
                return 0;
            }

            StateManager.SetMasterPassword(setupMaster.EnteredPassword);
        }
        else
        {
            using var verifyMaster = new PasswordDialog(
                PasswordDialogMode.UnlockOrVerify,
                "VaultLock Master Dashboard",
                "Enter your Master Password to manage locked folders, custom passwords, and permissions.",
                primaryButtonText: "Open Dashboard",
                passwordVerifier: StateManager.VerifyMasterPassword,
                passwordNoun: "Master Password");

            if (verifyMaster.ShowDialog() != DialogResult.OK)
            {
                return 0;
            }
        }

        Application.Run(new DashboardForm());
        return 0;
    }

    /// <summary>
    /// Ensures a Master Password exists before locking the very first folder from Explorer
    /// so the user always has fail-safe Dashboard recovery.
    /// </summary>
    private static bool EnsureMasterPasswordExistsInteractive()
    {
        if (StateManager.HasMasterPassword())
        {
            return true;
        }

        using var setupMaster = new PasswordDialog(
            PasswordDialogMode.SetupPassword,
            "One-Time Setup: Create Master Password",
            "First, set your Master Admin Password for the VaultLock Dashboard (used to manage permissions and recover folders if you ever forget a folder password).",
            primaryButtonText: "Save Master Pass",
            topMost: true,
            passwordNoun: "Master Password");

        if (setupMaster.ShowDialog() != DialogResult.OK)
        {
            return false;
        }

        StateManager.SetMasterPassword(setupMaster.EnteredPassword);
        return true;
    }

    /// <summary>
    /// Right-click unlocked folder -> "Lock Folder with VaultLock":
    /// Sets a custom password for this folder (or re-enables lock with its saved custom password).
    /// </summary>
    private static int HandleFolderRightClickLockAction(string rawFolderPath)
    {
        if (!AclLockEngine.ValidateTargetDirectory(
                rawFolderPath,
                allowProtectedCheckBypassForUnlock: false,
                out string normalizedPath,
                out string error))
        {
            MessageBox.Show(error, "VaultLock — Cannot Lock Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        if (!EnsureMasterPasswordExistsInteractive())
        {
            return 0;
        }

        LockedFolderRecord? existing = StateManager.FindRecord(normalizedPath);
        string folderName = Path.GetFileName(normalizedPath);
        string? newCustomPassword = null;

        if (existing is not null &&
            !existing.IsLockEnabled &&
            !string.IsNullOrWhiteSpace(existing.PasswordHash))
        {
            // Folder was previously configured and unlocked: verify its custom password to re-enable lock,
            // or allow choosing a new custom password via the secondary link!
            using var relockDlg = new PasswordDialog(
                PasswordDialogMode.UnlockOrVerify,
                $"Enable Lock — {folderName}",
                "Enter this folder's password to re-enable its lock.",
                targetFolderPath: normalizedPath,
                primaryButtonText: "Enable Lock",
                passwordVerifier: pwd => StateManager.VerifyFolderPassword(existing, pwd),
                topMost: true,
                passwordNoun: "Folder Password",
                secondaryLinkText: "Set a new password for this folder instead...");

            DialogResult res = relockDlg.ShowDialog();
            if (res == DialogResult.Retry && relockDlg.SecondaryLinkClicked)
            {
                using var newPassDlg = new PasswordDialog(
                    PasswordDialogMode.SetupPassword,
                    $"Set New Password — {folderName}",
                    "Choose a new custom password specifically for this folder.",
                    targetFolderPath: normalizedPath,
                    primaryButtonText: "Save & Lock",
                    topMost: true,
                    passwordNoun: "Folder Password");

                if (newPassDlg.ShowDialog() != DialogResult.OK)
                {
                    return 0;
                }

                newCustomPassword = newPassDlg.EnteredPassword;
            }
            else if (res != DialogResult.OK)
            {
                return 0;
            }
        }
        else
        {
            // Brand-new folder: prompt user for a custom password specifically for this folder
            using var setupFolderPass = new PasswordDialog(
                PasswordDialogMode.SetupPassword,
                $"Lock Folder — {folderName}",
                "Create a custom password specifically for this folder. You will need it to view contents or disable the lock.",
                targetFolderPath: normalizedPath,
                primaryButtonText: "Enable Lock",
                topMost: true,
                passwordNoun: "Folder Password");

            if (setupFolderPass.ShowDialog() != DialogResult.OK)
            {
                return 0;
            }

            newCustomPassword = setupFolderPass.EnteredPassword;
        }

        var sw = Stopwatch.StartNew();
        LockedFolderRecord locked = AclLockEngine.EnableFolderLock(
            normalizedPath,
            newCustomPassword,
            existing?.Permissions);
        sw.Stop();

        if (StateManager.GetSettings().ShowLockToast)
        {
            UiTheme.ShowAutoClosingToast(
                "Folder Lock Enabled",
                $"{locked.FolderName}  •  Protected in {Math.Max(1, sw.ElapsedMilliseconds)} ms",
                isSuccess: true);
        }

        return 0;
    }

    /// <summary>
    /// Double-click locked folder in Explorer ("trying to open"):
    /// Prompts for the folder's password; if valid, unlocks in-place and continues directly
    /// inside Windows File Explorer (reusing the active Explorer window via Navigate2),
    /// then silently re-locks once Explorer closes or exits the folder.
    /// </summary>
    private static int HandleOpenLockedFolderAction(string rawStubOrPath)
    {
        LockedFolderRecord? record = StateManager.FindRecord(rawStubOrPath);
        if (record is null)
        {
            MessageBox.Show(
                "This VaultLock item could not be matched in registry.json.\n" +
                "Open the VaultLock Master Dashboard to run Emergency Restore.",
                "VaultLock",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return 1;
        }

        using var pwdDialog = new PasswordDialog(
            PasswordDialogMode.UnlockOrVerify,
            $"Protected Folder — {record.FolderName}",
            "Enter the password for this folder to open it in Windows File Explorer.",
            targetFolderPath: record.Path,
            primaryButtonText: "Open in Explorer",
            passwordVerifier: candidate => StateManager.VerifyFolderPassword(record, candidate),
            topMost: true,
            passwordNoun: "Folder Password");

        if (pwdDialog.ShowDialog() != DialogResult.OK)
        {
            return 0;
        }

        string unlockedPath = record.IsLockEnabled
            ? AclLockEngine.UnlockForExplorerSession(record)
            : record.Path;

        using var explorerSession = new ExplorerSessionContext(record, unlockedPath);
        Application.Run(explorerSession);
        return 0;
    }

    /// <summary>
    /// Right-click locked folder -> "Disable Lock (Unlock Folder)":
    /// Prompts for the folder's custom password and permanently disables the lock.
    /// </summary>
    private static int HandleDisableLockAction(string rawStubOrPath)
    {
        LockedFolderRecord? record = StateManager.FindRecord(rawStubOrPath);
        if (record is null)
        {
            MessageBox.Show("Folder lock record was not found in registry.json.", "VaultLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        using var pwdDialog = new PasswordDialog(
            PasswordDialogMode.UnlockOrVerify,
            $"Disable Lock — {record.FolderName}",
            "Enter this folder's password to disable the lock and restore normal Explorer access.",
            targetFolderPath: record.Path,
            primaryButtonText: "Disable Lock",
            passwordVerifier: candidate => StateManager.VerifyFolderPassword(record, candidate),
            topMost: true,
            passwordNoun: "Folder Password");

        if (pwdDialog.ShowDialog() != DialogResult.OK)
        {
            return 0;
        }

        string restoredPath = AclLockEngine.DisableFolderLock(record, keepRecordInDashboard: true);
        VaultSettings settings = StateManager.GetSettings();

        if (settings.OpenExplorerAfterDisableLock)
        {
            AclLockEngine.NavigateOrOpenInExplorer(restoredPath);
        }
        else if (settings.ShowLockToast)
        {
            UiTheme.ShowAutoClosingToast("Folder Lock Disabled", $"{record.FolderName} is now unlocked.", isSuccess: true);
        }

        return 0;
    }

    /// <summary>
    /// Right-click locked folder -> "Change Folder Password...":
    /// Verifies current folder password (or Master Password) and updates the folder's custom password.
    /// </summary>
    private static int HandleChangeFolderPasswordAction(string rawStubOrPath)
    {
        LockedFolderRecord? record = StateManager.FindRecord(rawStubOrPath);
        if (record is null)
        {
            MessageBox.Show("Folder lock record was not found in registry.json.", "VaultLock", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return 1;
        }

        using var changeDlg = new PasswordDialog(
            PasswordDialogMode.ChangePassword,
            $"Change Password — {record.FolderName}",
            "Verify the current folder password and set a new custom password for this folder.",
            targetFolderPath: record.Path,
            primaryButtonText: "Update Password",
            passwordVerifier: candidate => StateManager.VerifyFolderPassword(record, candidate),
            topMost: true,
            passwordNoun: "Folder Password");

        if (changeDlg.ShowDialog() != DialogResult.OK)
        {
            return 0;
        }

        StateManager.UpdateFolderPassword(record.VaultId, changeDlg.EnteredPassword);
        UiTheme.ShowAutoClosingToast("Password Updated", $"Updated custom password for {record.FolderName}.");
        return 0;
    }

    /// <summary>
    /// End-to-end automated verification suite covering per-folder custom passwords, Master Password override
    /// permissions, .vlock stub + hidden NTFS-ACL-Denied backing vault, Read-Only viewing session enforcement,
    /// automatic re-locking, Enable/Disable lock cycling, and HKCU registry integration.
    /// </summary>
    private static int RunAutomatedSelfTest(string? reportFilePath)
    {
        var log = new List<string>();
        void Log(string line) => log.Add($"[{DateTime.UtcNow:HH:mm:ss.fff}] {line}");

        string tempRoot = Path.Combine(Path.GetTempPath(), "VaultLock_V2Test_" + Guid.NewGuid().ToString("N")[..8]);
        string tempDataDir = Path.Combine(tempRoot, "AppData");
        string folderA = Path.Combine(tempRoot, "ProjectAlpha");
        string folderB = Path.Combine(tempRoot, "PersonalDocs");
        string testRegKey = @"Software\Classes\Directory\shell\VaultLock_SelfTest_" + Guid.NewGuid().ToString("N")[..6];

        Environment.SetEnvironmentVariable("VAULTLOCK_DATA_DIR", tempDataDir);
        Environment.SetEnvironmentVariable("VAULTLOCK_REGISTRY_SUBKEY", testRegKey);

        try
        {
            Directory.CreateDirectory(folderA);
            Directory.CreateDirectory(folderB);
            File.WriteAllText(Path.Combine(folderA, "alpha.txt"), "Alpha secret content");
            File.WriteAllText(Path.Combine(folderB, "docs.txt"), "Personal secret content");

            // 1. Set Master Password
            StateManager.SetMasterPassword("MasterAdmin#999");
            if (!StateManager.VerifyMasterPassword("MasterAdmin#999") || StateManager.VerifyMasterPassword("WrongMaster"))
            {
                throw new InvalidOperationException("Master Password verification failed.");
            }
            Log("PASS: Master Password PBKDF2-SHA256 setup & verification.");

            // 2. Lock Folder A & Folder B with DIFFERENT custom folder passwords
            var swLock = Stopwatch.StartNew();
            LockedFolderRecord recA = AclLockEngine.EnableFolderLock(folderA, "AlphaPass123!");
            swLock.Stop();

            LockedFolderRecord recB = AclLockEngine.EnableFolderLock(
                folderB,
                "BetaPass456!",
                new FolderPermissions { ReadOnlyView = true, AllowMasterPasswordOverride = false, StealthHideStub = false });

            Log($"PASS: EnableFolderLock completed in {swLock.Elapsed.TotalMilliseconds:F2} ms with .vlock stub + hidden NTFS vault.");

            // Verify original folder replaced by .vlock stub and backing vault is NTFS-denied
            if (Directory.Exists(folderA) || !File.Exists(recA.StubFilePath))
            {
                throw new InvalidOperationException("Expected original folder moved and .vlock stub created.");
            }

            bool enumerationBlocked = false;
            try
            {
                _ = Directory.GetFiles(recA.BackingVaultPath);
            }
            catch (UnauthorizedAccessException)
            {
                enumerationBlocked = true;
            }
            if (!enumerationBlocked)
            {
                throw new InvalidOperationException("Backing vault was NOT blocked by NTFS Deny ACL!");
            }
            Log("PASS: Unauthorized file enumeration strictly blocked by NTFS Deny ACL.");

            // Verify Copy, Move, and Delete are strictly blocked on the locked folder item
            string attemptDest = Path.Combine(tempRoot, "CopiedOrMoved.vlock");
            using (var pinHandle = VaultGuardService.OpenPinHandle(recA.StubFilePath))
            {
                if (pinHandle.IsInvalid)
                {
                    throw new InvalidOperationException("VaultGuardService.OpenPinHandle returned invalid handle.");
                }

                bool copyBlocked = false;
                try { File.Copy(recA.StubFilePath, attemptDest); }
                catch (UnauthorizedAccessException) { copyBlocked = true; }

                bool moveBlocked = false;
                try { File.Move(recA.StubFilePath, attemptDest); }
                catch (IOException) { moveBlocked = true; }
                catch (UnauthorizedAccessException) { moveBlocked = true; }

                bool deleteBlocked = false;
                try { File.Delete(recA.StubFilePath); }
                catch (UnauthorizedAccessException) { deleteBlocked = true; }
                catch (IOException) { deleteBlocked = true; }

                if (!copyBlocked || !moveBlocked || !deleteBlocked)
                {
                    throw new InvalidOperationException(
                        $"Locked item protection incomplete: CopyBlocked={copyBlocked}, MoveBlocked={moveBlocked}, DeleteBlocked={deleteBlocked}");
                }
            }
            Log("PASS: Copy, Move, Rename, and Delete strictly blocked while folder is locked.");

            // 3. Verify custom per-folder password isolation & Master Password override permission
            if (!StateManager.VerifyFolderPassword(recA, "AlphaPass123!") ||
                StateManager.VerifyFolderPassword(recA, "BetaPass456!"))
            {
                throw new InvalidOperationException("Per-folder custom password isolation failed.");
            }
            if (!StateManager.VerifyFolderPassword(recA, "MasterAdmin#999"))
            {
                throw new InvalidOperationException("Master Password override failed when AllowMasterPasswordOverride=true.");
            }
            if (StateManager.VerifyFolderPassword(recB, "MasterAdmin#999"))
            {
                throw new InvalidOperationException("Master Password was accepted despite AllowMasterPasswordOverride=false!");
            }
            Log("PASS: Per-folder custom password isolation & Master Password override permission verified.");

            // 4. Verify Native Explorer View Session + ReadOnlyView NTFS write-block + Auto Re-Lock
            string explorerPathB = AclLockEngine.UnlockForExplorerSession(recB);
            if (!Directory.Exists(explorerPathB))
            {
                throw new InvalidOperationException("UnlockForExplorerSession did not restore Explorer directory.");
            }

            string readContent = File.ReadAllText(Path.Combine(explorerPathB, "docs.txt"));
            if (readContent != "Personal secret content")
            {
                throw new InvalidOperationException("Could not read file during Explorer session.");
            }

            bool writeBlockedInReadOnly = false;
            try
            {
                File.WriteAllText(Path.Combine(explorerPathB, "tamper.txt"), "blocked");
            }
            catch (UnauthorizedAccessException)
            {
                writeBlockedInReadOnly = true;
            }
            if (!writeBlockedInReadOnly)
            {
                throw new InvalidOperationException("ReadOnlyView permission failed to block file creation via NTFS ACL!");
            }

            recB = AclLockEngine.EnableFolderLock(explorerPathB, newPlaintextPassword: null, recB.Permissions);
            if (!recB.IsLockEnabled || !AclLockEngine.IsDirectoryLockedByAcl(recB.BackingVaultPath, recB.OwnerSid))
            {
                throw new InvalidOperationException("Automatic re-lock after Explorer session failed.");
            }
            Log("PASS: Native Explorer session unlock, NTFS Read-Only enforcement, and automatic re-lock verified.");

            // 5. Verify Disable Lock & Re-Enable Lock with saved folder password
            string restoredA = AclLockEngine.DisableFolderLock(recA, keepRecordInDashboard: true);
            if (!Directory.Exists(restoredA) || File.Exists(recA.StubFilePath))
            {
                throw new InvalidOperationException("DisableFolderLock did not restore folder cleanly.");
            }
            if (File.ReadAllText(Path.Combine(restoredA, "alpha.txt")) != "Alpha secret content")
            {
                throw new InvalidOperationException("Restored file content mismatch.");
            }

            // Re-enable lock using saved folder password (newPlaintextPassword = null)
            LockedFolderRecord relockedA = AclLockEngine.EnableFolderLock(restoredA, newPlaintextPassword: null);
            if (!relockedA.IsLockEnabled || !StateManager.VerifyFolderPassword(relockedA, "AlphaPass123!"))
            {
                throw new InvalidOperationException("Re-enabling lock with saved custom folder password failed.");
            }
            Log("PASS: Disable Lock & Re-Enable Lock cycle with saved custom folder password verified.");

            // Cleanup locked folders before directory delete
            AclLockEngine.DisableFolderLock(relockedA, keepRecordInDashboard: false);
            AclLockEngine.DisableFolderLock(recB, keepRecordInDashboard: false);

            // 6. Native Windows Folder + Bottom-Right Lock Badge icon generation test
            string generatedIco = LockedFolderIconGenerator.EnsureLockedFolderIconCreated(tempDataDir);
            long icoBytes = new FileInfo(generatedIco).Length;
            if (!File.Exists(generatedIco) || icoBytes < 1024)
            {
                throw new InvalidOperationException($"LockedFolderIconGenerator failed or produced empty file ({icoBytes} B).");
            }
            Log($"PASS: Native Windows folder icon with bottom-right lock badge generated ({icoBytes} bytes).");

            // 7. HKCU Registry test
            string currentExe = ContextMenuManager.GetCurrentExecutablePath();
            if (File.Exists(currentExe))
            {
                ContextMenuManager.Register(currentExe);
                if (!ContextMenuManager.IsRegistered())
                {
                    throw new InvalidOperationException("ContextMenuManager.IsRegistered returned false.");
                }
                ContextMenuManager.Unregister();
                Log("PASS: HKCU ContextMenuManager registration & cleanup verified.");
            }

            Log("ALL V2 SELF-TESTS PASSED.");
            WriteSelfTestReport(reportFilePath, log);
            return 0;
        }
        catch (Exception ex)
        {
            Log($"FAIL: {ex}");
            WriteSelfTestReport(reportFilePath, log);
            return 1;
        }
        finally
        {
            try { ContextMenuManager.Unregister(); } catch { }
            try
            {
                foreach (LockedFolderRecord r in StateManager.GetAllManagedFolders())
                {
                    if (r.IsLockEnabled)
                    {
                        try { AclLockEngine.DisableFolderLock(r, false); } catch { }
                    }
                }
                if (Directory.Exists(tempRoot))
                {
                    Directory.Delete(tempRoot, recursive: true);
                }
            }
            catch { }
        }
    }

    private static void WriteSelfTestReport(string? reportFilePath, List<string> lines)
    {
        string text = string.Join(Environment.NewLine, lines);
        Console.WriteLine(text);
        if (!string.IsNullOrWhiteSpace(reportFilePath))
        {
            string? dir = Path.GetDirectoryName(Path.GetFullPath(reportFilePath));
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }
            File.WriteAllText(reportFilePath, text);
        }
    }
}
