using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>The icon near the clock and the life of the program. The window only hides until Exit.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    // Ending a task or an agent takes a few seconds.
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(20);

    private readonly DesktopHost host;
    private readonly MainWindow window;
    private readonly TrayIcons icons = new();
    private readonly ContextMenuStrip menu = new();
    private readonly NotifyIcon icon;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private readonly CancellationTokenSource stop = new();
    private readonly Task checks;
    private bool exiting;

    internal TrayApplication(DesktopHost host, StartupSwitch startup, LogBuffer log, SingleInstance instance,
        bool showWindow)
    {
        this.host = host;
        window = new MainWindow(host, startup, log) { Icon = icons.For(TabletLink.Unavailable) };
        // The handle exists before the window shows, so that a second start can reach it.
        _ = window.Handle;

        var open = new ToolStripMenuItem("&Open", null, (_, _) => window.Open());
        open.Font = new Font(open.Font, FontStyle.Bold);
        menu.Items.Add(open);
        var block = new ToolStripMenuItem("&Block everything", null, (_, _) => BlockEverything());
        menu.Items.Add(block);
        menu.Opening += (_, _) => block.Enabled = host.Grants is not null;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("E&xit", null, (_, _) => Exit()));
        icon = new NotifyIcon
        {
            ContextMenuStrip = menu, Icon = icons.For(TabletLink.Unavailable), Text = "ShieldBreaker", Visible = true
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) window.Open();
        };
        timer.Tick += (_, _) => Render();
        timer.Start();
        instance.OnShow(() =>
        {
            if (!window.IsDisposed) window.BeginInvoke(window.Open);
        });
        checks = Task.Run(() => host.Run(stop.Token));
        if (showWindow) window.Open();
    }

    private void Render()
    {
        var status = host.Status;
        var picture = icons.For(status.Link);
        if (!ReferenceEquals(window.Icon, picture)) window.Icon = picture;
        if (!ReferenceEquals(icon.Icon, picture)) icon.Icon = picture;
        string text = $"ShieldBreaker: {status.Headline}";
        // Windows shows at most 127 characters.
        if (text.Length > 127) text = text[..124] + "...";
        if (icon.Text != text) icon.Text = text;
        window.Render();
    }

    private void BlockEverything()
    {
        if (host.Grants is not { } grants) return;
        grants.BlockAll();
        window.Render();
        icon.ShowBalloonTip(3000, "ShieldBreaker", "All permissions are blocked.", ToolTipIcon.Info);
    }

    private void Exit()
    {
        if (exiting) return;
        exiting = true;
        string lost = (host.HasRunningWork ? "A task or an agent is running. Exit ends it.\n\n" : "") +
            (window.HasUnsavedSettings ? "The settings have changes that are not saved.\n\n" : "");
        if (lost.Length > 0 && MessageBox.Show(
                lost + "Do you want to exit?", "ShieldBreaker",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
        {
            exiting = false;
            return;
        }
        timer.Stop();
        icon.Visible = false;
        window.Hide();
        stop.Cancel();
        // Away from the window's thread, which waits here.
        try
        {
            Task.Run(async () =>
            {
                await checks;
                await host.DisposeAsync();
            }).Wait(ExitLimit);
        }
        catch (AggregateException)
        {
            // The program ends all the same, and Windows releases what is left.
        }
        ExitThread();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            timer.Dispose();
            icon.Dispose();
            menu.Dispose();
            window.Dispose();
            icons.Dispose();
            stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
