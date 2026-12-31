using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>Shows the connection, the permissions and the recent log. It only shows and calls.</summary>
internal sealed class MainWindow : ShellForm
{
    private readonly DesktopHost host;
    private readonly StartupSwitch startup;
    private readonly LogBuffer log;
    private readonly Label headline = Ui.Wrapping();
    private readonly Label usb = Ui.Wrapping();
    private readonly Label wifi = Ui.Wrapping();
    private readonly PieceCheck wifiSwitch = new("&Wi-Fi", "Let the tablet connect over Wi-Fi", "wifi", right: false);
    private readonly PieceCheck startupSwitch = new("&Startup", "Start ShieldBreaker when you sign in", "run", right: true);
    private readonly PieceButton settings = new("Se&ttings", "Tablet, projects", "Pair the tablet and set up projects, tasks and slots",
        "gear", right: false);
    private readonly PieceButton block = new("&Block all", "Stop access", "Block every permission", "lock", right: true, Tone.Danger);
    private readonly Board board;
    private readonly Button chooseAdb = Ui.Command("Choose &adb.exe...", "Choose where adb.exe is");
    private readonly Label permissionsTitle = Ui.Title("What the tablet may do", 15);
    private readonly Label allowed = new() { AutoSize = true, BackColor = Color.Transparent };
    private readonly PermissionList permissions;
    private readonly Label logTitle = Ui.Title("Recent &log", 11);
    private readonly TextBox recent = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, WordWrap = true, MaxLength = 0,
        AccessibleName = "Recent log"
    };
    private readonly FieldFrame logFrame;
    private readonly ToolTip tips = new();
    private SettingsWindow? settingsWindow;
    private long shownLog = -1;
    // Set while the window changes a control itself, so that no change counts as the owner's.
    private bool updating;

    internal MainWindow(DesktopHost host, StartupSwitch startup, LogBuffer log)
    {
        this.host = host;
        this.startup = startup;
        this.log = log;
        Text = AccessibleName = "ShieldBreaker";
        ClientSize = new Size(980, 680);
        MinimumSize = new Size(760, 540);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        board = new Board(wifiSwitch, startupSwitch, settings, block);
        permissions = new PermissionList((id, on) => host.Grants?.SetAllowed(id, on));
        recent.Font = Typeface.Mono(9);
        logFrame = new FieldFrame(recent, fills: true) { Dock = DockStyle.None };
        headline.Font = Typeface.Facet(15);
        foreach (var line in new[] { headline, usb, wifi })
        {
            line.AutoSize = false;
            line.Anchor = AnchorStyles.None;
        }
        foreach (var (control, order) in new (Control, int)[]
        {
            (board, 0), (headline, 1), (usb, 2), (wifi, 3), (chooseAdb, 4), (permissionsTitle, 5), (allowed, 6),
            (permissions, 7), (logTitle, 8), (logFrame, 9)
        })
        {
            control.TabIndex = order;
            control.Anchor = AnchorStyles.None;
            Controls.Add(control);
        }
        tips.SetToolTip(startupSwitch, "Start ShieldBreaker with Windows");
        tips.SetToolTip(block, "Block every permission now");

        wifiSwitch.CheckedChanged += (_, _) =>
        {
            if (!updating) host.SetWifi(wifiSwitch.Checked);
        };
        startupSwitch.CheckedChanged += (_, _) => ChangeStartup();
        block.Click += (_, _) =>
        {
            host.Grants?.BlockAll();
            Render();
        };
        chooseAdb.Click += (_, _) => ChooseAdb();
        settings.Click += (_, _) => OpenSettings();
        Colors();
        ResumeLayout(performLayout: true);
    }

    private void Colors()
    {
        headline.ForeColor = permissionsTitle.ForeColor = logTitle.ForeColor = Palette.Ink;
        usb.ForeColor = wifi.ForeColor = allowed.ForeColor = Palette.InkSoft;
        recent.ForeColor = Palette.InkSoft;
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Colors();
    }

    /// <summary>The tablet on the left with the log below, and what it may do on the right.</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (board is null || ClientSize.Height < 10) return;
        int edge = Px(18), gap = Px(8), high = ClientSize.Height;
        int left = Math.Clamp(ClientSize.Width * 36 / 100, Px(280), Px(372)) - edge;
        // The log keeps a few lines, and the board takes less when the window is low.
        int texts = Tall(headline, left) + Tall(usb, left) + Tall(wifi, left) + (chooseAdb.Visible ? Px(46) : 0);
        int free = high - edge * 2 - texts - gap * 3 - Px(30);
        int tall = Math.Clamp(free - Px(130), Px(250), left * 364 / 352);
        board.Bounds = new(edge, edge, left, tall);
        int top = board.Bottom + Px(14);
        foreach (var line in new[] { headline, usb, wifi })
        {
            line.Bounds = new(edge, top, left, Tall(line, left));
            top = line.Bottom + Px(2);
        }
        if (chooseAdb.Visible)
        {
            chooseAdb.Location = new(edge, top + Px(4));
            top = chooseAdb.Bottom;
        }
        logTitle.Location = new(edge, top + Px(4));
        logFrame.Bounds = new(edge, logTitle.Bottom + Px(2), left, Math.Max(Px(40), high - edge - logTitle.Bottom - Px(2)));
        int column = edge + left + Px(20), wide = ClientSize.Width - column - edge;
        permissionsTitle.Location = new(column, edge - Px(4));
        allowed.Location = new(column + wide - allowed.Width, permissionsTitle.Top + (permissionsTitle.Height - allowed.Height) / 2 + Px(2));
        permissions.Bounds = new(column, permissionsTitle.Bottom + gap, wide, high - edge - permissionsTitle.Bottom - gap);
    }

    private static int Tall(Label label, int width) =>
        label.Text.Length == 0 ? 0 : label.GetPreferredSize(new Size(width, 0)).Height;

    /// <summary>Shows the window in front, also from the icon or a second start.</summary>
    internal void Open()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        Render();
    }

    /// <summary>True while the settings hold changes that nobody saved.</summary>
    internal bool HasUnsavedSettings => settingsWindow?.HasChanges == true;

    private void OpenSettings()
    {
        using var opened = settingsWindow = new SettingsWindow(host) { Icon = Icon };
        opened.ShowDialog(this);
        settingsWindow = null;
        Render();
    }

    internal void Render()
    {
        if (!Visible) return;
        updating = true;
        try
        {
            var status = host.Status;
            bool moved = Set(headline, status.Headline) | Set(usb, Line("USB", status.Usb)) | Set(wifi, Line("Wi-Fi", status.Wifi));
            TellBoard(status.Link);
            wifiSwitch.Checked = host.WifiEnabled;
            startupSwitch.Checked = StartsWithWindows();
            var grants = host.Grants?.List() ?? [];
            block.Enabled = permissions.Enabled = grants.Count > 0;
            permissions.Render(grants);
            moved |= Set(allowed, grants.Count == 0 ? "Nothing yet" : $"{grants.Count(grant => grant.Allowed)} of {grants.Count} allowed");
            // The button only helps while adb.exe is missing or the cable has a problem.
            bool adb = status.Link != TabletLink.Usb;
            if (chooseAdb.Visible != adb)
            {
                chooseAdb.Visible = adb;
                moved = true;
            }
            if (moved) PerformLayout();
            RenderLog();
        }
        finally
        {
            updating = false;
        }
    }

    private static string Line(string transport, string text) => text.Length == 0 ? "" : $"{transport}: {text}";

    private void TellBoard(TabletLink link)
    {
        var (glyph, title, text, tint) = link switch
        {
            TabletLink.Usb => ("link", "USB", "Tablet connected", Palette.Light),
            TabletLink.Wifi => ("wifi", "Wi-Fi", "Tablet connected", Palette.Light),
            TabletLink.Waiting => ("tablet", "Waiting", "for the tablet", Palette.InkSoft),
            _ => ("warn", "Not ready", "See below", Palette.Heat)
        };
        board.Tell(glyph, title, text, tint);
    }

    private void RenderLog()
    {
        long version = log.Version;
        // A selection stays while the owner copies from the log.
        if (version == shownLog || recent.SelectionLength > 0) return;
        shownLog = version;
        recent.Text = string.Join(Environment.NewLine, log.Lines());
        recent.SelectionStart = recent.TextLength;
        recent.ScrollToCaret();
    }

    private bool StartsWithWindows()
    {
        try
        {
            return startup.Enabled;
        }
        catch (Exception error) when (IsRegistryError(error))
        {
            return false;
        }
    }

    private void ChangeStartup()
    {
        if (updating) return;
        try
        {
            startup.Set(startupSwitch.Checked);
        }
        catch (Exception error) when (IsRegistryError(error))
        {
            Ui.Tell(this, "Windows did not allow the change.");
            Render();
        }
    }

    private static bool IsRegistryError(Exception error) =>
        error is IOException or UnauthorizedAccessException or System.Security.SecurityException;

    private void ChooseAdb()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose adb.exe", Filter = "adb.exe|adb.exe", CheckFileExists = true,
            InitialDirectory = Path.GetDirectoryName(host.AdbPath) ?? ""
        };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (!host.ChooseAdb(dialog.FileName)) Ui.Tell(this, "Choose adb.exe in a folder of this PC.");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Render();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Hide();
    }

    // Closing keeps the Host running. Only the end of Windows or of the program closes the window.
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        base.OnFormClosing(e);
        if (e.CloseReason is CloseReason.WindowsShutDown or CloseReason.ApplicationExitCall) return;
        e.Cancel = true;
        Hide();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) tips.Dispose();
        base.Dispose(disposing);
    }

    private static bool Set(Label label, string text)
    {
        if (label.Text == text) return false;
        label.Text = text;
        return true;
    }
}
