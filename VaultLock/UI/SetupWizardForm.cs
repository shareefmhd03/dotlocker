using System.Diagnostics;
using VaultLock.Core;

namespace VaultLock.UI;

/// <summary>
/// Clean dark-mode Setup Wizard launched when running VaultLock-Setup.exe (or VaultLock.exe --setup).
/// Installs VaultLock into %LocalAppData%\VaultLock\bin\VaultLock.exe without requiring UAC elevation.
/// </summary>
public sealed class SetupWizardForm : Form
{
    private readonly CheckBox _chkContextMenu;
    private readonly CheckBox _chkStartMenuShortcut;
    private readonly CheckBox _chkDesktopShortcut;
    private readonly CheckBox _chkLaunchDashboard;
    private readonly Label _lblStatus;
    private readonly Button _btnInstall;
    private readonly Button _btnUninstall;

    public SetupWizardForm()
    {
        UiTheme.ApplyDarkWindowChrome(this);

        bool alreadyInstalled = File.Exists(StateManager.InstalledExePath) || ContextMenuManager.IsRegistered();

        Text = "VaultLock Setup Wizard";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 430);

        // Header
        var lblBadge = new Label
        {
            Text = "ZERO-UAC PERSONAL INSTALLER",
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
            ForeColor = UiTheme.AccentPrimaryHover,
            AutoSize = true,
            Location = new Point(28, 22)
        };

        var lblTitle = new Label
        {
            Text = alreadyInstalled ? "Update or Repair VaultLock" : "Install VaultLock on Windows",
            Font = UiTheme.CreateFont(16f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(26, 42)
        };

        var lblDesc = new Label
        {
            Text = "Installs VaultLock into your user profile with zero Administrator / UAC prompts and adds instant folder locking to the Windows Explorer right-click menu.",
            Font = UiTheme.CreateFont(9.25f),
            ForeColor = UiTheme.TextSecondary,
            MaximumSize = new Size(504, 0),
            AutoSize = true,
            Location = new Point(28, 78)
        };

        // Destination card
        var destCard = new Panel
        {
            Location = new Point(28, 128),
            Size = new Size(504, 58),
            BackColor = UiTheme.BgSurface
        };
        destCard.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, destCard.Width - 1, destCard.Height - 1);
        };

        var lblDestHeader = new Label
        {
            Text = "INSTALL LOCATION",
            Font = UiTheme.CreateFont(7.75f, FontStyle.Bold),
            ForeColor = UiTheme.TextMuted,
            AutoSize = true,
            Location = new Point(14, 9)
        };
        var lblDestPath = new Label
        {
            Text = StateManager.InstalledExePath,
            Font = UiTheme.CreateFont(9f, FontStyle.Regular),
            ForeColor = UiTheme.TextPrimary,
            Location = new Point(14, 29),
            Size = new Size(476, 20),
            AutoEllipsis = true
        };
        destCard.Controls.Add(lblDestHeader);
        destCard.Controls.Add(lblDestPath);

        // Options card
        var optionsCard = new Panel
        {
            Location = new Point(28, 198),
            Size = new Size(504, 138),
            BackColor = UiTheme.BgSurface
        };
        optionsCard.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, optionsCard.Width - 1, optionsCard.Height - 1);
        };

        _chkContextMenu = CreateOptionCheck(
            "Add \"Lock / Unlock with VaultLock\" to Windows Explorer right-click menu",
            16, 14, isChecked: true);
        _chkStartMenuShortcut = CreateOptionCheck(
            "Create Start Menu shortcut (VaultLock)",
            16, 44, isChecked: true);
        _chkDesktopShortcut = CreateOptionCheck(
            "Create Desktop shortcut",
            16, 74, isChecked: true);
        _chkLaunchDashboard = CreateOptionCheck(
            "Launch VaultLock Dashboard after installation (to set Master Password)",
            16, 104, isChecked: true);

        optionsCard.Controls.Add(_chkContextMenu);
        optionsCard.Controls.Add(_chkStartMenuShortcut);
        optionsCard.Controls.Add(_chkDesktopShortcut);
        optionsCard.Controls.Add(_chkLaunchDashboard);

        _lblStatus = new Label
        {
            Text = alreadyInstalled ? "Existing VaultLock installation detected." : "Ready to install.",
            Font = UiTheme.CreateFont(8.75f),
            ForeColor = UiTheme.TextMuted,
            Location = new Point(28, 346),
            Size = new Size(504, 20),
            AutoEllipsis = true
        };

        _btnUninstall = UiTheme.CreateStyledButton(
            "Uninstall",
            Color.FromArgb(127, 29, 29),
            Color.FromArgb(153, 27, 27),
            Color.FromArgb(254, 226, 226),
            width: 112,
            height: 38,
            borderColor: Color.FromArgb(185, 28, 28));
        _btnUninstall.Location = new Point(28, 374);
        _btnUninstall.Visible = alreadyInstalled;
        _btnUninstall.Click += OnUninstallClicked;

        var btnCancel = UiTheme.CreateStyledButton(
            "Cancel",
            UiTheme.BgSurface,
            UiTheme.BgSurfaceHover,
            UiTheme.TextSecondary,
            width: 110,
            height: 38,
            borderColor: UiTheme.BorderSubtle);
        btnCancel.Location = new Point(256, 374);
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Click += (_, _) => Close();

        _btnInstall = UiTheme.CreateStyledButton(
            alreadyInstalled ? "Update / Repair" : "Install VaultLock",
            UiTheme.AccentSuccess,
            UiTheme.AccentSuccessHover,
            Color.FromArgb(10, 15, 24),
            width: 156,
            height: 38);
        _btnInstall.Location = new Point(376, 374);
        _btnInstall.Click += OnInstallClicked;

        Controls.Add(lblBadge);
        Controls.Add(lblTitle);
        Controls.Add(lblDesc);
        Controls.Add(destCard);
        Controls.Add(optionsCard);
        Controls.Add(_lblStatus);
        Controls.Add(_btnUninstall);
        Controls.Add(btnCancel);
        Controls.Add(_btnInstall);

        AcceptButton = _btnInstall;
        CancelButton = btnCancel;
    }

    private static CheckBox CreateOptionCheck(string label, int x, int y, bool isChecked)
    {
        return new CheckBox
        {
            Text = label,
            Checked = isChecked,
            Font = UiTheme.CreateFont(9.15f),
            ForeColor = UiTheme.TextPrimary,
            BackColor = UiTheme.BgSurface,
            AutoSize = true,
            Location = new Point(x, y),
            Cursor = Cursors.Hand
        };
    }

    private void OnInstallClicked(object? sender, EventArgs e)
    {
        try
        {
            _btnInstall.Enabled = false;
            _lblStatus.Text = "Installing VaultLock files and registering shell integration...";
            _lblStatus.ForeColor = UiTheme.AccentPrimaryHover;
            Application.DoEvents();

            string installedExe = ContextMenuManager.InstallAndRegister(
                createStartMenuShortcut: _chkStartMenuShortcut.Checked,
                createDesktopShortcut: _chkDesktopShortcut.Checked,
                registerContextMenu: _chkContextMenu.Checked);

            _lblStatus.Text = "Installation completed successfully!";
            _lblStatus.ForeColor = UiTheme.AccentSuccessHover;

            if (_chkLaunchDashboard.Checked && File.Exists(installedExe))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = installedExe,
                    UseShellExecute = true
                });
            }
            else
            {
                MessageBox.Show(
                    this,
                    $"VaultLock has been installed to:\n{installedExe}\n\n" +
                    "Right-click any folder in Windows Explorer and choose \"Lock / Unlock with VaultLock\".",
                    "VaultLock Setup Complete",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
            }

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            _btnInstall.Enabled = true;
            _lblStatus.Text = "Installation failed.";
            _lblStatus.ForeColor = UiTheme.AccentDangerHover;
            MessageBox.Show(
                this,
                $"Setup encountered an error:\n\n{ex.Message}",
                "VaultLock Setup Error",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }

    private void OnUninstallClicked(object? sender, EventArgs e)
    {
        int lockedCount = StateManager.GetAllManagedFolders().Count(f => f.IsLockEnabled);
        if (lockedCount > 0)
        {
            MessageBox.Show(
                this,
                $"You still have {lockedCount} locked folder(s).\n\n" +
                "Please open the VaultLock Dashboard and unlock your folders (or run Emergency Restore) before uninstalling so you do not leave folders locked.",
                "Locked Folders Detected",
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
            return;
        }

        DialogResult confirm = MessageBox.Show(
            this,
            "Remove VaultLock from the Windows Explorer right-click menu and shortcuts?",
            "Uninstall VaultLock",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Question);

        if (confirm != DialogResult.Yes)
        {
            return;
        }

        try
        {
            ContextMenuManager.Unregister(removeShortcuts: true);
            ContextMenuManager.TryUnregisterWindowsUninstallEntry();
            MessageBox.Show(
                this,
                "VaultLock Explorer integration and shortcuts have been removed.",
                "VaultLock Uninstalled",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show(
                this,
                $"Uninstall encountered an error:\n{ex.Message}",
                "VaultLock",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
