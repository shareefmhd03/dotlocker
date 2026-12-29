using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace VaultLock.Core;

/// <summary>
/// Lightweight, windowless background service that holds non-deletable FILE_EXECUTE handles
/// (without FILE_SHARE_DELETE) on locked .vlock items so Windows NTFS / I/O Manager blocks
/// Move and Rename operations in Explorer while locked, releasing handles on-demand during legitimate unlocks.
/// Automatically exits when zero folders are locked so no idle background process remains.
/// </summary>
public static class VaultGuardService
{
    private const string SingletonMutexName = @"Local\VaultLock_Guard_Singleton_Mutex";
    private const string SyncEventName = @"Local\VaultLock_Guard_Sync_Event";
    private const string ReleaseAllEventName = @"Local\VaultLock_Guard_ReleaseAll_Event";
    private const string ReleasedAckEventName = @"Local\VaultLock_Guard_ReleasedAck_Event";
    private const string ShutdownEventName = @"Local\VaultLock_Guard_Shutdown_Event";

    private const uint FILE_EXECUTE = 0x00000020;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint OPEN_EXISTING = 3;

    private static bool IsSelfTestMode =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("VAULTLOCK_DATA_DIR"));

    /// <summary>
    /// Ensures the windowless --guard process is running and pinning all currently locked .vlock items.
    /// </summary>
    public static void EnsureRunningAndSync()
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            if (EventWaitHandle.TryOpenExisting(SyncEventName, out EventWaitHandle? syncEvt))
            {
                using (syncEvt)
                {
                    syncEvt.Set();
                }
                return;
            }

            string exePath = ContextMenuManager.GetCurrentExecutablePath();
            if (!File.Exists(exePath))
            {
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = exePath,
                Arguments = "--guard",
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden
            });
        }
        catch
        {
            // Non-fatal
        }
    }

    /// <summary>
    /// Requests the running --guard process to release pinned handles immediately before an authorized unlock,
    /// waiting up to 500ms for acknowledgment.
    /// </summary>
    public static void ReleaseHandlesForUnlock()
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            if (!EventWaitHandle.TryOpenExisting(ReleaseAllEventName, out EventWaitHandle? relEvt))
            {
                return;
            }

            using (relEvt)
            {
                EventWaitHandle.TryOpenExisting(ReleasedAckEventName, out EventWaitHandle? ackEvt);
                using (ackEvt)
                {
                    ackEvt?.Reset();
                    relEvt.Set();
                    ackEvt?.WaitOne(500);
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    public static void NotifyResyncAfterUnlock()
    {
        if (IsSelfTestMode)
        {
            return;
        }

        try
        {
            if (EventWaitHandle.TryOpenExisting(SyncEventName, out EventWaitHandle? syncEvt))
            {
                using (syncEvt)
                {
                    syncEvt.Set();
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    public static void StopGuardProcess()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShutdownEventName, out EventWaitHandle? stopEvt))
            {
                using (stopEvt)
                {
                    stopEvt.Set();
                }
            }
        }
        catch
        {
            // Ignore
        }
    }

    /// <summary>
    /// Opens a single non-movable pin handle directly in-process (used by automated self-tests and guard loop).
    /// </summary>
    public static SafeFileHandle OpenPinHandle(string stubFilePath)
    {
        return CreateFileW(
            stubFilePath,
            FILE_EXECUTE,
            FILE_SHARE_READ, // Intentionally omits FILE_SHARE_DELETE so Move & Rename are blocked!
            IntPtr.Zero,
            OPEN_EXISTING,
            0,
            IntPtr.Zero);
    }

    /// <summary>
    /// Main loop for `VaultLock.exe --guard`.
    /// </summary>
    public static int RunGuardLoop()
    {
        using var mutex = new Mutex(true, SingletonMutexName, out bool createdNew);
        if (!createdNew)
        {
            return 0;
        }

        using var syncEvent = new EventWaitHandle(false, EventResetMode.AutoReset, SyncEventName);
        using var releaseEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ReleaseAllEventName);
        using var releasedAckEvent = new EventWaitHandle(false, EventResetMode.ManualReset, ReleasedAckEventName);
        using var shutdownEvent = new EventWaitHandle(false, EventResetMode.ManualReset, ShutdownEventName);

        var pinnedHandles = new Dictionary<string, SafeFileHandle>(StringComparer.OrdinalIgnoreCase);

        void CloseAllHandles()
        {
            foreach (SafeFileHandle h in pinnedHandles.Values)
            {
                try { h.Dispose(); } catch { }
            }
            pinnedHandles.Clear();
        }

        bool SyncHandles()
        {
            IReadOnlyList<LockedFolderRecord> locked = StateManager.GetAllManagedFolders()
                .Where(f => f.IsLockEnabled && !string.IsNullOrWhiteSpace(f.StubFilePath))
                .ToList();

            if (locked.Count == 0)
            {
                CloseAllHandles();
                return false;
            }

            var desiredPaths = new HashSet<string>(
                locked.Select(f => StateManager.NormalizePath(f.StubFilePath)),
                StringComparer.OrdinalIgnoreCase);

            // Close handles no longer needed
            foreach (string existingPath in pinnedHandles.Keys.ToList())
            {
                if (!desiredPaths.Contains(existingPath))
                {
                    try { pinnedHandles[existingPath].Dispose(); } catch { }
                    pinnedHandles.Remove(existingPath);
                }
            }

            // Open handles for newly locked stubs
            foreach (string stubPath in desiredPaths)
            {
                if (pinnedHandles.ContainsKey(stubPath) || !File.Exists(stubPath))
                {
                    continue;
                }

                SafeFileHandle handle = OpenPinHandle(stubPath);
                if (!handle.IsInvalid)
                {
                    pinnedHandles[stubPath] = handle;
                }
                else
                {
                    handle.Dispose();
                }
            }

            return pinnedHandles.Count > 0 || locked.Count > 0;
        }

        try
        {
            if (!SyncHandles())
            {
                return 0;
            }

            WaitHandle[] waitHandles = { syncEvent, releaseEvent, shutdownEvent };

            while (true)
            {
                int signaled = WaitHandle.WaitAny(waitHandles, TimeSpan.FromSeconds(10));
                if (signaled == 2) // Shutdown
                {
                    break;
                }

                if (signaled == 1) // ReleaseAll requested for unlock
                {
                    CloseAllHandles();
                    releasedAckEvent.Set();

                    // Pause briefly while the caller deletes/moves the unlocked stub, or until SyncEvent fires
                    syncEvent.WaitOne(TimeSpan.FromMilliseconds(1500));
                }

                if (!SyncHandles())
                {
                    // Zero locked folders left — exit cleanly so zero RAM/CPU is used when idle
                    break;
                }
            }

            return 0;
        }
        finally
        {
            CloseAllHandles();
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);
}
