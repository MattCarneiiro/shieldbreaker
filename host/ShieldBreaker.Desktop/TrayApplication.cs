using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;
using ShieldBreaker.Host.Toolkit;

namespace ShieldBreaker.Desktop;

/// <summary>The icon near the clock and the life of the program. The window only hides until Exit.</summary>
internal sealed class TrayApplication : ApplicationContext
{
    // Ending a task or an agent takes a few seconds.
    private static readonly TimeSpan ExitLimit = TimeSpan.FromSeconds(20);

    private readonly DesktopHost host;
    private readonly MainWindow window;
    private readonly TrayIcons icons = new();
    private readonly ShellMenu menu = new();
    private readonly NotifyIcon icon;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 500 };
    private readonly CancellationTokenSource stop = new();
    private readonly Task checks;
    private bool exiting;
    // The window of the open question, which shows once and only while the question waits.
    private AskWindow? ask;
    private GrantQuestion? asked;
    private readonly ScreenToolkit toolkit;
    private readonly ScreenPipe pipe;
    // True while the balloon on the screen is the one of a change by the toolkit.
    private bool offersUndo;

    internal TrayApplication(DesktopHost host, StartupSwitch startup, LogBuffer log, SingleInstance instance,
        bool showWindow)
    {
        this.host = host;
        window = new MainWindow(host, startup, log) { Icon = icons.For(TabletLink.Unavailable) };
        // The handle exists before the window shows, so that a second start can reach it.
        _ = window.Handle;

        // The first entry is what a click on the icon does.
        var open = menu.Add("&Open", "pc", window.Open);
        open.Font = Typeface.Facet(10);
        var block = menu.Add("&Block everything", "lock", BlockEverything);
        menu.Opening += (_, _) => block.Enabled = host.Grants is not null;
        menu.Items.Add(new ToolStripSeparator());
        menu.Add("E&xit", "close", Exit);
        icon = new NotifyIcon
        {
            ContextMenuStrip = menu, Icon = icons.Small(TabletLink.Unavailable), Text = "ShieldBreaker", Visible = true
        };
        icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left) window.Open();
        };
        // Asked for at each request, because a pairing and new settings put another object in place.
        // To join with U-012: () => host.Screen.
        Func<IScreenDesk?> screen = () => null;
        toolkit = new ScreenToolkit(screen, log.WriteLine);
        toolkit.ChangedByToolkit += summary =>
        {
            if (!window.IsDisposed) window.BeginInvoke(() => OfferUndo(summary));
        };
        pipe = new ScreenPipe(ScreenPipe.UserName, toolkit.Answer, log.WriteLine);
        icon.BalloonTipClicked += (_, _) => UndoToolkit();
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
        var small = icons.Small(status.Link);
        if (!ReferenceEquals(icon.Icon, small)) icon.Icon = small;
        string text = $"ShieldBreaker: {status.Headline}";
        // Windows shows at most 127 characters.
        if (text.Length > 127) text = text[..124] + "...";
        if (icon.Text != text) icon.Text = text;
        window.Render();
        ShowQuestion(host.Asks);
    }

    private void ShowQuestion(GrantAsks? asks)
    {
        var question = asks?.Current;
        if (ReferenceEquals(question, asked)) return;
        ask?.Dismiss();
        ask = null;
        asked = question;
        if (asks is null || question is null) return;
        ask = new AskWindow(question.Id, question.Description, allow => asks.Answer(question, allow))
        {
            Icon = window.Icon
        };
        ask.Show();
    }

    private void BlockEverything()
    {
        if (host.Grants is not { } grants) return;
        grants.BlockAll();
        window.Render();
        Balloon("All permissions are blocked.");
    }

    private void Balloon(string text, bool undo = false)
    {
        offersUndo = undo;
        // Windows shows at most 255 characters.
        if (text.Length > 255) text = text[..252] + "...";
        icon.ShowBalloonTip(undo ? 10000 : 3000, "ShieldBreaker", text, ToolTipIcon.None);
    }

    private void OfferUndo(string summary)
    {
        if (!exiting) Balloon($"Claude changed the screen of the tablet. Click here to undo.\n{summary}", undo: true);
    }

    private void UndoToolkit()
    {
        if (!offersUndo || exiting) return;
        offersUndo = false;
        // Away from the window's thread, because what listens to the change can wait for it.
        Task.Run(() => toolkit.UndoLast("the notification of the toolkit")).ContinueWith(done =>
        {
            if (exiting) return;
            Balloon(!done.IsCompletedSuccessfully ? "The undo did not work. The log says more."
                : done.Result switch
                {
                    ToolkitUndo.Done => "The screen from before is back.",
                    ToolkitUndo.ChangedSince => "Nothing was undone, because the screen changed again.",
                    _ => "Nothing was undone. There is no step back after a pairing or new settings."
                });
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void Exit()
    {
        if (exiting) return;
        exiting = true;
        string lost = (host.HasRunningWork ? "A task or an agent is running. Exit ends it.\n\n" : "") +
            (window.HasUnsavedSettings ? "The settings have changes that are not saved.\n\n" : "");
        if (lost.Length > 0 && !Ui.Ask(null, lost + "Do you want to exit?", "Exit"))
        {
            exiting = false;
            return;
        }
        timer.Stop();
        pipe.Dispose();
        ask?.Dismiss();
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
            pipe.Dispose();
            ask?.Dispose();
            icon.Dispose();
            menu.Dispose();
            window.Dispose();
            icons.Dispose();
            stop.Dispose();
        }
        base.Dispose(disposing);
    }
}
