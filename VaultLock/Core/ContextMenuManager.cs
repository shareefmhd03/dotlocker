using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace VaultLock.Core;

/// <summary>
/// Manages per-user Windows Explorer integration under HKEY_CURRENT_USER\Software\Classes (zero UAC):
/// 1. Directory\shell\VaultLock ("Lock Folder with VaultLock" on unlocked folders)
/// 2. .vlock / VaultLock.ProtectedFolder (Double-click to prompt password & view items,
///    plus right-click "Disable Lock" and "Change Folder Password...")
/// </summary>
public static class ContextMenuManager
{
    public const string DefaultShellKeyPath = @"Software\Classes\Directory\shell\VaultLock";
    public const string DefaultExtensionKeyPath = @"Software\Classes\.vlock";
    public const string DefaultProgId = "VaultLock.ProtectedFolder";
    public const string DefaultProgIdKeyPath = @"Software\Classes\VaultLock.ProtectedFolder";
    public const string DefaultUninstallKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\VaultLock";
    public const string MenuCaption = "Lock Folder with VaultLock";

    private static string ShellKeyPath
    {
        get
        {
            string? overrideKey = Environment.GetEnvironmentVariable("VAULTLOCK_REGISTRY_SUBKEY");
            return string.IsNullOrWhiteSpace(overrideKey) ? DefaultShellKeyPath : overrideKey;
        }
    }

    private static string CommandKeyPath => $@"{ShellKeyPath}\command";

    private static bool IsSelfTestMode =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VAULTLOCK_REGISTRY_SUBKEY"));

    public static string GetCurrentExecutablePath()
    {
        string? processPath = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(processPath) &&
            !Path.GetFileName(processPath).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return Path.GetFullPath(processPath);
        }

        return Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "VaultLock.exe"));
    }

    public static string InstallAndRegister(
        bool createStartMenuShortcut = true,
        bool createDesktopShortcut = false,
        bool registerContextMenu = true)
    {
        string currentExe = GetCurrentExecutablePath();
        string targetExe = currentExe;

        if (File.Exists(currentExe))
        {
            string installDir = StateManager.InstallDirectory;
            string installedExe = StateManager.InstalledExePath;
            Directory.CreateDirectory(installDir);

            if (!string.Equals(
                    StateManager.NormalizePath(currentExe),
                    StateManager.NormalizePath(installedExe),
                    StringComparison.OrdinalIgnoreCase))
            {
                // Stop any running --guard process briefly before replacing VaultLock.exe
                VaultGuardService.StopGuardProcess();
                Thread.Sleep(180);

                string runtimeConfig = Path.ChangeExtension(currentExe, ".runtimeconfig.json");
                string dllFile = Path.ChangeExtension(currentExe, ".dll");
                string depsFile = Path.ChangeExtension(currentExe, ".deps.json");

                File.Copy(currentExe, installedExe, overwrite: true);

                if (File.Exists(runtimeConfig) && File.Exists(dllFile))
                {
                    File.Copy(runtimeConfig, Path.ChangeExtension(installedExe, ".runtimeconfig.json"), overwrite: true);
                    File.Copy(dllFile, Path.ChangeExtension(installedExe, ".dll"), overwrite: true);
                    if (File.Exists(depsFile))
                    {
                        File.Copy(depsFile, Path.ChangeExtension(installedExe, ".deps.json"), overwrite: true);
                    }
                }
            }

            targetExe = installedExe;
        }

        if (registerContextMenu)
        {
            Register(targetExe);
        }

        TryRegisterStartupGuard(targetExe);
        TryRegisterWindowsUninstallEntry(targetExe);
        VaultGuardService.EnsureRunningAndSync();

        if (createStartMenuShortcut)
        {
            TryCreateStartMenuShortcut(targetExe);
        }

        if (createDesktopShortcut)
        {
            TryCreateDesktopShortcut(targetExe);
        }

        return targetExe;
    }

    /// <summary>
    /// Registers both the folder right-click menu ("Lock Folder with VaultLock")
    /// and the .vlock double-click / right-click shell handler under HKCU\Software\Classes.
    /// </summary>
    public static void Register(string? executablePath = null)
    {
        string exePath = string.IsNullOrWhiteSpace(executablePath)
            ? GetCurrentExecutablePath()
            : Path.GetFullPath(executablePath);

        if (!File.Exists(exePath))
        {
            throw new FileNotFoundException("VaultLock executable not found at registration path.", exePath);
        }

        string iconValue = $"\"{exePath}\",0";

        // 1. Register Directory right-click verb ("Lock Folder with VaultLock")
        using (RegistryKey shellKey = Registry.CurrentUser.CreateSubKey(ShellKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Failed to create HKCU\\{ShellKeyPath}."))
        {
            shellKey.SetValue(null, MenuCaption, RegistryValueKind.String);
            shellKey.SetValue("Icon", iconValue, RegistryValueKind.String);
        }

        using (RegistryKey commandKey = Registry.CurrentUser.CreateSubKey(CommandKeyPath, writable: true)
            ?? throw new InvalidOperationException($"Failed to create HKCU\\{CommandKeyPath}."))
        {
            commandKey.SetValue(null, $"\"{exePath}\" --folder \"%1\"", RegistryValueKind.String);
        }

        // 2. Register .vlock shell item class (skipped during isolated self-test override)
        if (!IsSelfTestMode)
        {
            string iconDir = Path.GetDirectoryName(exePath) ?? StateManager.InstallDirectory;
            string folderBadgeIconValue = iconValue;
            try
            {
                string folderBadgeIcoPath = LockedFolderIconGenerator.EnsureLockedFolderIconCreated(iconDir);
                folderBadgeIconValue = $"\"{folderBadgeIcoPath}\",0";
            }
            catch
            {
                // Fallback to app icon only if icon generation fails
            }

            using (RegistryKey extKey = Registry.CurrentUser.CreateSubKey(DefaultExtensionKeyPath, writable: true)
                ?? throw new InvalidOperationException($"Failed to create HKCU\\{DefaultExtensionKeyPath}."))
            {
                extKey.SetValue(null, DefaultProgId, RegistryValueKind.String);
            }

            using (RegistryKey progKey = Registry.CurrentUser.CreateSubKey(DefaultProgIdKeyPath, writable: true)
                ?? throw new InvalidOperationException($"Failed to create HKCU\\{DefaultProgIdKeyPath}."))
            {
                progKey.SetValue(null, "Locked Folder", RegistryValueKind.String);
                // Hide .vlock extension in Explorer so locked "Photos.vlock" displays simply as "Photos"
                progKey.SetValue("NeverShowExt", string.Empty, RegistryValueKind.String);
            }

            using (RegistryKey iconKey = Registry.CurrentUser.CreateSubKey($@"{DefaultProgIdKeyPath}\DefaultIcon", writable: true)!)
            {
                iconKey.SetValue(null, folderBadgeIconValue, RegistryValueKind.String);
            }

            using (RegistryKey shellRoot = Registry.CurrentUser.CreateSubKey($@"{DefaultProgIdKeyPath}\shell", writable: true)!)
            {
                shellRoot.SetValue(null, "open", RegistryValueKind.String);
            }

            // Default Double-Click Verb: Prompt Password & View Contents
            RegisterVerb(
                $@"{DefaultProgIdKeyPath}\shell\open",
                "Open / View Folder Contents",
                iconValue,
                $"\"{exePath}\" --open \"%1\"");

            // Secondary Right-Click Verb: Disable Lock (Unlock Folder)
            RegisterVerb(
                $@"{DefaultProgIdKeyPath}\shell\disablelock",
                "Disable Lock (Unlock Folder)",
                iconValue,
                $"\"{exePath}\" --disable-lock \"%1\"");

            // Tertiary Right-Click Verb: Change Folder Password
            RegisterVerb(
                $@"{DefaultProgIdKeyPath}\shell\changepass",
                "Change Folder Password...",
                iconValue,
                $"\"{exePath}\" --change-pass \"%1\"");
        }

        if (!IsRegistered(out string? registeredExe) ||
            !string.Equals(registeredExe, exePath, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Registry verification failed after writing VaultLock shell keys.");
        }

        NotifyShellAssociationChanged();
    }

    private static void RegisterVerb(string verbKeyPath, string caption, string iconValue, string commandValue)
    {
        using (RegistryKey verbKey = Registry.CurrentUser.CreateSubKey(verbKeyPath, writable: true)!)
        {
            verbKey.SetValue(null, caption, RegistryValueKind.String);
            verbKey.SetValue("Icon", iconValue, RegistryValueKind.String);
        }

        using (RegistryKey cmdKey = Registry.CurrentUser.CreateSubKey($@"{verbKeyPath}\command", writable: true)!)
        {
            cmdKey.SetValue(null, commandValue, RegistryValueKind.String);
        }
    }

    public static void Unregister(bool removeShortcuts = false)
    {
        DeleteTreeSafe(ShellKeyPath);

        if (!IsSelfTestMode)
        {
            VaultGuardService.StopGuardProcess();
            TryUnregisterStartupGuard();
            DeleteTreeSafe(DefaultExtensionKeyPath);
            DeleteTreeSafe(DefaultProgIdKeyPath);
        }

        if (IsRegistered())
        {
            throw new InvalidOperationException("Failed to remove VaultLock context menu registry keys.");
        }

        if (removeShortcuts)
        {
            TryDeleteFile(GetStartMenuShortcutPath());
            TryDeleteFile(GetDesktopShortcutPath());
        }

        NotifyShellAssociationChanged();
    }

    public static void TryRegisterStartupGuard(string installedExePath)
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            using RegistryKey? runKey = Registry.CurrentUser.CreateSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                writable: true);
            runKey?.SetValue("VaultLockGuard", $"\"{installedExePath}\" --guard", RegistryValueKind.String);
        }
        catch
        {
            // Non-fatal
        }
    }

    public static void TryUnregisterStartupGuard()
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            using RegistryKey? runKey = Registry.CurrentUser.OpenSubKey(
                @"Software\Microsoft\Windows\CurrentVersion\Run",
                writable: true);
            runKey?.DeleteValue("VaultLockGuard", throwOnMissingValue: false);
        }
        catch
        {
            // Non-fatal
        }
    }

    private static void DeleteTreeSafe(string subKeyPath)
    {
        using RegistryKey? existing = Registry.CurrentUser.OpenSubKey(subKeyPath, writable: false);
        if (existing is not null)
        {
            existing.Close();
            Registry.CurrentUser.DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
        }
    }

    public static bool IsRegistered() => IsRegistered(out _);

    public static bool IsRegistered(out string? registeredExecutablePath)
    {
        registeredExecutablePath = null;

        try
        {
            using RegistryKey? shellKey = Registry.CurrentUser.OpenSubKey(ShellKeyPath, writable: false);
            using RegistryKey? commandKey = Registry.CurrentUser.OpenSubKey(CommandKeyPath, writable: false);

            if (shellKey is null || commandKey is null)
            {
                return false;
            }

            string? label = shellKey.GetValue(null) as string;
            string? command = commandKey.GetValue(null) as string;

            if (string.IsNullOrWhiteSpace(label) || string.IsNullOrWhiteSpace(command))
            {
                return false;
            }

            string trimmed = command.Trim();
            if (trimmed.StartsWith('"'))
            {
                int closingQuote = trimmed.IndexOf('"', 1);
                if (closingQuote > 1)
                {
                    registeredExecutablePath = trimmed.Substring(1, closingQuote - 1);
                }
            }
            else
            {
                int firstSpace = trimmed.IndexOf(' ');
                registeredExecutablePath = firstSpace > 0 ? trimmed.Substring(0, firstSpace) : trimmed;
            }

            return !string.IsNullOrWhiteSpace(registeredExecutablePath) &&
                   File.Exists(registeredExecutablePath);
        }
        catch
        {
            return false;
        }
    }

    public static void TryRegisterWindowsUninstallEntry(string installedExePath)
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            using RegistryKey? uninstallKey = Registry.CurrentUser.CreateSubKey(DefaultUninstallKeyPath, writable: true);
            if (uninstallKey is null)
            {
                return;
            }

            int sizeKb = File.Exists(installedExePath)
                ? (int)Math.Max(1, new FileInfo(installedExePath).Length / 1024)
                : 70000;

            uninstallKey.SetValue("DisplayName", "VaultLock Personal Folder Locker", RegistryValueKind.String);
            uninstallKey.SetValue("DisplayVersion", "2.0.0", RegistryValueKind.String);
            uninstallKey.SetValue("Publisher", "VaultLock", RegistryValueKind.String);
            uninstallKey.SetValue("DisplayIcon", $"\"{installedExePath}\",0", RegistryValueKind.String);
            uninstallKey.SetValue("InstallLocation", Path.GetDirectoryName(installedExePath) ?? string.Empty, RegistryValueKind.String);
            uninstallKey.SetValue("UninstallString", $"\"{installedExePath}\" --uninstall", RegistryValueKind.String);
            uninstallKey.SetValue("NoModify", 1, RegistryValueKind.DWord);
            uninstallKey.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            uninstallKey.SetValue("EstimatedSize", sizeKb, RegistryValueKind.DWord);
        }
        catch
        {
            // Ignore
        }
    }

    public static void TryUnregisterWindowsUninstallEntry()
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(DefaultUninstallKeyPath, throwOnMissingSubKey: false);
        }
        catch
        {
            // Ignore
        }
    }

    public static bool TryCreateDesktopShortcut(string? targetExe = null)
    {
        string exe = string.IsNullOrWhiteSpace(targetExe)
            ? (IsRegistered(out string? regExe) && !string.IsNullOrWhiteSpace(regExe) ? regExe : GetCurrentExecutablePath())
            : targetExe;

        return TryCreateShortcut(GetDesktopShortcutPath(), exe, "Manage VaultLock folders, passwords, and permissions");
    }

    public static bool TryCreateStartMenuShortcut(string? targetExe = null)
    {
        string exe = string.IsNullOrWhiteSpace(targetExe)
            ? (IsRegistered(out string? regExe) && !string.IsNullOrWhiteSpace(regExe) ? regExe : GetCurrentExecutablePath())
            : targetExe;

        return TryCreateShortcut(GetStartMenuShortcutPath(), exe, "VaultLock Personal Folder Locker Dashboard");
    }

    private static string GetStartMenuShortcutPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "VaultLock.lnk");

    private static string GetDesktopShortcutPath()
        => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "VaultLock.lnk");

    private static bool TryCreateShortcut(string shortcutPath, string targetExePath, string description)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(shortcutPath) || !File.Exists(targetExePath))
            {
                return false;
            }

            Type? shellType = Type.GetTypeFromProgID("WScript.Shell");
            if (shellType is null)
            {
                return false;
            }

            object? shell = Activator.CreateInstance(shellType);
            if (shell is null)
            {
                return false;
            }

            try
            {
                object? shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });

                if (shortcut is null)
                {
                    return false;
                }

                Type shortcutType = shortcut.GetType();
                shortcutType.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetExePath });
                shortcutType.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { Path.GetDirectoryName(targetExePath) ?? string.Empty });
                shortcutType.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                shortcutType.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { $"{targetExePath},0" });
                shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, Array.Empty<object>());

                if (Marshal.IsComObject(shortcut))
                {
                    Marshal.FinalReleaseComObject(shortcut);
                }

                return File.Exists(shortcutPath);
            }
            finally
            {
                if (Marshal.IsComObject(shell))
                {
                    Marshal.FinalReleaseComObject(shell);
                }
            }
        }
        catch
        {
            return false;
        }
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Ignore
        }
    }

    private static void NotifyShellAssociationChanged()
    {
        try
        {
            const uint SHCNE_ASSOCCHANGED = 0x08000000;
            const uint SHCNF_IDLIST = 0x0000;
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
        }
        catch
        {
            // Ignore
        }
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
