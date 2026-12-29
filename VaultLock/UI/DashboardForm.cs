using System.Diagnostics;
using VaultLock.Core;

namespace VaultLock.UI;

/// <summary>
/// Master Password-protected Administration Dashboard for managing all VaultLock folders,
/// custom per-folder passwords, enable/disable lock states, access permissions, and Emergency Restore.
/// </summary>
public sealed class DashboardForm : Form
{
    private Label _lblContextStatus = null!;
    private Label _lblContextSubtext = null!;
    private Button _btnToggleContextMenu = null!;
    private Button _btnDesktopShortcut = null!;

    private Label _lblPasswordStatus = null!;
    private Label _lblPasswordSubtext = null!;
    private Button _btnManageMasterPassword = null!;

    private Label _lblTableHeader = null!;
    private DataGridView _gridFolders = null!;
    private Label _lblEmptyState = null!;

    private Button _btnViewContents = null!;
    private Button _btnToggleFolderLock = null!;
    private Button _btnFolderPermissions = null!;
    private Button _btnRemoveRecord = null!;

    private CheckBox _chkDefaultMasterOverride = null!;
    private CheckBox _chkDefaultStealth = null!;
    private CheckBox _chkOpenExplorerOnUnlock = null!;
    private CheckBox _chkShowToast = null!;

    private Label _lblFooterStatus = null!;
    private bool _suppressSettingsEvents;

    public DashboardForm()
    {
        UiTheme.ApplyDarkWindowChrome(this);

        Text = "VaultLock — Master Security Dashboard";
        MinimumSize = new Size(1020, 640);
        Size = new Size(1060, 690);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;
        AllowDrop = true;

        BuildLayout();

        DragEnter += OnFormDragEnter;
        DragDrop += OnFormDragDrop;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                RefreshDashboardState();
            }
            else if (e.KeyCode == Keys.Escape)
            {
                Close();
            }
        };

        Shown += (_, _) =>
        {
            RefreshDashboardState();
            OfferExplorerInstallIfNeeded();
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 5,
            Padding = new Padding(22, 16, 22, 12),
            BackColor = UiTheme.BgWindow
        };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 58f));   // 0: Header
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 130f));  // 1: Status Cards
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));   // 2: Managed Folders Table
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 72f));   // 3: Global Defaults
        root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28f));   // 4: Footer

        // --- Row 0: Header ---
        var headerPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.BgWindow };
        var lblTitle = new Label
        {
            Text = "VaultLock Master Dashboard",
            Font = UiTheme.CreateFont(16.5f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(0, 1)
        };
        var lblTagline = new Label
        {
            Text = "Manage per-folder custom passwords, Enable / Disable locks, view protected contents, and configure permissions",
            Font = UiTheme.CreateFont(9.15f),
            ForeColor = UiTheme.TextSecondary,
            AutoSize = true,
            Location = new Point(2, 32)
        };
        headerPanel.Controls.Add(lblTitle);
        headerPanel.Controls.Add(lblTagline);
        root.Controls.Add(headerPanel, 0, 0);

        // --- Row 1: Two Status Cards ---
        var cardsLayout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            Margin = new Padding(0, 0, 0, 10)
        };
        cardsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53f));
        cardsLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47f));
        cardsLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        // Left Card: Explorer Shell Integration
        var contextCard = CreateSurfaceCard(new Padding(0, 0, 8, 0));
        contextCard.Controls.Add(new Label
        {
            Text = "WINDOWS EXPLORER INTEGRATION",
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
            ForeColor = UiTheme.TextMuted,
            AutoSize = true,
            Location = new Point(16, 12)
        });
        _lblContextStatus = new Label
        {
            Text = "Checking...",
            Font = UiTheme.CreateFont(11.25f, FontStyle.Bold),
            ForeColor = UiTheme.AccentSuccessHover,
            AutoSize = true,
            Location = new Point(16, 31)
        };
        _lblContextSubtext = new Label
        {
            Text = string.Empty,
            Font = UiTheme.CreateFont(8.4f),
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(16, 55),
            Size = new Size(460, 18),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoEllipsis = true
        };
        _btnToggleContextMenu = UiTheme.CreateStyledButton(
            "Install & Enable Menu",
            UiTheme.AccentSuccess,
            UiTheme.AccentSuccessHover,
            Color.FromArgb(10, 15, 24),
            width: 196,
            height: 34);
        _btnToggleContextMenu.Location = new Point(16, 79);
        _btnToggleContextMenu.Click += OnToggleContextMenuClicked;

        _btnDesktopShortcut = UiTheme.CreateStyledButton(
            "+ Desktop Shortcut",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(42, 56, 78),
            UiTheme.TextPrimary,
            width: 152,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        _btnDesktopShortcut.Location = new Point(220, 79);
        _btnDesktopShortcut.Click += OnCreateDesktopShortcutClicked;

        contextCard.Controls.Add(_lblContextStatus);
        contextCard.Controls.Add(_lblContextSubtext);
        contextCard.Controls.Add(_btnToggleContextMenu);
        contextCard.Controls.Add(_btnDesktopShortcut);
        cardsLayout.Controls.Add(contextCard, 0, 0);

        // Right Card: Master Password Admin Control
        var passwordCard = CreateSurfaceCard(new Padding(8, 0, 0, 0));
        passwordCard.Controls.Add(new Label
        {
            Text = "MASTER ADMIN PASSWORD",
            Font = UiTheme.CreateFont(8f, FontStyle.Bold),
            ForeColor = UiTheme.TextMuted,
            AutoSize = true,
            Location = new Point(16, 12)
        });
        _lblPasswordStatus = new Label
        {
            Text = "Authenticated",
            Font = UiTheme.CreateFont(11.25f, FontStyle.Bold),
            ForeColor = UiTheme.AccentPrimaryHover,
            AutoSize = true,
            Location = new Point(16, 31)
        };
        _lblPasswordSubtext = new Label
        {
            Text = "Protects this dashboard and provides fail-safe folder password recovery.",
            Font = UiTheme.CreateFont(8.4f),
            ForeColor = UiTheme.TextSecondary,
            Location = new Point(16, 55),
            Size = new Size(410, 18),
            Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
            AutoEllipsis = true
        };
        _btnManageMasterPassword = UiTheme.CreateStyledButton(
            "Change Master Password",
            UiTheme.AccentPrimary,
            UiTheme.AccentPrimaryHover,
            Color.FromArgb(10, 15, 24),
            width: 196,
            height: 34);
        _btnManageMasterPassword.Location = new Point(16, 79);
        _btnManageMasterPassword.Click += OnChangeMasterPasswordClicked;

        var btnEmergency = UiTheme.CreateStyledButton(
            "Emergency Restore...",
            Color.FromArgb(127, 29, 29),
            Color.FromArgb(153, 27, 27),
            Color.FromArgb(254, 226, 226),
            width: 164,
            height: 34,
            borderColor: Color.FromArgb(185, 28, 28));
        btnEmergency.Location = new Point(220, 79);
        btnEmergency.Click += OnEmergencyRestoreClicked;

        passwordCard.Controls.Add(_lblPasswordStatus);
        passwordCard.Controls.Add(_lblPasswordSubtext);
        passwordCard.Controls.Add(_btnManageMasterPassword);
        passwordCard.Controls.Add(btnEmergency);
        cardsLayout.Controls.Add(passwordCard, 1, 0);

        root.Controls.Add(cardsLayout, 0, 1);

        // --- Row 2: Managed Folders Table + Action Bar ---
        var vaultsContainer = CreateSurfaceCard(new Padding(0, 2, 0, 10));
        var vaultsInner = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
            Padding = new Padding(14, 10, 14, 12),
            BackColor = UiTheme.BgSurface
        };
        vaultsInner.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        vaultsInner.RowStyles.Add(new RowStyle(SizeType.Absolute, 44f));
        vaultsInner.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));

        var toolbarPanel = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.BgSurface };
        _lblTableHeader = new Label
        {
            Text = "Managed Folders (0)",
            Font = UiTheme.CreateFont(11f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(2, 9)
        };

        var flowButtons = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            AutoSize = true,
            FlowDirection = FlowDirection.LeftToRight,
            WrapContents = false,
            Padding = new Padding(0, 2, 0, 0),
            BackColor = UiTheme.BgSurface
        };

        var btnAddFolder = UiTheme.CreateStyledButton(
            "+ Lock Folder...",
            UiTheme.AccentPrimary,
            UiTheme.AccentPrimaryHover,
            Color.FromArgb(10, 15, 24),
            width: 126,
            height: 34);
        btnAddFolder.Margin = new Padding(0, 0, 7, 0);
        btnAddFolder.Click += OnLockNewFolderClicked;

        _btnViewContents = UiTheme.CreateStyledButton(
            "Open in Explorer",
            UiTheme.AccentSuccess,
            UiTheme.AccentSuccessHover,
            Color.FromArgb(10, 15, 24),
            width: 136,
            height: 34);
        _btnViewContents.Margin = new Padding(0, 0, 7, 0);
        _btnViewContents.Click += OnViewContentsClicked;

        _btnToggleFolderLock = UiTheme.CreateStyledButton(
            "Disable Lock",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(42, 56, 78),
            UiTheme.TextPrimary,
            width: 120,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        _btnToggleFolderLock.Margin = new Padding(0, 0, 7, 0);
        _btnToggleFolderLock.Click += OnToggleSelectedFolderLockClicked;

        _btnFolderPermissions = UiTheme.CreateStyledButton(
            "Permissions & Pass...",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(42, 56, 78),
            UiTheme.AccentPrimaryHover,
            width: 162,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        _btnFolderPermissions.Margin = new Padding(0, 0, 7, 0);
        _btnFolderPermissions.Click += OnEditFolderPermissionsClicked;

        _btnRemoveRecord = UiTheme.CreateStyledButton(
            "Remove",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(127, 29, 29),
            UiTheme.TextSecondary,
            width: 82,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        _btnRemoveRecord.Margin = new Padding(0, 0, 7, 0);
        _btnRemoveRecord.Click += OnRemoveFolderRecordClicked;

        var btnRefresh = UiTheme.CreateStyledButton(
            "Refresh",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(42, 56, 78),
            UiTheme.TextSecondary,
            width: 78,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        btnRefresh.Margin = new Padding(0);
        btnRefresh.Click += (_, _) =>
        {
            RefreshDashboardState();
            SetStatusMessage("Refreshed folder states.", UiTheme.TextSecondary);
        };

        flowButtons.Controls.Add(btnAddFolder);
        flowButtons.Controls.Add(_btnViewContents);
        flowButtons.Controls.Add(_btnToggleFolderLock);
        flowButtons.Controls.Add(_btnFolderPermissions);
        flowButtons.Controls.Add(_btnRemoveRecord);
        flowButtons.Controls.Add(btnRefresh);

        toolbarPanel.Controls.Add(flowButtons);
        toolbarPanel.Controls.Add(_lblTableHeader);
        vaultsInner.Controls.Add(toolbarPanel, 0, 0);

        var gridHost = new Panel { Dock = DockStyle.Fill, BackColor = UiTheme.BgInput };
        _gridFolders = CreateDarkFoldersGrid();
        _gridFolders.SelectionChanged += (_, _) => UpdateSelectionButtons();
        _gridFolders.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0)
            {
                OnViewContentsClicked(this, EventArgs.Empty);
            }
        };

        _lblEmptyState = new Label
        {
            Text = "No folders added yet.\n\n" +
                   "• Right-click any folder in Windows Explorer → \"Lock Folder with VaultLock\" to set its custom password\n" +
                   "• Double-click any locked folder in Explorer to enter its password and view its contents\n" +
                   "• Or click \"+ Lock Folder...\" above (or drag & drop a folder into this window).",
            Font = UiTheme.CreateFont(9.5f),
            ForeColor = UiTheme.TextMuted,
            TextAlign = ContentAlignment.MiddleCenter,
            Dock = DockStyle.Fill,
            BackColor = UiTheme.BgInput,
            Visible = false,
            AllowDrop = true
        };
        _lblEmptyState.DragEnter += OnFormDragEnter;
        _lblEmptyState.DragDrop += OnFormDragDrop;

        gridHost.Controls.Add(_lblEmptyState);
        gridHost.Controls.Add(_gridFolders);
        vaultsInner.Controls.Add(gridHost, 0, 1);

        vaultsContainer.Controls.Add(vaultsInner);
        root.Controls.Add(vaultsContainer, 0, 2);

        // --- Row 3: Default Preferences Strip ---
        var prefsCard = CreateSurfaceCard(new Padding(0, 0, 0, 4));
        var prefsGrid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 2,
            Padding = new Padding(16, 7, 16, 7),
            BackColor = UiTheme.BgSurface
        };
        prefsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54f));
        prefsGrid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46f));
        prefsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        prefsGrid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        _chkDefaultMasterOverride = CreateSettingCheckBox(
            "Default Permission: Allow Master Password to also open newly locked folders in Explorer");
        _chkOpenExplorerOnUnlock = CreateSettingCheckBox(
            "Open folder in Windows Explorer when disabling lock permanently");
        _chkDefaultStealth = CreateSettingCheckBox(
            "Default Stealth Mode: Hide newly locked items completely from Windows Explorer");
        _chkShowToast = CreateSettingCheckBox(
            "Show quick desktop toast notification when locking / unlocking");

        prefsGrid.Controls.Add(_chkDefaultMasterOverride, 0, 0);
        prefsGrid.Controls.Add(_chkOpenExplorerOnUnlock, 1, 0);
        prefsGrid.Controls.Add(_chkDefaultStealth, 0, 1);
        prefsGrid.Controls.Add(_chkShowToast, 1, 1);
        prefsCard.Controls.Add(prefsGrid);
        root.Controls.Add(prefsCard, 0, 3);

        // --- Row 4: Footer ---
        _lblFooterStatus = new Label
        {
            Text = $"Registry: {StateManager.RegistryFilePath}",
            Font = UiTheme.CreateFont(8.5f),
            ForeColor = UiTheme.TextMuted,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft,
            AutoEllipsis = true
        };
        root.Controls.Add(_lblFooterStatus, 0, 4);

        Controls.Add(root);
    }

    private static Panel CreateSurfaceCard(Padding margin)
    {
        var panel = new Panel
        {
            Dock = DockStyle.Fill,
            BackColor = UiTheme.BgSurface,
            Margin = margin
        };
        UiTheme.EnableDoubleBuffering(panel);
        panel.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, panel.Width - 1, panel.Height - 1);
        };
        panel.Resize += (_, _) => panel.Invalidate();
        return panel;
    }

    private CheckBox CreateSettingCheckBox(string text)
    {
        var cb = new CheckBox
        {
            Text = text,
            Font = UiTheme.CreateFont(8.8f),
            ForeColor = UiTheme.TextSecondary,
            BackColor = UiTheme.BgSurface,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Cursor = Cursors.Hand
        };
        cb.CheckedChanged += OnSettingCheckboxChanged;
        return cb;
    }

    private static DataGridView CreateDarkFoldersGrid()
    {
        var grid = new DataGridView
        {
            Dock = DockStyle.Fill,
            BackgroundColor = UiTheme.BgInput,
            BorderStyle = BorderStyle.None,
            CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
            GridColor = Color.FromArgb(28, 38, 56),
            EnableHeadersVisualStyles = false,
            RowHeadersVisible = false,
            AllowUserToAddRows = false,
            AllowUserToDeleteRows = false,
            AllowUserToResizeRows = false,
            ReadOnly = true,
            SelectionMode = DataGridViewSelectionMode.FullRowSelect,
            MultiSelect = false,
            AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
            AllowDrop = true
        };

        UiTheme.EnableDoubleBuffering(grid);

        grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = Color.FromArgb(18, 25, 38),
            ForeColor = UiTheme.TextMuted,
            SelectionBackColor = Color.FromArgb(18, 25, 38),
            SelectionForeColor = UiTheme.TextMuted,
            Font = UiTheme.CreateFont(8.5f, FontStyle.Bold),
            Padding = new Padding(10, 6, 10, 6)
        };
        grid.ColumnHeadersHeight = 36;
        grid.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;

        grid.DefaultCellStyle = new DataGridViewCellStyle
        {
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            SelectionBackColor = Color.FromArgb(24, 58, 92),
            SelectionForeColor = Color.White,
            Font = UiTheme.CreateFont(9.15f),
            Padding = new Padding(10, 4, 10, 4)
        };
        grid.RowTemplate.Height = 38;

        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColName", HeaderText = "FOLDER", FillWeight = 18f });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColPath", HeaderText = "LOCATION", FillWeight = 34f });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColStatus", HeaderText = "LOCK STATE", FillWeight = 16f });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColPerms", HeaderText = "PERMISSIONS", FillWeight = 20f });
        grid.Columns.Add(new DataGridViewTextBoxColumn { Name = "ColUpdated", HeaderText = "LAST LOCKED", FillWeight = 12f });

        return grid;
    }

    private void OfferExplorerInstallIfNeeded()
    {
        if (!ContextMenuManager.IsRegistered())
        {
            DialogResult res = MessageBox.Show(
                this,
                "Enable Windows Explorer integration now?\n\n" +
                "• Right-click any folder → \"Lock Folder with VaultLock\" (set custom folder password)\n" +
                "• Double-click any locked folder → Enter password to view its contents\n\n" +
                "(Zero Administrator / UAC prompts required.)",
                "Enable Explorer Right-Click & Double-Click Integration",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information);

            if (res == DialogResult.Yes)
            {
                try
                {
                    string installedPath = ContextMenuManager.InstallAndRegister(
                        createStartMenuShortcut: true,
                        createDesktopShortcut: false);
                    RefreshDashboardState();
                    SetStatusMessage($"Explorer integration active ({installedPath}).", UiTheme.AccentSuccessHover);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, $"Registration failed:\n{ex.Message}", "VaultLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }
    }

    public void RefreshDashboardState()
    {
        // 1. Context Menu Card
        bool isRegistered = ContextMenuManager.IsRegistered(out string? regExe);
        if (isRegistered)
        {
            _lblContextStatus.Text = "Active (Right-Click Lock + Double-Click Open)";
            _lblContextStatus.ForeColor = UiTheme.AccentSuccessHover;
            _lblContextSubtext.Text = $"Handler: {regExe}";
            _btnToggleContextMenu.Text = "Disable Integration";
            _btnToggleContextMenu.BackColor = UiTheme.BgSurfaceHover;
            _btnToggleContextMenu.ForeColor = UiTheme.TextPrimary;
            _btnToggleContextMenu.FlatAppearance.MouseOverBackColor = Color.FromArgb(45, 58, 82);
        }
        else
        {
            _lblContextStatus.Text = "Explorer Integration Disabled";
            _lblContextStatus.ForeColor = UiTheme.AccentWarning;
            _lblContextSubtext.Text = "Click below to register folder right-click & double-click password prompt.";
            _btnToggleContextMenu.Text = "Install & Enable Menu";
            _btnToggleContextMenu.BackColor = UiTheme.AccentSuccess;
            _btnToggleContextMenu.ForeColor = Color.FromArgb(10, 15, 24);
            _btnToggleContextMenu.FlatAppearance.MouseOverBackColor = UiTheme.AccentSuccessHover;
        }

        // 2. Master Password Card
        VaultRegistry reg = StateManager.Load();
        _lblPasswordStatus.Text = "Master Password Active (Unlocked Session)";
        _lblPasswordStatus.ForeColor = UiTheme.AccentPrimaryHover;
        _lblPasswordSubtext.Text = reg.MasterPasswordUpdatedUtc.HasValue
            ? $"Updated {reg.MasterPasswordUpdatedUtc.Value.ToLocalTime():g}  •  PBKDF2-SHA256 (100k iter)"
            : "PBKDF2-SHA256 (100,000 iterations + 128-bit random salt)";

        // 3. Settings
        _suppressSettingsEvents = true;
        try
        {
            _chkDefaultMasterOverride.Checked = reg.Settings.DefaultAllowMasterPasswordOverride;
            _chkDefaultStealth.Checked = reg.Settings.DefaultStealthHideStub;
            _chkOpenExplorerOnUnlock.Checked = reg.Settings.OpenExplorerAfterDisableLock;
            _chkShowToast.Checked = reg.Settings.ShowLockToast;
        }
        finally
        {
            _suppressSettingsEvents = false;
        }

        // 4. Managed Folders Table
        IReadOnlyList<LockedFolderRecord> folders = StateManager.GetAllManagedFolders();
        int lockedCount = folders.Count(f => f.IsLockEnabled);
        _lblTableHeader.Text = $"Managed Folders ({folders.Count} total • {lockedCount} locked)";

        _gridFolders.Rows.Clear();
        foreach (LockedFolderRecord folder in folders)
        {
            string targetCheck = folder.IsLockEnabled && !string.IsNullOrWhiteSpace(folder.BackingVaultPath)
                ? folder.BackingVaultPath
                : folder.Path;
            bool exists = AclLockEngine.DirectoryExistsSafe(targetCheck);

            string statusText;
            Color statusColor;

            if (!exists)
            {
                statusText = "⚠ Path Missing";
                statusColor = UiTheme.AccentWarning;
            }
            else if (folder.IsLockEnabled)
            {
                statusText = "🔒 Lock Enabled";
                statusColor = UiTheme.AccentSuccessHover;
            }
            else
            {
                statusText = "🔓 Lock Disabled";
                statusColor = UiTheme.AccentPrimaryHover;
            }

            var permParts = new List<string>
            {
                folder.Permissions.ReadOnlyView ? "Read-Only" : "Read/Write"
            };
            if (folder.Permissions.AllowMasterPasswordOverride)
            {
                permParts.Add("Master OK");
            }
            else
            {
                permParts.Add("Folder Pass Only");
            }
            if (folder.Permissions.StealthHideStub)
            {
                permParts.Add("Stealth");
            }

            int rowIdx = _gridFolders.Rows.Add(
                folder.FolderName,
                folder.Path,
                statusText,
                string.Join(" • ", permParts),
                folder.LockedAtUtc.ToLocalTime().ToString("MM-dd HH:mm"));

            DataGridViewRow row = _gridFolders.Rows[rowIdx];
            row.Tag = folder;
            row.Cells["ColStatus"].Style.ForeColor = statusColor;
            row.Cells["ColStatus"].Style.SelectionForeColor = statusColor;
        }

        bool isEmpty = folders.Count == 0;
        _lblEmptyState.Visible = isEmpty;
        _gridFolders.Visible = !isEmpty;
        UpdateSelectionButtons();
    }

    private void UpdateSelectionButtons()
    {
        LockedFolderRecord? selected = GetSelectedRecord();
        bool hasSelection = selected is not null;

        _btnViewContents.Enabled = hasSelection;
        _btnToggleFolderLock.Enabled = hasSelection;
        _btnFolderPermissions.Enabled = hasSelection;
        _btnRemoveRecord.Enabled = hasSelection;

        if (selected is not null)
        {
            _btnToggleFolderLock.Text = selected.IsLockEnabled ? "Disable Lock" : "Enable Lock";
        }
    }

    private LockedFolderRecord? GetSelectedRecord()
    {
        if (_gridFolders.SelectedRows.Count == 0)
        {
            return null;
        }

        return _gridFolders.SelectedRows[0].Tag as LockedFolderRecord;
    }

    private void OnSettingCheckboxChanged(object? sender, EventArgs e)
    {
        if (_suppressSettingsEvents)
        {
            return;
        }

        StateManager.UpdateSettings(s =>
        {
            s.DefaultAllowMasterPasswordOverride = _chkDefaultMasterOverride.Checked;
            s.DefaultStealthHideStub = _chkDefaultStealth.Checked;
            s.OpenExplorerAfterDisableLock = _chkOpenExplorerOnUnlock.Checked;
            s.ShowLockToast = _chkShowToast.Checked;
        });

        SetStatusMessage("Saved default folder settings.", UiTheme.AccentPrimaryHover);
    }

    private void OnToggleContextMenuClicked(object? sender, EventArgs e)
    {
        try
        {
            if (ContextMenuManager.IsRegistered())
            {
                DialogResult confirm = MessageBox.Show(
                    this,
                    "Disable Windows Explorer right-click and double-click integration?\n" +
                    "(You can still manage and view all locked folders from this Dashboard.)",
                    "Disable Explorer Integration",
                    MessageBoxButtons.YesNo,
                    MessageBoxIcon.Question);

                if (confirm != DialogResult.Yes)
                {
                    return;
                }

                ContextMenuManager.Unregister(removeShortcuts: false);
                RefreshDashboardState();
                SetStatusMessage("Explorer integration disabled.", UiTheme.AccentWarning);
            }
            else
            {
                string installedExe = ContextMenuManager.InstallAndRegister(
                    createStartMenuShortcut: true,
                    createDesktopShortcut: false);
                RefreshDashboardState();
                SetStatusMessage($"Explorer integration active ({installedExe}).", UiTheme.AccentSuccessHover);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Operation failed:\n{ex.Message}", "VaultLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnCreateDesktopShortcutClicked(object? sender, EventArgs e)
    {
        if (ContextMenuManager.TryCreateDesktopShortcut())
        {
            SetStatusMessage("Desktop shortcut created.", UiTheme.AccentSuccessHover);
        }
    }

    private void OnChangeMasterPasswordClicked(object? sender, EventArgs e)
    {
        using var dlg = new PasswordDialog(
            PasswordDialogMode.ChangePassword,
            "Change Master Password",
            "Enter your current Master Password and choose a new Master Password for Dashboard administration.",
            primaryButtonText: "Update Master Pass",
            passwordVerifier: StateManager.VerifyMasterPassword,
            passwordNoun: "Master Password");

        if (dlg.ShowDialog(this) == DialogResult.OK)
        {
            StateManager.SetMasterPassword(dlg.EnteredPassword);
            RefreshDashboardState();
            SetStatusMessage("Master Password updated.", UiTheme.AccentSuccessHover);
        }
    }

    private void OnLockNewFolderClicked(object? sender, EventArgs e)
    {
        using var picker = new FolderBrowserDialog
        {
            Description = "Select a folder to lock with a custom password",
            UseDescriptionForTitle = true
        };

        if (picker.ShowDialog(this) == DialogResult.OK && !string.IsNullOrWhiteSpace(picker.SelectedPath))
        {
            LockFolderFromDashboard(picker.SelectedPath);
        }
    }

    private void OnFormDragEnter(object? sender, DragEventArgs e)
    {
        e.Effect = e.Data?.GetDataPresent(DataFormats.FileDrop) == true
            ? DragDropEffects.Link
            : DragDropEffects.None;
    }

    private void OnFormDragDrop(object? sender, DragEventArgs e)
    {
        if (e.Data?.GetData(DataFormats.FileDrop) is not string[] droppedPaths)
        {
            return;
        }

        foreach (string p in droppedPaths)
        {
            if (Directory.Exists(p))
            {
                LockFolderFromDashboard(p);
            }
        }
    }

    private void LockFolderFromDashboard(string rawPath)
    {
        if (!AclLockEngine.ValidateTargetDirectory(rawPath, false, out string normalizedPath, out string error))
        {
            MessageBox.Show(this, error, "Cannot Lock Folder", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        LockedFolderRecord? existing = StateManager.FindRecord(normalizedPath);
        if (existing is not null && existing.IsLockEnabled)
        {
            SetStatusMessage($"\"{existing.FolderName}\" is already locked.", UiTheme.AccentWarning);
            return;
        }

        using var passDlg = new PasswordDialog(
            PasswordDialogMode.SetupPassword,
            $"Set Password for \"{Path.GetFileName(normalizedPath)}\"",
            "Choose a custom password specifically for locking, unlocking, and viewing this folder.",
            targetFolderPath: normalizedPath,
            primaryButtonText: "Enable Lock",
            passwordNoun: "Folder Password");

        if (passDlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var sw = Stopwatch.StartNew();
            AclLockEngine.EnableFolderLock(normalizedPath, passDlg.EnteredPassword);
            sw.Stop();
            RefreshDashboardState();
            SetStatusMessage($"Locked \"{Path.GetFileName(normalizedPath)}\" with custom password ({Math.Max(1, sw.ElapsedMilliseconds)} ms).", UiTheme.AccentSuccessHover);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to lock folder:\n{ex.Message}", "VaultLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnViewContentsClicked(object? sender, EventArgs e)
    {
        LockedFolderRecord? selected = GetSelectedRecord();
        if (selected is null)
        {
            return;
        }

        try
        {
            if (selected.IsLockEnabled)
            {
                string exePath = ContextMenuManager.GetCurrentExecutablePath();
                Process.Start(new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = $"--explorer-session \"{selected.VaultId}\"",
                    UseShellExecute = false
                });

                SetStatusMessage(
                    $"Opened \"{selected.FolderName}\" in Windows Explorer (will re-lock automatically when closed).",
                    UiTheme.AccentSuccessHover);

                var refreshDelay = new System.Windows.Forms.Timer { Interval = 900 };
                refreshDelay.Tick += (_, _) =>
                {
                    refreshDelay.Stop();
                    refreshDelay.Dispose();
                    if (!IsDisposed)
                    {
                        RefreshDashboardState();
                    }
                };
                refreshDelay.Start();
            }
            else
            {
                AclLockEngine.NavigateOrOpenInExplorer(selected.Path);
                SetStatusMessage($"Opened \"{selected.FolderName}\" in Windows Explorer.", UiTheme.AccentPrimaryHover);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Unable to open folder in Explorer:\n{ex.Message}", "VaultLock", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnToggleSelectedFolderLockClicked(object? sender, EventArgs e)
    {
        LockedFolderRecord? selected = GetSelectedRecord();
        if (selected is null)
        {
            return;
        }

        try
        {
            if (selected.IsLockEnabled)
            {
                string restored = AclLockEngine.DisableFolderLock(selected, keepRecordInDashboard: true);
                RefreshDashboardState();
                SetStatusMessage($"Disabled lock on \"{selected.FolderName}\" ({restored}).", UiTheme.AccentPrimaryHover);
            }
            else
            {
                AclLockEngine.EnableFolderLock(selected.Path, newPlaintextPassword: null, selected.Permissions);
                RefreshDashboardState();
                SetStatusMessage($"Re-enabled lock on \"{selected.FolderName}\".", UiTheme.AccentSuccessHover);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Toggle lock failed:\n{ex.Message}", "VaultLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnEditFolderPermissionsClicked(object? sender, EventArgs e)
    {
        LockedFolderRecord? selected = GetSelectedRecord();
        if (selected is null)
        {
            return;
        }

        using var permDlg = new FolderPermissionsDialog(selected);
        if (permDlg.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        StateManager.UpdateFolderPermissions(selected.VaultId, permDlg.UpdatedPermissions);
        selected.Permissions = permDlg.UpdatedPermissions;
        AclLockEngine.SyncStubVisibility(selected);

        if (!string.IsNullOrEmpty(permDlg.NewCustomPassword))
        {
            StateManager.UpdateFolderPassword(selected.VaultId, permDlg.NewCustomPassword);
        }

        RefreshDashboardState();
        SetStatusMessage(
            !string.IsNullOrEmpty(permDlg.NewCustomPassword)
                ? $"Updated permissions & custom password for \"{selected.FolderName}\"."
                : $"Updated permissions for \"{selected.FolderName}\".",
            UiTheme.AccentSuccessHover);
    }

    private void OnRemoveFolderRecordClicked(object? sender, EventArgs e)
    {
        LockedFolderRecord? selected = GetSelectedRecord();
        if (selected is null)
        {
            return;
        }

        string msg = selected.IsLockEnabled
            ? $"Unlock \"{selected.FolderName}\" and remove it from VaultLock management?"
            : $"Remove \"{selected.FolderName}\" and its saved password from VaultLock?";

        if (MessageBox.Show(this, msg, "Remove Folder from VaultLock", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            return;
        }

        try
        {
            if (selected.IsLockEnabled)
            {
                AclLockEngine.DisableFolderLock(selected, keepRecordInDashboard: false);
            }
            else
            {
                StateManager.RemoveFolderRecord(selected.VaultId);
            }

            RefreshDashboardState();
            SetStatusMessage($"Removed \"{selected.FolderName}\" from VaultLock.", UiTheme.TextSecondary);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to unlock/remove folder:\n{ex.Message}", "VaultLock Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnEmergencyRestoreClicked(object? sender, EventArgs e)
    {
        using var recoveryDialog = new EmergencyRestoreDialog();
        if (recoveryDialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        if (recoveryDialog.RestoreAllTracked)
        {
            IReadOnlyList<LockedFolderRecord> all = StateManager.GetAllManagedFolders();
            int restored = 0;
            var failures = new List<string>();

            foreach (LockedFolderRecord record in all)
            {
                try
                {
                    if (record.IsLockEnabled)
                    {
                        AclLockEngine.DisableFolderLock(record, keepRecordInDashboard: false);
                        restored++;
                    }
                    else
                    {
                        StateManager.RemoveFolderRecord(record.VaultId);
                    }
                }
                catch (Exception ex)
                {
                    failures.Add($"{record.FolderName}: {ex.Message}");
                }
            }

            RefreshDashboardState();
            string summary = $"Emergency Restore unlocked {restored} folder(s).";
            if (failures.Count > 0)
            {
                summary += "\n\nErrors:\n" + string.Join("\n", failures);
            }

            MessageBox.Show(this, summary, "Emergency Restore", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        else if (!string.IsNullOrWhiteSpace(recoveryDialog.CustomTargetPath))
        {
            string target = StateManager.NormalizePath(recoveryDialog.CustomTargetPath);
            try
            {
                LockedFolderRecord? tracked = StateManager.FindRecord(target);
                if (tracked is not null && tracked.IsLockEnabled)
                {
                    string restored = AclLockEngine.DisableFolderLock(tracked, keepRecordInDashboard: false);
                    RefreshDashboardState();
                    TryOpenInExplorer(restored);
                    SetStatusMessage($"Force-restored \"{restored}\".", UiTheme.AccentSuccessHover);
                    return;
                }

                if (!AclLockEngine.DirectoryExistsSafe(target))
                {
                    MessageBox.Show(this, $"No directory found at:\n{target}", "Emergency Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                AclLockEngine.UnlockDirectory(target);
                RefreshDashboardState();
                TryOpenInExplorer(target);
                SetStatusMessage($"Removed explicit Deny ACLs on \"{target}\".", UiTheme.AccentSuccessHover);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, $"Emergency restore failed:\n{ex.Message}", "Emergency Restore Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }

    private void SetStatusMessage(string text, Color color)
    {
        _lblFooterStatus.Text = text;
        _lblFooterStatus.ForeColor = color;
    }

    public static void TryOpenInExplorer(string folderPath)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"\"{folderPath}\"",
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore
        }
    }
}

internal sealed class EmergencyRestoreDialog : Form
{
    public bool RestoreAllTracked { get; private set; }
    public string CustomTargetPath { get; private set; } = string.Empty;

    private readonly RadioButton _rbUnlockAll;
    private readonly RadioButton _rbCustomPath;
    private readonly TextBox _txtCustomPath;

    public EmergencyRestoreDialog()
    {
        UiTheme.ApplyDarkWindowChrome(this);

        Text = "Force Unlock / Emergency Restore";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        ClientSize = new Size(510, 295);

        Controls.Add(new Label
        {
            Text = "Fail-Safe Emergency Restore",
            Font = UiTheme.CreateFont(13.5f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(24, 20)
        });

        Controls.Add(new Label
        {
            Text = "Force-unlock all folders tracked in registry.json, or browse/paste any hidden .vlk_* or locked directory path to strip NTFS Deny ACLs and restore normal attributes.",
            Font = UiTheme.CreateFont(9f),
            ForeColor = UiTheme.TextSecondary,
            MaximumSize = new Size(462, 0),
            AutoSize = true,
            Location = new Point(24, 50)
        });

        _rbUnlockAll = new RadioButton
        {
            Text = "Force Unlock ALL folders listed in registry.json",
            Font = UiTheme.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Checked = true,
            Location = new Point(26, 104),
            Cursor = Cursors.Hand
        };

        _rbCustomPath = new RadioButton
        {
            Text = "Force Unlock a specific folder path:",
            Font = UiTheme.CreateFont(9.5f, FontStyle.Bold),
            ForeColor = UiTheme.TextPrimary,
            AutoSize = true,
            Location = new Point(26, 138),
            Cursor = Cursors.Hand
        };

        var pathBoxHost = new Panel
        {
            Location = new Point(46, 168),
            Size = new Size(344, 34),
            BackColor = UiTheme.BgInput,
            Padding = new Padding(8, 7, 8, 5)
        };
        pathBoxHost.Paint += (_, e) =>
        {
            using var pen = new Pen(UiTheme.BorderSubtle, 1f);
            e.Graphics.DrawRectangle(pen, 0, 0, pathBoxHost.Width - 1, pathBoxHost.Height - 1);
        };

        _txtCustomPath = new TextBox
        {
            BorderStyle = BorderStyle.None,
            BackColor = UiTheme.BgInput,
            ForeColor = UiTheme.TextPrimary,
            Font = UiTheme.CreateFont(9.5f),
            Dock = DockStyle.Fill,
            PlaceholderText = @"C:\Path\To\LockedOrBackingFolder"
        };
        _txtCustomPath.TextChanged += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_txtCustomPath.Text))
            {
                _rbCustomPath.Checked = true;
            }
        };
        pathBoxHost.Controls.Add(_txtCustomPath);

        var btnBrowse = UiTheme.CreateStyledButton(
            "Browse...",
            UiTheme.BgSurfaceHover,
            Color.FromArgb(42, 56, 78),
            UiTheme.TextPrimary,
            width: 88,
            height: 34,
            borderColor: UiTheme.BorderSubtle);
        btnBrowse.Location = new Point(398, 168);
        btnBrowse.Click += (_, _) =>
        {
            using var fbd = new FolderBrowserDialog { Description = "Select folder to force-unlock", UseDescriptionForTitle = true };
            if (fbd.ShowDialog(this) == DialogResult.OK)
            {
                _txtCustomPath.Text = fbd.SelectedPath;
                _rbCustomPath.Checked = true;
            }
        };

        var btnCancel = UiTheme.CreateStyledButton(
            "Cancel",
            UiTheme.BgSurface,
            UiTheme.BgSurfaceHover,
            UiTheme.TextSecondary,
            width: 110,
            height: 38,
            borderColor: UiTheme.BorderSubtle);
        btnCancel.Location = new Point(226, 232);
        btnCancel.DialogResult = DialogResult.Cancel;

        var btnRestore = UiTheme.CreateStyledButton(
            "Force Restore",
            UiTheme.AccentDanger,
            UiTheme.AccentDangerHover,
            Color.White,
            width: 140,
            height: 38);
        btnRestore.Location = new Point(346, 232);
        btnRestore.Click += (_, _) =>
        {
            if (_rbCustomPath.Checked && string.IsNullOrWhiteSpace(_txtCustomPath.Text))
            {
                MessageBox.Show(this, "Please enter or browse to a folder path.", "Emergency Restore", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            RestoreAllTracked = _rbUnlockAll.Checked;
            CustomTargetPath = _txtCustomPath.Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        };

        Controls.Add(_rbUnlockAll);
        Controls.Add(_rbCustomPath);
        Controls.Add(pathBoxHost);
        Controls.Add(btnBrowse);
        Controls.Add(btnCancel);
        Controls.Add(btnRestore);

        AcceptButton = btnRestore;
        CancelButton = btnCancel;
    }
}
