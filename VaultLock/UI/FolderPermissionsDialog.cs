using VaultLock.Core;

namespace VaultLock.UI;

/// <summary>
/// Master Dashboard modal for managing per-folder permissions (Read-Only mode, Master Password override,
/// Stealth visibility) and optionally resetting the folder's custom password.
/// </summary>
public sealed class FolderPermissionsDialog : Form
{
    private readonly CheckBox _chkReadOnly;
    private readonly CheckBox _chkAllowMasterOverride;
    private readonly CheckBox _chkStealthHide;
    private readonly TextBox _txtNewFolderPass;
    private readonly TextBox _txtConfirmFolderPass;
    private readonly Label _lblError;

    public FolderPermissions UpdatedPermissions { get; private set; }
    public string? NewCustomPassword { get; private set; }

    public FolderPermissionsDialog(LockedFolderRecord record)
    {
        UpdatedPermissions = new FolderPermissions
        {
            ReadOnlyView = record.Permissions.ReadOnlyView,
            AllowMasterPasswordOverride = record.Permissions.AllowMasterPasswordOverride,
            StealthHideStub = record.Permissions.StealthHideStub
        };

        UiTheme.ApplyDarkWindowChrome(this);

        Text = $"Folder Permissions & Password — {record.FolderName}";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;

        int w = 510;
        int y = 20;

        var lblTitle = new Label
        {
            Text = $"Manage \"{record.FolderName}\"",
            Font = UiTheme.CreateFont(14f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(24, y)
        };
        Controls.Add(lblTitle);
        y += 30;

        var lblPath = new Label
        {
            Text = record.Path,
            Font = UiTheme.CreateFont(8.5f),
            ForeColor = UiTheme.TextMuted,
            Location = new Point(24, y),
            Size = new Size(w - 48, 18),
            AutoEllipsis = true
        };
        Controls.Add(lblPath);
        y += 28;

        // Permissions Box
        var permBox = new Panel
        {
            Location = new Point(24, y),
            Size = new Size(w - 48, 134),
            BackColor = UiTheme.BgSurface
        };
        permBox.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, permBox.Width - 1, permBox.Height - 1);
        };

        var lblPermHeader = new Label
        {
            Text = "FOLDER ACCESS PERMISSIONS",
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
            ForeColor = UiTheme.AccentPrimaryHover,
            AutoSize = true,
            Location = new Point(14, 10)
        };

        _chkReadOnly = CreateOptionCheck(
            "Read-Only Viewing (Allow viewing/opening items; block deleting or modifying)",
            14, 34, record.Permissions.ReadOnlyView);
        _chkAllowMasterOverride = CreateOptionCheck(
            "Allow Master Password to also open/unlock this folder in Explorer",
            14, 66, record.Permissions.AllowMasterPasswordOverride);
        _chkStealthHide = CreateOptionCheck(
            "Stealth Hide in Explorer (Hide locked folder completely; open via Dashboard)",
            14, 98, record.Permissions.StealthHideStub);

        permBox.Controls.Add(lblPermHeader);
        permBox.Controls.Add(_chkReadOnly);
        permBox.Controls.Add(_chkAllowMasterOverride);
        permBox.Controls.Add(_chkStealthHide);
        Controls.Add(permBox);
        y += 150;

        // Optional Folder Password Reset Section
        var lblResetHeader = new Label
        {
            Text = "RESET CUSTOM FOLDER PASSWORD (OPTIONAL — LEAVE BLANK TO KEEP CURRENT)",
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
            ForeColor = UiTheme.TextMuted,
            AutoSize = true,
            Location = new Point(24, y)
        };
        Controls.Add(lblResetHeader);
        y += 22;

        _txtNewFolderPass = CreateInput(24, y, (w - 58) / 2, "New folder password");
        _txtConfirmFolderPass = CreateInput(24 + (w - 58) / 2 + 10, y, (w - 58) / 2, "Confirm new password");
        y += 44;

        _lblError = new Label
        {
            Text = string.Empty,
            Font = UiTheme.CreateFont(8.75f, FontStyle.Bold),
            ForeColor = UiTheme.AccentDangerHover,
            Location = new Point(24, y),
            Size = new Size(w - 48, 20),
            Visible = false
        };
        Controls.Add(_lblError);
        y += 28;

        var btnCancel = UiTheme.CreateStyledButton(
            "Cancel",
            UiTheme.BgSurface,
            UiTheme.BgSurfaceHover,
            UiTheme.TextSecondary,
            width: 112,
            height: 38,
            borderColor: UiTheme.BorderSubtle);
        btnCancel.Location = new Point(w - 24 - 148 - 10 - 112, y);
        btnCancel.DialogResult = DialogResult.Cancel;

        var btnSave = UiTheme.CreateStyledButton(
            "Save Changes",
            UiTheme.AccentSuccess,
            UiTheme.AccentSuccessHover,
            Color.FromArgb(10, 15, 24),
            width: 148,
            height: 38);
        btnSave.Location = new Point(w - 24 - 148, y);
        btnSave.Click += OnSaveClicked;

        Controls.Add(btnCancel);
        Controls.Add(btnSave);

        AcceptButton = btnSave;
        CancelButton = btnCancel;
        ClientSize = new Size(w, y + 58);
    }

    private static CheckBox CreateOptionCheck(string text, int x, int y, bool isChecked)
    {
        return new CheckBox
        {
            Text = text,
            Checked = isChecked,
            Font = UiTheme.CreateFont(8.85f),
            ForeColor = UiTheme.TextPrimary,
            BackColor = UiTheme.BgSurface,
            AutoSize = true,
            Location = new Point(x, y),
            Cursor = Cursors.Hand
        };
    }

    private TextBox CreateInput(int x, int y, int width, string placeholder)
    {
        var host = new Panel
        {
            Location = new Point(x, y),
            Size = new Size(width, 34),
            BackColor = UiTheme.BgInput,
            Padding = new Padding(8, 7, 8, 5)
        };
        host.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, host.Width - 1, host.Height - 1);
        };

        var tb = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(9.5f),
            UseSystemPasswordChar = true,
            PlaceholderText = placeholder,
            Dock = DockStyle.Fill
        };
        tb.TextChanged += (_, _) => _lblError.Visible = false;
        host.Controls.Add(tb);
        Controls.Add(host);
        return tb;
    }

    private void OnSaveClicked(object? sender, EventArgs e)
    {
        string newPass = _txtNewFolderPass.Text;
        string confirmPass = _txtConfirmFolderPass.Text;

        if (!string.IsNullOrEmpty(newPass) || !string.IsNullOrEmpty(confirmPass))
        {
            if (newPass.Length < 4)
            {
                _lblError.Text = "Folder password must be at least 4 characters.";
                _lblError.Visible = true;
                return;
            }

            if (!string.Equals(newPass, confirmPass, StringComparison.Ordinal))
            {
                _lblError.Text = "New password and confirmation do not match.";
                _lblError.Visible = true;
                return;
            }

            NewCustomPassword = newPass;
        }

        UpdatedPermissions = new FolderPermissions
        {
            ReadOnlyView = _chkReadOnly.Checked,
            AllowMasterPasswordOverride = _chkAllowMasterOverride.Checked,
            StealthHideStub = _chkStealthHide.Checked
        };

        DialogResult = DialogResult.OK;
        Close();
    }
}
