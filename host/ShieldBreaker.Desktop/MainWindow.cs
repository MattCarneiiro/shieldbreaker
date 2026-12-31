using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The screen of the tablet, which the owner puts together here, under a line with the connection. Everything else is
/// in the settings. The window only shows and calls.
/// </summary>
internal sealed class MainWindow : ShellForm
{
    private readonly DesktopHost host;
    private readonly StartupSwitch startup;
    private readonly LogBuffer log;
    private readonly Label headline = Line();
    private readonly Label detail = Line();
    private readonly Button chooseAdb = Ui.Command("Choose &adb.exe...", "Choose where adb.exe is");
    private readonly Button pair = Ui.Command("&Pair tablet...", "Pair the tablet", glyph: "tablet");
    private readonly Button settings = Ui.Command("Se&ttings",
        "Settings: tablet, permissions, Wi-Fi, projects, files and scripts, and the log", glyph: "gear");
    private readonly ScreenEditor editor;
    private readonly ToolTip tips = new();
    private Dictionary<string, string> descriptions = [];
    private SettingsWindow? settingsWindow;
    private TabletLink link;

    /// <summary>The screen is null while the Host does not run.</summary>
    internal MainWindow(DesktopHost host, StartupSwitch startup, LogBuffer log, Func<IScreenDesk?>? screen = null)
    {
        this.host = host;
        this.startup = startup;
        this.log = log;
        Text = AccessibleName = "ShieldBreaker";
        ClientSize = new Size(1120, 740);
        MinimumSize = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        // Joined to the Host of U-012 with host.Screen.
        editor = new ScreenEditor(screen ?? (() => host.Screen), id => descriptions.GetValueOrDefault(id)) { TabIndex = 3 };
        headline.Font = Typeface.Facet(14);
        detail.Font = Typeface.Body(9.25f);
        (chooseAdb.TabIndex, pair.TabIndex, settings.TabIndex) = (0, 1, 2);
        foreach (var control in new Control[] { headline, detail, chooseAdb, pair, settings, editor })
        {
            control.Anchor = AnchorStyles.None;
            Controls.Add(control);
        }
        chooseAdb.Visible = false;
        tips.SetToolTip(settings, "Tablet, permissions, Wi-Fi, projects, files and log");

        chooseAdb.Click += (_, _) => ChooseAdb(this, host);
        pair.Click += (_, _) => OpenSettings(SettingsWindow.TabletPageName);
        settings.Click += (_, _) => OpenSettings(null);
        Colors();
        ResumeLayout(performLayout: true);
    }

    private static Label Line() => new()
    {
        AutoSize = false, AutoEllipsis = true, BackColor = Color.Transparent, UseMnemonic = false,
        TextAlign = ContentAlignment.MiddleLeft
    };

    private void Colors()
    {
        headline.ForeColor = Palette.Ink;
        detail.ForeColor = Palette.InkSoft;
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Colors();
    }

    private int HeadHeight => Px(68);

    private Rectangle MarkBox => new(Px(16), Px(12), Px(40), Px(40));

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (editor is null || ClientSize.Height < 10) return;
        int edge = Px(14), right = ClientSize.Width - edge, top = Px(13);
        foreach (var button in new[] { settings, pair, chooseAdb })
        {
            if (button == chooseAdb && !adbNeeded) continue;
            button.Size = button.GetPreferredSize(Size.Empty);
            right -= button.Width;
            button.Location = new(right, top);
            right -= Px(8);
        }
        int left = MarkBox.Right + Px(12), wide = Math.Max(Px(60), right - Px(8) - left);
        // A long sentence, such as why the Host does not run, takes both lines when there is nothing else to say.
        bool both = !linked && TextRenderer.MeasureText(headline.Text, headline.Font, Size.Empty,
            TextFormatFlags.SingleLine).Width > wide;
        detail.Visible = !both;
        headline.SetBounds(left, Px(9), wide, both ? Px(52) : Px(27));
        detail.SetBounds(left, Px(37), wide, Px(20));
        editor.SetBounds(edge, HeadHeight, ClientSize.Width - edge * 2, ClientSize.Height - HeadHeight - Px(8));
    }

    /// <summary>The mark says how the connection stands: its light goes out without a tablet.</summary>
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        bool connected = link is TabletLink.Usb or TabletLink.Wifi;
        if (Palette.Contrast) Glyph.DrawMark(e.Graphics, MarkBox, Palette.Ink, Palette.Ink, Palette.Ink);
        else if (connected) Glyph.DrawMark(e.Graphics, MarkBox, Palette.Core, Palette.Light, Palette.Depth);
        else
        {
            var dim = link == TabletLink.Waiting ? Palette.InkFaint : Palette.Heat;
            Glyph.DrawMark(e.Graphics, MarkBox, dim, Palette.Blend(dim, Palette.Canvas, .3f), Palette.Edge);
        }
    }

    /// <summary>Shows the window in front, also from the icon or a second start.</summary>
    internal void Open()
    {
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        Render();
        editor.Reread();
    }

    /// <summary>True while the settings hold changes that nobody saved.</summary>
    internal bool HasUnsavedSettings => settingsWindow?.HasChanges == true;

    private void OpenSettings(string? page)
    {
        using var opened = settingsWindow = new SettingsWindow(host, startup, log, page) { Icon = Icon };
        opened.ShowDialog(this);
        settingsWindow = null;
        Render();
        editor.Reread();
    }

    private bool adbNeeded, linked;

    internal void Render()
    {
        if (!Visible) return;
        var status = host.Status;
        bool moved = Set(headline, status.Headline);
        linked = status.Usb.Length > 0 || status.Wifi.Length > 0;
        string both = string.Join("     ", new[] { Named("USB", status.Usb), Named("Wi-Fi", status.Wifi) }
            .Where(text => text.Length > 0));
        Set(detail, both.Length > 0 ? both : "The screen below is what the tablet shows.");
        tips.SetToolTip(headline, status.Headline);
        tips.SetToolTip(detail, both.Replace("     ", Environment.NewLine));
        if (link != status.Link)
        {
            link = status.Link;
            Invalidate(MarkBox);
        }
        // The button only helps while adb.exe is missing.
        bool adb = status.Usb == UsbBridge.Describe(UsbState.AdbMissing);
        if (adbNeeded != adb)
        {
            chooseAdb.Visible = adbNeeded = adb;
            moved = true;
        }
        if (Set(pair, host.IsPaired ? "&Pairing..." : "&Pair tablet...")) moved = true;
        if (moved) PerformLayout();
        descriptions = (host.Grants?.List() ?? []).ToDictionary(grant => grant.Id, grant => grant.Description);
        editor.Follow(status.Link == TabletLink.Unavailable ? status.Headline : "",
            status.Link is TabletLink.Usb or TabletLink.Wifi);
    }

    private static string Named(string transport, string text) => text.Length == 0 ? "" : $"{transport}: {text}";

    internal static void ChooseAdb(IWin32Window owner, DesktopHost host)
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Choose adb.exe", Filter = "adb.exe|adb.exe", CheckFileExists = true,
            InitialDirectory = Path.GetDirectoryName(host.AdbPath) ?? ""
        };
        if (dialog.ShowDialog(owner) != DialogResult.OK) return;
        if (!host.ChooseAdb(dialog.FileName)) Ui.Tell(owner, "Choose adb.exe in a folder of this PC.");
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Render();
    }

    // Ctrl+Z also from the line with the connection. Inside the editor, the editor answers it.
    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData != (Keys.Control | Keys.Z) || editor.ContainsFocus) return base.ProcessCmdKey(ref msg, keyData);
        editor.Undo();
        return true;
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

    private static bool Set(Control control, string text)
    {
        if (control.Text == text) return false;
        control.Text = text;
        return true;
    }
}
