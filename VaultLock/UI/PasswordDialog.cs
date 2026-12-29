namespace VaultLock.UI;

public enum PasswordDialogMode
{
    UnlockOrVerify,
    SetupPassword,
    ChangePassword
}

/// <summary>
/// Clean dark-mode WinForms modal for custom Folder Password and Master Password entry,
/// initial creation, and password rotation. Centered on screen; Enter submits, Escape cancels.
/// </summary>
public sealed class PasswordDialog : Form
{
    private readonly PasswordDialogMode _mode;
    private readonly Func<string, bool>? _passwordVerifier;
    private readonly TextBox? _txtCurrentPassword;
    private readonly TextBox _txtPrimaryPassword;
    private readonly TextBox? _txtConfirmPassword;
    private readonly Label _lblError;
    private readonly Button _btnToggleVisibility;
    private bool _passwordsVisible;
    private int _failedAttempts;

    public string EnteredPassword { get; private set; } = string.Empty;
    public bool SecondaryLinkClicked { get; private set; }

    public PasswordDialog(
        PasswordDialogMode mode,
        string title,
        string subtitle,
        string? targetFolderPath = null,
        string primaryButtonText = "Continue",
        Func<string, bool>? passwordVerifier = null,
        bool topMost = false,
        string passwordNoun = "Password",
        string? secondaryLinkText = null)
    {
        _mode = mode;
        _passwordVerifier = passwordVerifier;

        UiTheme.ApplyDarkWindowChrome(this);

        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        TopMost = topMost;

        int clientWidth = 468;
        int y = 22;

        // Header Title
        var lblHeading = new Label
        {
            Text = title,
            Font = UiTheme.CreateFont(14f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(24, y)
        };
        Controls.Add(lblHeading);
        y += 32;

        // Subtitle
        var lblSubtitle = new Label
        {
            Text = subtitle,
            Font = UiTheme.CreateFont(9.25f),
            ForeColor = UiTheme.TextSecondary,
            MaximumSize = new Size(clientWidth - 48, 0),
            AutoSize = true,
            Location = new Point(24, y)
        };
        Controls.Add(lblSubtitle);
        y += lblSubtitle.PreferredHeight + 14;

        // Target Folder Pill
        if (!string.IsNullOrWhiteSpace(targetFolderPath))
        {
            var folderPanel = new Panel
            {
                Location = new Point(24, y),
                Size = new Size(clientWidth - 48, 48),
                BackColor = UiTheme.BgSurface
            };
            folderPanel.Paint += (_, e) =>
            {
                using var pen = new Pen(UiTheme.BorderSubtle, 1f);
                e.Graphics.DrawRectangle(pen, 0, 0, folderPanel.Width - 1, folderPanel.Height - 1);
            };

            string folderName = Path.GetFileName(targetFolderPath.TrimEnd(Path.DirectorySeparatorChar));
            if (folderName.EndsWith(".vlock", StringComparison.OrdinalIgnoreCase))
            {
                folderName = Path.GetFileNameWithoutExtension(folderName);
            }
            if (string.IsNullOrWhiteSpace(folderName))
            {
                folderName = targetFolderPath;
            }

            var lblFolderName = new Label
            {
                Text = $"📁  {folderName}",
                Font = UiTheme.CreateFont(9.5f, FontStyle.Bold),
                ForeColor = UiTheme.AccentPrimaryHover,
                Location = new Point(12, 6),
                Size = new Size(folderPanel.Width - 24, 18),
                AutoEllipsis = true
            };

            var lblFolderPath = new Label
            {
                Text = targetFolderPath,
                Font = UiTheme.CreateFont(8.25f),
                ForeColor = UiTheme.TextMuted,
                Location = new Point(12, 25),
                Size = new Size(folderPanel.Width - 24, 16),
                AutoEllipsis = true
            };

            folderPanel.Controls.Add(lblFolderName);
            folderPanel.Controls.Add(lblFolderPath);
            Controls.Add(folderPanel);
            y += 60;
        }

        // Current Password field (ChangePassword mode)
        if (_mode == PasswordDialogMode.ChangePassword)
        {
            Controls.Add(CreateFieldLabel($"Current {passwordNoun}", 24, y));
            y += 22;
            _txtCurrentPassword = CreatePasswordInputBox(24, y, clientWidth - 48);
            y += 42;
        }

        string primaryLabelText = _mode switch
        {
            PasswordDialogMode.SetupPassword => $"Set {passwordNoun}",
            PasswordDialogMode.ChangePassword => $"New {passwordNoun}",
            _ => passwordNoun
        };

        Controls.Add(CreateFieldLabel(primaryLabelText, 24, y));

        _btnToggleVisibility = new Button
        {
            Text = "Show",
            FlatStyle = FlatStyle.Flat,
            BackColor = UiTheme.BgWindow,
            ForeColor = UiTheme.AccentPrimaryHover,
            Font = UiTheme.CreateFont(8.5f, FontStyle.Bold),
            Size = new Size(54, 22),
            Location = new Point(clientWidth - 24 - 54, y - 2),
            Cursor = Cursors.Hand,
            TabStop = false
        };
        _btnToggleVisibility.FlatAppearance.BorderSize = 0;
        _btnToggleVisibility.FlatAppearance.MouseOverBackColor = UiTheme.BgSurface;
        _btnToggleVisibility.Click += (_, _) => TogglePasswordVisibility();
        Controls.Add(_btnToggleVisibility);

        y += 22;
        _txtPrimaryPassword = CreatePasswordInputBox(24, y, clientWidth - 48);
        y += 42;

        if (_mode is PasswordDialogMode.SetupPassword or PasswordDialogMode.ChangePassword)
        {
            Controls.Add(CreateFieldLabel($"Confirm {passwordNoun}", 24, y));
            y += 22;
            _txtConfirmPassword = CreatePasswordInputBox(24, y, clientWidth - 48);
            y += 40;
        }

        // Optional Secondary Link (e.g. "Set a new password instead")
        if (!string.IsNullOrWhiteSpace(secondaryLinkText))
        {
            var lnk = new LinkLabel
            {
                Text = secondaryLinkText,
                Font = UiTheme.CreateFont(8.75f),
                LinkColor = UiTheme.AccentPrimaryHover,
                ActiveLinkColor = UiTheme.AccentSuccessHover,
                AutoSize = true,
                Location = new Point(24, y - 4)
            };
            lnk.LinkClicked += (_, _) =>
            {
                SecondaryLinkClicked = true;
                DialogResult = DialogResult.Retry;
                Close();
            };
            Controls.Add(lnk);
            y += 24;
        }

        _lblError = new Label
        {
            Text = string.Empty,
            Font = UiTheme.CreateFont(8.75f, FontStyle.Bold),
            ForeColor = UiTheme.AccentDangerHover,
            Location = new Point(24, y),
            Size = new Size(clientWidth - 48, 22),
            Visible = false
        };
        Controls.Add(_lblError);
        y += 30;

        var btnCancel = UiTheme.CreateStyledButton(
            "Cancel",
            UiTheme.BgSurface,
            UiTheme.BgSurfaceHover,
            UiTheme.TextSecondary,
            width: 112,
            height: 38,
            borderColor: UiTheme.BorderSubtle);
        btnCancel.Location = new Point(clientWidth - 24 - 152 - 10 - 112, y);
        btnCancel.DialogResult = DialogResult.Cancel;
        btnCancel.Click += (_, _) =>
        {
            DialogResult = DialogResult.Cancel;
            Close();
        };

        Color submitColor = _mode == PasswordDialogMode.UnlockOrVerify
            ? UiTheme.AccentSuccess
            : UiTheme.AccentPrimary;
        Color submitHover = _mode == PasswordDialogMode.UnlockOrVerify
            ? UiTheme.AccentSuccessHover
            : UiTheme.AccentPrimaryHover;

        var btnSubmit = UiTheme.CreateStyledButton(
            primaryButtonText,
            submitColor,
            submitHover,
            Color.FromArgb(10, 15, 24),
            width: 152,
            height: 38);
        btnSubmit.Location = new Point(clientWidth - 24 - 152, y);
        btnSubmit.Click += OnSubmitClicked;

        Controls.Add(btnCancel);
        Controls.Add(btnSubmit);

        AcceptButton = btnSubmit;
        CancelButton = btnCancel;
        ClientSize = new Size(clientWidth, y + 60);

        Shown += (_, _) =>
        {
            Activate();
            if (_txtCurrentPassword is not null)
            {
                _txtCurrentPassword.Focus();
            }
            else
            {
                _txtPrimaryPassword.Focus();
            }
        };
    }

    private static Label CreateFieldLabel(string text, int x, int y)
    {
        return new Label
        {
            Text = text,
            Font = UiTheme.CreateFont(9f, FontStyle.Bold),
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(x, y)
        };
    }

    private TextBox CreatePasswordInputBox(int x, int y, int width)
    {
        var borderHost = new Panel
        {
            Location = new Point(x, y),
            Size = new Size(width, 34),
            BackColor = UiTheme.BgInput,
            Padding = new Padding(10, 7, 10, 5)
        };

        var textBox = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(10.5f),
            UseSystemPasswordChar = true,
            Dock = DockStyle.Fill
        };

        bool focused = false;
        textBox.Enter += (_, _) => { focused = true; borderHost.Invalidate(); };
        textBox.Leave += (_, _) => { focused = false; borderHost.Invalidate(); };
        textBox.TextChanged += (_, _) =>
        {
            if (_lblError.Visible)
            {
                _lblError.Visible = false;
            }
        };

        borderHost.Paint += (_, e) =>
        {
            Color c = focused ? UiTheme.BorderFocus : UiTheme.BorderSubtle;
            using var pen = new Pen(c, focused ? 1.6f : 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, borderHost.Width - 1, borderHost.Height - 1);
        };

        borderHost.Controls.Add(textBox);
        Controls.Add(borderHost);
        return textBox;
    }

    private void TogglePasswordVisibility()
    {
        _passwordsVisible = !_passwordsVisible;
        bool mask = !_passwordsVisible;

        if (_txtCurrentPassword is not null)
        {
            _txtCurrentPassword.UseSystemPasswordChar = mask;
        }
        _txtPrimaryPassword.UseSystemPasswordChar = mask;
        if (_txtConfirmPassword is not null)
        {
            _txtConfirmPassword.UseSystemPasswordChar = mask;
        }

        _btnToggleVisibility.Text = _passwordsVisible ? "Hide" : "Show";
    }

    private void OnSubmitClicked(object? sender, EventArgs e)
    {
        if (_mode == PasswordDialogMode.ChangePassword && _txtCurrentPassword is not null)
        {
            string current = _txtCurrentPassword.Text;
            if (string.IsNullOrEmpty(current))
            {
                ShowInlineError("Please enter the current password.", _txtCurrentPassword);
                return;
            }

            if (_passwordVerifier is not null && !_passwordVerifier(current))
            {
                _failedAttempts++;
                ShowInlineError("Current password is incorrect.", _txtCurrentPassword, shake: true);
                return;
            }
        }

        string primary = _txtPrimaryPassword.Text;
        if (string.IsNullOrEmpty(primary))
        {
            ShowInlineError("Password cannot be empty.", _txtPrimaryPassword);
            return;
        }

        if (_mode is PasswordDialogMode.SetupPassword or PasswordDialogMode.ChangePassword)
        {
            if (primary.Length < 4)
            {
                ShowInlineError("Password must be at least 4 characters long.", _txtPrimaryPassword);
                return;
            }

            string confirm = _txtConfirmPassword?.Text ?? string.Empty;
            if (!string.Equals(primary, confirm, StringComparison.Ordinal))
            {
                ShowInlineError("Passwords do not match. Please re-enter.", _txtConfirmPassword ?? _txtPrimaryPassword, shake: true);
                return;
            }

            EnteredPassword = primary;
            DialogResult = DialogResult.OK;
            Close();
            return;
        }

        // UnlockOrVerify mode
        if (_passwordVerifier is not null && !_passwordVerifier(primary))
        {
            _failedAttempts++;
            if (_failedAttempts >= 5)
            {
                MessageBox.Show(
                    this,
                    "Too many incorrect password attempts. Access denied.",
                    "VaultLock Access Denied",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                DialogResult = DialogResult.Cancel;
                Close();
                return;
            }

            ShowInlineError($"Access denied — incorrect password ({5 - _failedAttempts} attempts left).", _txtPrimaryPassword, shake: true);
            _txtPrimaryPassword.SelectAll();
            return;
        }

        EnteredPassword = primary;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void ShowInlineError(string message, TextBox targetInput, bool shake = false)
    {
        _lblError.Text = message;
        _lblError.Visible = true;
        targetInput.Focus();

        if (shake)
        {
            Point original = Location;
            int[] offsets = { -8, 8, -6, 6, -3, 3, 0 };
            var shakeTimer = new System.Windows.Forms.Timer { Interval = 18 };
            int idx = 0;
            shakeTimer.Tick += (_, _) =>
            {
                if (idx >= offsets.Length || IsDisposed)
                {
                    Location = original;
                    shakeTimer.Stop();
                    shakeTimer.Dispose();
                    return;
                }
                Location = new Point(original.X + offsets[idx], original.Y);
                idx++;
            };
            shakeTimer.Start();
        }
    }
}
