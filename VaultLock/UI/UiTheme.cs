using System.Drawing.Drawing2D;
using System.Reflection;
using System.Runtime.InteropServices;

namespace VaultLock.UI;

/// <summary>
/// Centralized Fluent Dark Slate styling, Windows 11 DWM dark titlebar integration,
/// custom flat controls, and non-blocking toast notifications.
/// </summary>
internal static class UiTheme
{
    public static readonly Color BgWindow = Color.FromArgb(13, 17, 26);
    public static readonly Color BgSurface = Color.FromArgb(21, 28, 42);
    public static readonly Color BgSurfaceHover = Color.FromArgb(30, 41, 59);
    public static readonly Color BgInput = Color.FromArgb(15, 21, 33);
    public static readonly Color BorderSubtle = Color.FromArgb(42, 54, 76);
    public static readonly Color BorderFocus = Color.FromArgb(56, 189, 248);

    public static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    public static readonly Color TextSecondary = Color.FromArgb(148, 163, 184);
    public static readonly Color TextMuted = Color.FromArgb(100, 116, 139);

    public static readonly Color AccentPrimary = Color.FromArgb(14, 165, 233);
    public static readonly Color AccentPrimaryHover = Color.FromArgb(56, 189, 248);
    public static readonly Color AccentSuccess = Color.FromArgb(16, 185, 129);
    public static readonly Color AccentSuccessHover = Color.FromArgb(52, 211, 153);
    public static readonly Color AccentWarning = Color.FromArgb(245, 158, 11);
    public static readonly Color AccentDanger = Color.FromArgb(239, 68, 68);
    public static readonly Color AccentDangerHover = Color.FromArgb(248, 113, 113);

    public static Font CreateFont(float sizePt, FontStyle style = FontStyle.Regular)
        => new("Segoe UI", sizePt, style, GraphicsUnit.Point);

    public static Icon? TryLoadAppIcon()
    {
        try
        {
            string? exePath = Environment.ProcessPath;
            if (!string.IsNullOrWhiteSpace(exePath) && File.Exists(exePath))
            {
                return Icon.ExtractAssociatedIcon(exePath);
            }
        }
        catch
        {
            // Ignore icon extraction errors
        }

        return null;
    }

    public static void ApplyDarkWindowChrome(Form form)
    {
        form.BackColor = BgWindow;
        form.ForeColor = TextPrimary;
        form.Font = CreateFont(9.5f);

        Icon? appIcon = TryLoadAppIcon();
        if (appIcon is not null)
        {
            form.Icon = appIcon;
        }

        form.HandleCreated += (_, _) =>
        {
            try
            {
                // DWMWA_USE_IMMERSIVE_DARK_MODE = 20 (Windows 10 20H1+ & Windows 11)
                int useDark = 1;
                DwmSetWindowAttribute(form.Handle, 20, ref useDark, sizeof(int));

                // DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2 (Windows 11)
                int cornerPref = 2;
                DwmSetWindowAttribute(form.Handle, 33, ref cornerPref, sizeof(int));
            }
            catch
            {
                // Gracefully ignore on older Windows builds
            }
        };
    }

    public static Button CreateStyledButton(
        string text,
        Color backColor,
        Color hoverColor,
        Color foreColor,
        int width = 140,
        int height = 38,
        Color? borderColor = null)
    {
        var btn = new Button
        {
            Text = text,
            Size = new Size(width, height),
            FlatStyle = FlatStyle.Flat,
            BackColor = backColor,
            ForeColor = foreColor,
            Font = CreateFont(9.5f, FontStyle.Bold),
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false
        };

        btn.FlatAppearance.BorderSize = borderColor.HasValue ? 1 : 0;
        if (borderColor.HasValue)
        {
            btn.FlatAppearance.BorderColor = borderColor.Value;
        }

        btn.FlatAppearance.MouseOverBackColor = hoverColor;
        btn.FlatAppearance.MouseDownBackColor = ControlPaint.Dark(hoverColor, 0.08f);
        return btn;
    }

    public static void EnableDoubleBuffering(Control control)
    {
        typeof(Control)
            .GetProperty("DoubleBuffered", BindingFlags.Instance | BindingFlags.NonPublic)
            ?.SetValue(control, true, null);
    }

    public static GraphicsPath CreateRoundedRectPath(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        if (radius <= 0)
        {
            path.AddRectangle(rect);
            return path;
        }

        int d = radius * 2;
        path.AddArc(rect.X, rect.Y, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Y, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.X, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }

    /// <summary>
    /// Displays a sleek auto-closing dark-mode toast notification in the bottom-right corner of the screen
    /// alongside a transient system tray balloon tip if desired.
    /// </summary>
    public static void ShowAutoClosingToast(string title, string subtitle, bool isSuccess = true, int durationMs = 1750)
    {
        using var toast = new ToastPopupForm(title, subtitle, isSuccess, durationMs);
        Application.Run(toast);
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);
}

internal sealed class ToastPopupForm : Form
{
    private readonly string _title;
    private readonly string _subtitle;
    private readonly Color _accentColor;
    private readonly System.Windows.Forms.Timer _lifeTimer;
    private readonly System.Windows.Forms.Timer _fadeTimer;
    private bool _fadingOut;

    public ToastPopupForm(string title, string subtitle, bool isSuccess, int durationMs)
    {
        _title = title;
        _subtitle = subtitle;
        _accentColor = isSuccess ? UiTheme.AccentSuccess : UiTheme.AccentPrimary;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = UiTheme.BgSurface;
        ForeColor = UiTheme.TextPrimary;
        Size = new Size(360, 82);
        Opacity = 0.0;
        DoubleBuffered = true;

        Rectangle workArea = Screen.PrimaryScreen?.WorkingArea ?? new Rectangle(0, 0, 1280, 720);
        Location = new Point(workArea.Right - Width - 20, workArea.Bottom - Height - 20);

        Click += (_, _) => Close();

        _fadeTimer = new System.Windows.Forms.Timer { Interval = 16 };
        _fadeTimer.Tick += OnFadeTick;

        _lifeTimer = new System.Windows.Forms.Timer { Interval = Math.Max(600, durationMs) };
        _lifeTimer.Tick += (_, _) =>
        {
            _lifeTimer.Stop();
            _fadingOut = true;
            _fadeTimer.Start();
        };

        Shown += (_, _) => _fadeTimer.Start();
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            const int WS_EX_TOOLWINDOW = 0x00000080;
            const int WS_EX_TOPMOST = 0x00000008;
            cp.ExStyle |= WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
            return cp;
        }
    }

    private void OnFadeTick(object? sender, EventArgs e)
    {
        if (!_fadingOut)
        {
            Opacity = Math.Min(0.97, Opacity + 0.16);
            if (Opacity >= 0.96)
            {
                _fadeTimer.Stop();
                _lifeTimer.Start();
            }
        }
        else
        {
            Opacity = Math.Max(0.0, Opacity - 0.14);
            if (Opacity <= 0.02)
            {
                _fadeTimer.Stop();
                Close();
            }
        }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var fullRect = new Rectangle(0, 0, Width - 1, Height - 1);
        using var borderPen = new Pen(UiTheme.BorderSubtle, 1.5f);
        g.DrawRectangle(borderPen, fullRect);

        using var accentBrush = new SolidBrush(_accentColor);
        g.FillRectangle(accentBrush, new Rectangle(0, 0, 5, Height));

        // Badge circle with padlock glyph
        var badgeRect = new Rectangle(18, 21, 38, 38);
        using var badgeBg = new SolidBrush(Color.FromArgb(35, _accentColor));
        g.FillEllipse(badgeBg, badgeRect);

        using var shacklePen = new Pen(_accentColor, 2.2f);
        g.DrawArc(shacklePen, 31, 29, 12, 10, 180, 180);
        g.FillRectangle(accentBrush, 29, 36, 16, 12);

        using Font titleFont = UiTheme.CreateFont(10.5f, FontStyle.Bold);
        using Font subFont = UiTheme.CreateFont(8.75f, FontStyle.Regular);
        using var titleBrush = new SolidBrush(UiTheme.TextPrimary);
        using var subBrush = new SolidBrush(UiTheme.TextSecondary);

        g.DrawString(_title, titleFont, titleBrush, new PointF(68, 18));

        var subRect = new RectangleF(68, 42, Width - 82, 24);
        var sf = new StringFormat
        {
            Trimming = StringTrimming.EllipsisPath,
            FormatFlags = StringFormatFlags.NoWrap
        };
        g.DrawString(_subtitle, subFont, subBrush, subRect, sf);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _lifeTimer.Dispose();
            _fadeTimer.Dispose();
        }
        base.Dispose(disposing);
    }
}
