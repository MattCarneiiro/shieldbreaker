using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// Puts the screen of the tablet together: the pieces at the left, the tablet at the right. Dragging is its own, with
/// the capture of the mouse, so the pieces can make room and the drawing never waits for Windows.
/// </summary>
internal sealed class ScreenEditor : Panel
{
    private const string Hint = "Drag a piece onto the tablet. Each change is saved and reaches the tablet at once.";

    private readonly Func<IScreenDesk?> desk;
    private readonly Func<string, string?> describe;
    private readonly ScreenSession session;
    private readonly PieceTray tray = new() { TabIndex = 0 };
    private readonly PageStrip strip = new() { TabIndex = 1 };
    private readonly ShardButton undo = new("Undo", "Undo the last change", "back") { AutoSize = false, TabIndex = 2 };
    private readonly ShardButton turn = new("Turn", "Turn the tablet", "refresh") { AutoSize = false, TabIndex = 3 };
    private readonly TabletView tablet = new() { TabIndex = 4 };
    private readonly Label message = new()
    {
        BackColor = Color.Transparent, UseMnemonic = false, TextAlign = ContentAlignment.MiddleCenter, AutoEllipsis = true
    };
    private readonly ToolTip tips = new();
    private PieceGhost? ghost;
    private int page;
    private string? pageName;
    private bool landscape, connected, compact;
    private string reason = "", local = "", said = "";
    // A held piece: where the mouse went down, and whether it has moved far enough to be a drag.
    private (string Id, bool FromTablet, Point At)? held;
    private bool dragging;
    private int? over;

    internal ScreenEditor(Func<IScreenDesk?> desk, Func<string, string?> describe)
    {
        this.desk = desk;
        this.describe = describe;
        session = new ScreenSession(action =>
        {
            // The Host answers and raises its changes on other threads, also while the window closes.
            try
            {
                if (!IsDisposed && IsHandleCreated) BeginInvoke(action);
            }
            catch (InvalidOperationException)
            {
                // The window is gone, and with it what would show the change.
            }
        });
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        message.Font = Typeface.Body(9.25f);
        Controls.AddRange([tray, strip, undo, turn, tablet, message]);
        tips.SetToolTip(undo, "Undo the last change (Ctrl+Z)");
        tips.SetToolTip(turn, "Turn the tablet");

        session.Updated += Render;
        undo.Click += (_, _) => Undo();
        turn.Click += (_, _) =>
        {
            landscape = !landscape;
            Render();
        };
        tray.Add += Append;
        tray.Remove += Take;
        tray.Pressed += (id, at) => Press(id, false, at);
        tray.Moved += Drag;
        tray.Released += Drop;
        tray.Lost += Cancel;
        tablet.Pressed += (id, at) => Press(id, true, at);
        tablet.Moved += Drag;
        tablet.Released += Drop;
        tablet.Lost += Cancel;
        tablet.Remove += Take;
        tablet.Step += MoveBy;
        tablet.Rename += NamePiece;
        tablet.Allow += id =>
        {
            session.Allow(id);
            Announce($"Allowed what {Called(id)} needs.");
        };
        tablet.Start += start =>
        {
            session.Change(layout => ScreenEdits.Begin(layout, page, start));
            pageName = ScreenEdits.Page(Current, page).Name;
            Announce($"Started with {start.Name}.");
            tablet.Focus();
        };
        strip.Chosen += index =>
        {
            page = index;
            pageName = ScreenEdits.Page(Current, index).Name;
            local = "";
            Render();
        };
        strip.Added += AddPage;
        strip.Renaming += NamePage;
        strip.Moved += (index, step) =>
        {
            pageName = ScreenEdits.Page(Current, index).Name;
            session.Change(layout => ScreenEdits.MovePage(layout, index, step));
        };
        strip.Deleted += index =>
        {
            string name = ScreenEdits.Page(Current, index).Name;
            pageName = null;
            session.Change(layout => ScreenEdits.DeletePage(layout, index));
            Announce($"Deleted the page {name}. Undo brings it back.");
        };
        Render();
    }

    private ScreenLayout Current => session.State.Layout;

    private ScreenPage Shown => ScreenEdits.Page(Current, page);

    /// <summary>Follows the Host: its screen while it runs, and else why it does not.</summary>
    internal void Follow(string why, bool tabletConnected)
    {
        bool changed = reason != why || connected != tabletConnected;
        (reason, connected) = (why, tabletConnected);
        var before = session.State;
        session.Attach(desk());
        if (changed && ReferenceEquals(before, session.State)) Render();
    }

    /// <summary>Reads the screen again, such as after the permissions changed in the settings.</summary>
    internal void Reread() => session.Refresh();

    private string Called(string id)
    {
        var own = Shown.Pieces.FirstOrDefault(piece => piece.Id == id)?.Name;
        return own ?? Usual(id);
    }

    private string Usual(string id) =>
        session.State.Options.FirstOrDefault(option => option.Id == id)?.Name ??
        (!id.StartsWith(ScreenPieces.Program, StringComparison.Ordinal) ? id[(id.IndexOf(':') + 1)..]
            : session.State.ProgramsReady ? "Program not found" : "Program");

    private void Render()
    {
        var state = session.State;
        var pages = state.Layout.Pages;
        // The same page stays open when a change moved it.
        int found = pages.ToList().FindIndex(item => item.Name == pageName);
        page = found >= 0 ? found : Math.Clamp(page, 0, Math.Max(0, pages.Count - 1));
        var shown = Shown;
        pageName = shown.Name;
        string[] names = pages.Count == 0 ? [shown.Name] : [.. pages.Select(item => item.Name)];
        strip.Tell(names, page, state.Available, pages.Count > 0);
        tray.Tell(state.Options, state.ProgramsReady, shown, state.Blocked.Keys.ToArray(), describe, state.Available);
        PieceView View(ScreenPiece piece) => new(piece.Id, piece.Name ?? Usual(piece.Id),
            ScreenWords.Glyph(piece.Id, Usual(piece.Id)), state.Blocked.ContainsKey(piece.Id));
        tablet.Show(new([.. shown.Pieces.Select(View)], names, page, state.Available, connected, landscape,
            reason.Length > 0 ? reason : "Waiting for the Host.", ScreenEdits.Starts(state.Options)
                // The programs can take seconds, and Code without VS Code would miss its first piece.
                .Where(start => start.Name != "Code" || state.ProgramsReady).ToArray()));
        undo.Enabled = state.Available && state.CanUndo;
        NameButtons();
        Say(state);
    }

    private void NameButtons()
    {
        string now = landscape ? "Landscape" : "Portrait";
        turn.Text = compact ? "" : now;
        turn.AccessibleName = $"Turn the tablet, now {now.ToLowerInvariant()}";
        turn.Invalidate();
        undo.Invalidate();
    }

    private void Say(ScreenState state)
    {
        string problem = local.Length > 0 ? local : state.Problem;
        string text = problem.Length > 0 ? problem : !state.Available ? "" :
            state.Blocked.Keys.Any(id => ScreenEdits.Has(Shown, id))
                ? "A lock means that the piece is blocked. Click the lock to allow it." : Hint;
        message.ForeColor = problem.Length > 0 ? Palette.Heat : Palette.InkSoft;
        if (message.Text == text) return;
        message.Text = text;
        if (problem.Length > 0 && problem != said) tablet.Announce(problem);
        said = problem;
    }

    private void Announce(string text)
    {
        if (session.State.Problem.Length == 0) tablet.Announce(text);
    }

    // ---- Changes

    private void Put(string id, int index)
    {
        if (ScreenEdits.Full(Shown, id) is { } full)
        {
            local = full;
            Render();
            return;
        }
        local = "";
        bool there = ScreenEdits.Has(Shown, id);
        string name = Shown.Name;
        session.Change(layout => ScreenEdits.Place(layout, page, id, index));
        pageName = name;
        tablet.Select(id);
        if (ScreenEdits.Has(Shown, id))
            Announce($"{Called(id)} is {(there ? "now " : "")}piece {Shown.Pieces.ToList().FindIndex(piece => piece.Id == id) + 1} " +
                $"of {Shown.Pieces.Count} on {name}.");
    }

    /// <summary>Without dragging, a piece goes to the end. One that is there already stays.</summary>
    private void Append(string id)
    {
        if (!session.State.Available) return;
        if (ScreenEdits.Has(Shown, id))
        {
            tablet.Select(id);
            Announce($"{Called(id)} is on this page already.");
        }
        else Put(id, Shown.Pieces.Count);
    }

    private void Take(string id)
    {
        if (!ScreenEdits.Has(Shown, id)) return;
        local = "";
        string name = Called(id);
        session.Change(layout => ScreenEdits.Remove(layout, page, id));
        Announce($"Removed {name}. Undo brings it back.");
    }

    private void MoveBy(string id, int step)
    {
        int at = Shown.Pieces.ToList().FindIndex(piece => piece.Id == id);
        if (at >= 0) Put(id, Math.Clamp(at + step, 0, Shown.Pieces.Count - 1));
    }

    internal void Undo()
    {
        local = "";
        pageName = Shown.Name;
        session.Undo();
    }

    private void NamePiece(string id)
    {
        using var dialog = new EntryDialog("Name of the piece") { Icon = FindForm()?.Icon };
        var input = dialog.AddText("Name", Shown.Pieces.FirstOrDefault(piece => piece.Id == id)?.Name ?? "", Usual(id));
        dialog.AddNote("The tablet shows this name. Leave it empty for the usual one.");
        if (!dialog.Run(this, () => ScreenEdits.CheckPieceName(input.Text) is { } wrong ? new("Name", wrong) : null)) return;
        string name = input.Text;
        session.Change(layout => ScreenEdits.Rename(layout, page, id, name));
        tablet.Focus();
    }

    private string? AskPageName(string title, string value, int renamed)
    {
        using var dialog = new EntryDialog(title) { Icon = FindForm()?.Icon };
        var input = dialog.AddText("Name", value);
        return dialog.Run(this, () => ScreenEdits.CheckPageName(Current, input.Text, renamed) is { } wrong
            ? new("Name", wrong) : null) ? input.Text.Trim() : null;
    }

    private void AddPage()
    {
        if (AskPageName("Add a page", ScreenEdits.NextPageName(Current), -1) is not { } name) return;
        pageName = name;
        session.Change(layout => ScreenEdits.AddPage(layout, name));
    }

    private void NamePage(int index)
    {
        if (AskPageName("Name of the page", ScreenEdits.Page(Current, index).Name, index) is not { } name) return;
        pageName = name;
        session.Change(layout => ScreenEdits.RenamePage(layout, index, name));
    }

    // ---- Dragging

    private void Press(string id, bool fromTablet, Point at)
    {
        if (!session.State.Available) return;
        held = (id, fromTablet, at);
        dragging = false;
    }

    private void Drag(Point at)
    {
        if (held is not { } piece) return;
        if (!dragging)
        {
            var slack = SystemInformation.DragSize;
            if (Math.Abs(at.X - piece.At.X) <= slack.Width / 2 && Math.Abs(at.Y - piece.At.Y) <= slack.Height / 2) return;
            dragging = true;
            local = "";
            ghost ??= new PieceGhost();
            ghost.Carry(Called(piece.Id), ScreenWords.Glyph(piece.Id, Usual(piece.Id)), DeviceDpi);
            ghost.Location = Beside(at);
            ghost.Show(FindForm());
        }
        ghost!.Location = Beside(at);
        over = tablet.Hover(piece.Id, tablet.PointToClient(at), piece.FromTablet);
        ghost.Warn(piece.FromTablet && over is null);
    }

    private Point Beside(Point at) => new(at.X - ghost!.Width / 5, at.Y - ghost.Height / 2);

    private void Drop(Point at)
    {
        if (held is not { } piece) return;
        if (!dragging)
        {
            held = null;
            return;
        }
        Drag(at);
        var from = tablet.RectangleToClient(ghost!.Bounds);
        int? index = over;
        EndDrag();
        if (index is { } place) Put(piece.Id, place);
        else if (piece.FromTablet) Take(piece.Id);
        tablet.EndDrag(from);
    }

    private void EndDrag()
    {
        held = null;
        dragging = false;
        over = null;
        ghost?.Hide();
    }

    /// <summary>Leaves everything as it was.</summary>
    private void Cancel()
    {
        if (held is null) return;
        EndDrag();
        tablet.LetGo();
        tablet.EndDrag(null);
    }

    /// <summary>For the pictures of a check: a drag without a mouse.</summary>
    internal void Hold(string id, bool fromTablet, Point from, Point to)
    {
        Press(id, fromTablet, from);
        Drag(to);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.Escape)
        {
            if (dragging)
            {
                Cancel();
                return true;
            }
            if (tray.Searching)
            {
                tray.ClearSearch();
                return true;
            }
        }
        // The keys don't change a piece while the mouse holds one.
        if (dragging) return true;
        if (keyData == (Keys.Control | Keys.Z) && !tray.Typing)
        {
            Undo();
            return true;
        }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (tray is null || Width < 100 || Height < 100) return;
        int left = Math.Clamp(Width * 31 / 100, this.Px(250), this.Px(350)), gap = this.Px(12);
        tray.SetBounds(0, 0, left, Height);
        int x = left + gap, wide = Width - x, bar = this.Px(36);
        // In a narrow window the two buttons keep only their icons, so that the pages keep their names.
        compact = wide < this.Px(640);
        int button = this.Px(compact ? 44 : 128), back = this.Px(compact ? 44 : 92);
        turn.SetBounds(x + wide - button, 0, button, bar);
        undo.SetBounds(turn.Left - back - this.Px(6), 0, back, bar);
        undo.Text = compact ? "" : "Undo";
        NameButtons();
        strip.SetBounds(x, 0, Math.Max(this.Px(60), undo.Left - gap - x), bar);
        int foot = this.Px(36);
        message.SetBounds(x, Height - foot, wide, foot);
        tablet.SetBounds(x, bar + this.Px(4), wide, Math.Max(this.Px(40), Height - bar - foot - this.Px(6)));
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        Render();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            session.Dispose();
            ghost?.Dispose();
            tips.Dispose();
        }
        base.Dispose(disposing);
    }
}
