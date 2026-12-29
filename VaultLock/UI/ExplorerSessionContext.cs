using VaultLock.Core;

namespace VaultLock.UI;

/// <summary>
/// Windowless background session monitor that lets the user browse an unlocked folder directly inside
/// native Windows File Explorer (no VaultLock viewer window on screen) and automatically re-locks
/// the folder once File Explorer closes or leaves that folder.
/// </summary>
public sealed class ExplorerSessionContext : ApplicationContext
{
    private readonly LockedFolderRecord _record;
    private readonly string _unlockedFolderPath;
    private readonly NotifyIcon _trayIcon;
    private readonly System.Windows.Forms.Timer _pollTimer;
    private readonly DateTime _startedUtc;
    private int _absentTicks;
    private bool _seenOpenInExplorer;
    private bool _exiting;

    public ExplorerSessionContext(LockedFolderRecord record, string unlockedFolderPath)
    {
        _record = record;
        _unlockedFolderPath = unlockedFolderPath;
        _startedUtc = DateTime.UtcNow;

        var menu = new ContextMenuStrip();
        menu.Items.Add($"Open \"{_record.FolderName}\" in Explorer", null, (_, _) =>
        {
            AclLockEngine.NavigateOrOpenInExplorer(_unlockedFolderPath);
        });
        menu.Items.Add("Lock Folder Now", null, (_, _) => TryRelockAndExit(forceCloseExplorer: true));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Keep Unlocked (Disable Lock)", null, (_, _) => KeepUnlockedAndExit());

        _trayIcon = new NotifyIcon
        {
            Icon = UiTheme.TryLoadAppIcon() ?? SystemIcons.Shield,
            Text = TruncateTrayText($"VaultLock: {_record.FolderName} (Open in Explorer — Click to Lock)"),
            ContextMenuStrip = menu,
            Visible = true
        };
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                TryRelockAndExit(forceCloseExplorer: true);
            }
        };

        // Navigate the user's current File Explorer window directly into the unlocked folder
        AclLockEngine.NavigateOrOpenInExplorer(_unlockedFolderPath);

        _pollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _pollTimer.Tick += OnPollTick;
        _pollTimer.Start();
    }

    private void OnPollTick(object? sender, EventArgs e)
    {
        if (_exiting)
        {
            return;
        }

        // If user already re-locked the folder via Explorer right-click or Dashboard, exit cleanly
        LockedFolderRecord? latest = StateManager.FindRecord(_record.VaultId);
        if (latest is null || latest.IsLockEnabled || !Directory.Exists(_unlockedFolderPath))
        {
            CleanupAndExit();
            return;
        }

        bool currentlyViewing = AclLockEngine.IsAnyExplorerWindowViewingPath(_unlockedFolderPath);
        if (currentlyViewing)
        {
            _seenOpenInExplorer = true;
            _absentTicks = 0;
            return;
        }

        // Allow up to 6 seconds on initial launch for File Explorer to open/navigate into the folder
        double elapsedSec = (DateTime.UtcNow - _startedUtc).TotalSeconds;
        if (!_seenOpenInExplorer && elapsedSec < 6.0)
        {
            return;
        }

        _absentTicks++;
        if (_absentTicks >= 2)
        {
            // User navigated out of the folder or closed Explorer; attempt silent re-lock
            TryRelockAndExit(forceCloseExplorer: false);
        }
    }

    private void TryRelockAndExit(bool forceCloseExplorer)
    {
        if (_exiting)
        {
            return;
        }

        try
        {
            if (forceCloseExplorer)
            {
                AclLockEngine.TryCloseExplorerWindowsForPath(_unlockedFolderPath);
            }

            LockedFolderRecord? latest = StateManager.FindRecord(_record.VaultId);
            if (latest is not null && !latest.IsLockEnabled && Directory.Exists(_unlockedFolderPath))
            {
                AclLockEngine.EnableFolderLock(_unlockedFolderPath, newPlaintextPassword: null, latest.Permissions);
            }

            CleanupAndExit();
        }
        catch (IOException)
        {
            // A file inside the folder is still open in an application (e.g., Word, PDF, video player).
            // If user clicked "Lock Folder Now" explicitly, let them know; otherwise silently wait until closed.
            if (forceCloseExplorer)
            {
                _trayIcon.ShowBalloonTip(
                    2500,
                    "VaultLock — File Still Open",
                    $"Close any open files inside \"{_record.FolderName}\" and VaultLock will lock it automatically.",
                    ToolTipIcon.Info);
            }
        }
        catch
        {
            if (forceCloseExplorer)
            {
                CleanupAndExit();
            }
        }
    }

    private void KeepUnlockedAndExit()
    {
        if (_exiting)
        {
            return;
        }

        // Remove any temporary Read-Only write-deny ACL if leaving permanently unlocked
        try
        {
            if (_record.Permissions.ReadOnlyView && Directory.Exists(_unlockedFolderPath))
            {
                AclLockEngine.UnlockDirectory(_unlockedFolderPath, (FileAttributes)_record.OriginalAttributes, _record.OwnerSid);
            }
        }
        catch
        {
            // Ignore
        }

        CleanupAndExit();
    }

    private void CleanupAndExit()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _pollTimer.Stop();
        _pollTimer.Dispose();
        _trayIcon.Visible = false;
        _trayIcon.Dispose();
        ExitThread();
    }

    private static string TruncateTrayText(string text)
        => text.Length <= 63 ? text : text[..60] + "...";
}
