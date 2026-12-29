using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>Shows the connection, the permissions and the recent log. It only shows and calls.</summary>
internal sealed class MainWindow : Form
{
    private readonly DesktopHost host;
    private readonly StartupSwitch startup;
    private readonly LogBuffer log;
    private readonly Label headline = Ui.Wrapping();
    private readonly Label usb = Ui.Wrapping();
    private readonly Label wifi = Ui.Wrapping();
    private readonly CheckBox wifiSwitch = Switch("&Wi-Fi", "Let the tablet connect over Wi-Fi");
    private readonly CheckBox startupSwitch = Switch("&Start with Windows", "Start ShieldBreaker when you sign in");
    private readonly Button block = Ui.Command("&Block everything", "Block every permission");
    private readonly Button chooseAdb = Ui.Command("Choose &adb.exe...", "Choose where adb.exe is");
    private readonly PermissionList permissions = new()
    {
        Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, ShowItemToolTips = true,
        MultiSelect = false, HeaderStyle = ColumnHeaderStyle.Nonclickable, AccessibleName = "Permissions"
    };
    private readonly TextBox recent = new()
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
        MaxLength = 0, AccessibleName = "Recent log"
    };
    private readonly Button settings = Ui.Command("Se&ttings...", "Pair the tablet and set up projects, tasks and slots");
    private SettingsWindow? settingsWindow;
    private long shownLog = -1;
    // Set while the window changes a control itself, so that no change counts as the owner's.
    private bool updating;
    private int columnDpi;

    internal MainWindow(DesktopHost host, StartupSwitch startup, LogBuffer log)
    {
        this.host = host;
        this.startup = startup;
        this.log = log;
        SuspendLayout();
        Text = "ShieldBreaker";
        AccessibleName = "ShieldBreaker";
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(760, 620);
        MinimumSize = new Size(560, 480);
        StartPosition = FormStartPosition.CenterScreen;
        KeyPreview = true;

        var connection = Stack(3);
        connection.Controls.Add(headline, 0, 0);
        connection.SetColumnSpan(headline, 3);
        headline.Font = new Font(Font, FontStyle.Bold);
        connection.Controls.Add(Ui.Caption("USB:"), 0, 1);
        connection.Controls.Add(usb, 1, 1);
        connection.Controls.Add(chooseAdb, 2, 1);
        connection.Controls.Add(Ui.Caption("Wi-Fi:"), 0, 2);
        connection.Controls.Add(wifi, 1, 2);
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        connection.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var switches = new FlowLayoutPanel { AutoSize = true, Dock = DockStyle.Fill, WrapContents = true };
        switches.Controls.AddRange([wifiSwitch, startupSwitch, block, settings]);

        var page = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Padding = new(10) };
        page.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        page.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        page.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        page.Controls.Add(connection, 0, 0);
        page.Controls.Add(switches, 0, 1);
        page.Controls.Add(Ui.Caption("&Permissions"), 0, 2);
        page.Controls.Add(permissions, 0, 3);
        page.Controls.Add(Ui.Caption("Recent &log"), 0, 4);
        page.Controls.Add(recent, 0, 5);
        Controls.Add(page);

        permissions.Columns.Add("Permission");
        permissions.Columns.Add("What the tablet may do");
        permissions.Columns.Add("Risk");
        recent.Font = new Font(FontFamily.GenericMonospace, Font.Size);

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
        permissions.ItemChecked += (_, e) => ChangePermission(e.Item);
        ResumeLayout(performLayout: true);
    }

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
        SizeColumns();
        updating = true;
        try
        {
            var status = host.Status;
            Set(headline, status.Headline);
            Set(usb, status.Usb);
            Set(wifi, status.Wifi);
            wifiSwitch.Checked = host.WifiEnabled;
            startupSwitch.Checked = StartsWithWindows();
            RenderPermissions(host.Grants?.List() ?? []);
            RenderLog();
        }
        finally
        {
            updating = false;
        }
    }

    // A list does not scale its columns with the screen, so the widths follow the DPI here.
    private void SizeColumns()
    {
        if (columnDpi == DeviceDpi) return;
        columnDpi = DeviceDpi;
        int[] widths = [130, 290, 290];
        for (int i = 0; i < widths.Length; i++) permissions.Columns[i].Width = LogicalToDeviceUnits(widths[i]);
    }

    private void RenderPermissions(IReadOnlyList<HostGrant> grants)
    {
        block.Enabled = permissions.Enabled = grants.Count > 0;
        if (!grants.Select(grant => grant.Id).SequenceEqual(permissions.Items.Cast<ListViewItem>().Select(item => item.Name)))
        {
            permissions.BeginUpdate();
            permissions.Items.Clear();
            foreach (var grant in grants)
            {
                string risk = GrantRisk.Warning(grant.Id);
                var item = new ListViewItem([grant.Id, grant.Description, risk])
                {
                    Name = grant.Id, Checked = grant.Allowed, ToolTipText = $"{grant.Description} {risk}".Trim()
                };
                permissions.Items.Add(item);
            }
            permissions.EndUpdate();
        }
        for (int i = 0; i < grants.Count; i++)
            if (permissions.Items[i].Checked != grants[i].Allowed) permissions.Items[i].Checked = grants[i].Allowed;
    }

    private void ChangePermission(ListViewItem item)
    {
        if (updating || host.Grants is not { } grants) return;
        // Windows also raises this while it builds the list, so only a real difference counts.
        if (grants.List().FirstOrDefault(grant => grant.Id == item.Name) is { } grant && grant.Allowed != item.Checked)
            grants.SetAllowed(grant.Id, item.Checked);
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
            MessageBox.Show(this, "Windows did not allow the change.", Text, MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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
        if (!host.ChooseAdb(dialog.FileName))
            MessageBox.Show(this, "Choose adb.exe in a folder of this PC.", Text, MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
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

    private static void Set(Label label, string text)
    {
        if (label.Text != text) label.Text = text;
    }

    private static TableLayoutPanel Stack(int columns) => new()
    {
        AutoSize = true, Dock = DockStyle.Fill, ColumnCount = columns
    };

    private static CheckBox Switch(string text, string name) => new()
    {
        Text = text, AutoSize = true, AccessibleName = name, Margin = new(3, 6, 12, 3)
    };
}
