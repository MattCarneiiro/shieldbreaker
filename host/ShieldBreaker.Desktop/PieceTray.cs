using System.Drawing.Drawing2D;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>
/// The pieces that can go on the tablet, in groups, with a search field. The list is one of Windows, so the keyboard,
/// the wheel and screen readers work as anywhere else. Only the drawing is ours.
/// </summary>
internal sealed class PieceTray : Panel
{
    private readonly Label title = Ui.Title("Pieces", 13);
    private readonly Label note = Ui.Wrapping();
    private readonly TextBox search = new() { PlaceholderText = "Search pieces", AccessibleName = "Search pieces" };
    private readonly FieldFrame searchFrame;
    private readonly PieceRows rows;
    private readonly Glass shell;
    private IReadOnlyList<ScreenOption> options = [];
    private HashSet<string> placed = [], blocked = [];
    private Func<string, string?> describe = _ => null;
    private bool ready;
    private string shown = "";

    /// <summary>The owner chose a piece without dragging it.</summary>
    internal event Action<string>? Add;
    internal event Action<string>? Remove;
    internal event Action<string, Point>? Pressed;
    internal event Action<Point>? Moved;
    internal event Action<Point>? Released;
    internal event Action? Lost;

    internal PieceTray()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        shell = new Glass(this, Material.Shell);
        searchFrame = new FieldFrame(search) { Dock = DockStyle.None, TabIndex = 0 };
        rows = new PieceRows { TabIndex = 1, AccessibleName = "Pieces" };
        note.AutoSize = false;
        note.Anchor = AnchorStyles.None;
        note.ForeColor = Palette.InkSoft;
        note.Font = Typeface.Body(9);
        title.Anchor = AnchorStyles.None;
        Controls.AddRange([title, searchFrame, note, rows]);
        search.TextChanged += (_, _) => Build();
        search.KeyDown += (_, e) =>
        {
            if (e.KeyCode is not (Keys.Down or Keys.Enter)) return;
            e.SuppressKeyPress = true;
            int first = rows.FirstPiece();
            if (first < 0) return;
            if (e.KeyCode == Keys.Enter) Add?.Invoke(((PieceRow)rows.Items[first]).Option!.Id);
            else
            {
                rows.SelectedIndex = first;
                rows.Focus();
            }
        };
        rows.Chosen += id => Add?.Invoke(id);
        rows.Dropped += id => Remove?.Invoke(id);
        rows.Pressed += (id, at) => Pressed?.Invoke(id, at);
        rows.Moved += at => Moved?.Invoke(at);
        rows.Released += at => Released?.Invoke(at);
        rows.Lost += () => Lost?.Invoke();
        Disposed += (_, _) => shell.Dispose();
    }

    /// <summary>True while Escape still has something to clear.</summary>
    internal bool Searching => search.ContainsFocus && search.TextLength > 0;

    /// <summary>True while Ctrl+Z belongs to the text in the field.</summary>
    internal bool Typing => search.Focused && search.CanUndo;

    internal void ClearSearch() => search.Clear();

    internal void Tell(IReadOnlyList<ScreenOption> options, bool ready, ScreenPage page,
        IReadOnlyCollection<string> blocked, Func<string, string?> describe, bool available)
    {
        this.options = options;
        this.ready = ready;
        this.describe = describe;
        placed = [.. page.Pieces.Select(piece => piece.Id)];
        this.blocked = [.. blocked];
        rows.Enabled = search.Enabled = available;
        Build();
    }

    private void Build()
    {
        var items = new List<PieceRow>();
        foreach (var group in ScreenWords.Find(options, search.Text))
        {
            items.Add(new PieceRow(group.Key, null, false, false, "", false));
            items.AddRange(group.Select(option => new PieceRow(group.Key, option, placed.Contains(option.Id),
                blocked.Contains(option.Id), ScreenWords.Allows(option.Permissions, describe),
                ScreenWords.Risky(option.Permissions))));
        }
        string text = !rows.Enabled ? ""
            : !ready ? "Reading the programs of this PC..."
            : items.Count == 0 ? "No piece has this text." : "";
        if (note.Text != text)
        {
            note.Text = text;
            PerformLayout();
        }
        string next = string.Join('\n', items);
        if (next == shown) return;
        shown = next;
        rows.Fill(items);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (rows is null || Width < 20 || Height < 20) return;
        shell.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), 0, 0, this.Px(5)), new(Width, 0));
        int edge = this.Px(10), wide = Width - edge * 2;
        title.Location = new(edge, this.Px(4));
        searchFrame.SetBounds(edge, title.Bottom + this.Px(4), wide, searchFrame.Height);
        int top = searchFrame.Bottom + this.Px(4);
        note.Visible = note.Text.Length > 0;
        if (note.Visible)
        {
            note.SetBounds(edge, top, wide, note.GetPreferredSize(new Size(wide, 0)).Height);
            top = note.Bottom + this.Px(4);
        }
        rows.SetBounds(this.Px(3), top, Width - this.Px(6), Math.Max(this.Px(30), Height - top - this.Px(6)));
    }

    protected override void OnPaint(PaintEventArgs e) => shell.Draw(e.Graphics);

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        note.ForeColor = Palette.InkSoft;
        title.ForeColor = Palette.Ink;
    }
}

/// <summary>One line of the list: the name of a group, or a piece.</summary>
internal sealed record PieceRow(string Group, ScreenOption? Option, bool Placed, bool Blocked, string Words, bool Risk)
{
    /// <summary>What a screen reader says.</summary>
    public override string ToString() => Option is null ? $"{Group}, group"
        : $"{Option.Name}, {(Placed ? Blocked ? "on this page, blocked" : "on this page" : "not on this page")}. {Words}";
}

internal sealed class PieceRows : ListBox
{
    private const int MouseMoved = 0x0200;
    private readonly Font name = Typeface.Facet(10.25f), words = Typeface.Body(8.75f), head = Typeface.Body(9f);
    private readonly ToolTip tips = new();
    private string? pressed;
    private int hot = -1;

    internal event Action<string>? Chosen;
    internal event Action<string>? Dropped;
    internal event Action<string, Point>? Pressed;
    internal event Action<Point>? Moved;
    internal event Action<Point>? Released;
    internal event Action? Lost;

    internal PieceRows()
    {
        DrawMode = DrawMode.OwnerDrawVariable;
        BorderStyle = BorderStyle.None;
        IntegralHeight = false;
        BackColor = Palette.Shell;
        ForeColor = Palette.Ink;
        Disposed += (_, _) =>
        {
            name.Dispose();
            words.Dispose();
            head.Dispose();
            tips.Dispose();
        };
    }

    private PieceRow? Row(int index) => index >= 0 && index < Items.Count ? (PieceRow)Items[index] : null;

    private string? Current => Row(SelectedIndex)?.Option?.Id;

    internal int FirstPiece()
    {
        for (int i = 0; i < Items.Count; i++)
            if (Row(i)!.Option is not null) return i;
        return -1;
    }

    /// <summary>The list keeps its place and its choice while its lines change.</summary>
    internal void Fill(IReadOnlyList<PieceRow> items)
    {
        string? chosen = Current;
        int top = TopIndex, index = SelectedIndex;
        BeginUpdate();
        Items.Clear();
        Items.AddRange([.. items]);
        if (chosen is not null)
        {
            int again = items.ToList().FindIndex(row => row.Option?.Id == chosen);
            SelectedIndex = again >= 0 ? again : Math.Min(index, Items.Count - 1);
        }
        if (Items.Count > 0) TopIndex = Math.Min(top, Items.Count - 1);
        EndUpdate();
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        if (Row(e.Index) is not { } row) return;
        if (row.Option is null)
        {
            e.ItemHeight = this.Px(28);
            return;
        }
        int high = TextRenderer.MeasureText(row.Words, words, new Size(Room, int.MaxValue), Wrapped).Height;
        // A list of Windows takes no line higher than 255 pixels.
        e.ItemHeight = Math.Min(255, this.Px(8 + 20 + 8) + high);
    }

    private int Room => Math.Max(this.Px(80), ClientSize.Width - this.Px(46 + 8));

    // Text of Windows does not follow the offset of the buffer without this.
    private const TextFormatFlags Offset = TextFormatFlags.PreserveGraphicsTranslateTransform;
    private const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (Row(e.Index) is not { } row || e.Bounds.Height < 1) return;
        // One picture for each line, so that nothing flickers while the list scrolls.
        using var buffer = BufferedGraphicsManager.Current.Allocate(e.Graphics, e.Bounds);
        var canvas = buffer.Graphics;
        using (var back = new SolidBrush(Palette.Shell)) canvas.FillRectangle(back, e.Bounds);
        if (row.Option is null) DrawGroup(canvas, row.Group, e.Bounds);
        else DrawPiece(canvas, row, e);
        buffer.Render();
    }

    private void DrawGroup(Graphics canvas, string group, Rectangle bounds)
    {
        var room = Rectangle.FromLTRB(bounds.Left + this.Px(8), bounds.Top + this.Px(6), bounds.Right - this.Px(6), bounds.Bottom);
        TextRenderer.DrawText(canvas, group, head, room, Palette.InkSoft, Touch.Line | TextFormatFlags.NoPrefix | Offset);
        int text = TextRenderer.MeasureText(canvas, group, head, Size.Empty, TextFormatFlags.NoPadding).Width;
        using var line = new Pen(Palette.Edge);
        int y = room.Top + room.Height / 2;
        canvas.DrawLine(line, room.Left + text + this.Px(8), y, room.Right, y);
    }

    private void DrawPiece(Graphics canvas, PieceRow row, DrawItemEventArgs e)
    {
        var box = Rectangle.Inflate(e.Bounds, -this.Px(3), -this.Px(2));
        bool selected = (e.State & DrawItemState.Selected) != 0, over = e.Index == hot;
        using var path = Shard.Slanted(box, this.Px(4), this.Px(4), this.Px(5)).Path();
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        var fill = Palette.Contrast ? selected ? SystemColors.Highlight : Palette.Shell
            : selected ? Palette.Blend(Palette.ShellHigh, Palette.Light, .2f)
            : over && Enabled ? Palette.ShellHigh : Palette.Blend(Palette.Shell, Palette.ShellHigh, .45f);
        using (var brush = new SolidBrush(fill)) canvas.FillPath(brush, path);
        if (Palette.Contrast)
        {
            using var edge = new Pen(Palette.Edge);
            canvas.DrawPath(edge, path);
        }
        var ink = Palette.Contrast && selected ? SystemColors.HighlightText : Enabled ? Palette.Ink : Palette.InkFaint;
        var soft = Palette.Contrast ? ink : !Enabled ? Palette.InkFaint : row.Risk ? Palette.Heat : Palette.InkSoft;
        // A piece on the page has a seam of light and a check, and the text of a screen reader says it.
        if (row.Placed)
        {
            using var mark = new SolidBrush(Palette.Contrast ? ink : Palette.Light);
            canvas.FillRectangle(mark, box.Left + this.Px(3), box.Top + this.Px(8), this.Px(3), box.Height - this.Px(16));
        }
        int size = this.Px(22);
        Glyph.Draw(canvas, ScreenWords.Glyph(row.Option!.Id, row.Option.Name),
            new(box.Left + this.Px(12), box.Top + this.Px(8), size, size), ink);
        int left = box.Left + this.Px(43), right = box.Right - this.Px(6);
        var line = Rectangle.FromLTRB(left, box.Top + this.Px(5), right - (row.Placed ? this.Px(22) : 0), box.Top + this.Px(25));
        TextRenderer.DrawText(canvas, row.Option.Name, name, line, ink,
            Touch.Line | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | Offset);
        if (row.Placed)
            Glyph.Draw(canvas, row.Blocked ? "lock" : "check",
                new(right - this.Px(18), box.Top + this.Px(7), this.Px(16), this.Px(16)),
                Palette.Contrast ? ink : row.Blocked ? Palette.Heat : Palette.Light);
        TextRenderer.DrawText(canvas, row.Words, words,
            Rectangle.FromLTRB(left, box.Top + this.Px(26), box.Right - this.Px(4), box.Bottom), soft,
            Wrapped | TextFormatFlags.PreserveGraphicsClipping | Offset);
        if (selected && Focused)
        {
            using var ring = new Pen(Palette.Contrast ? ink : Palette.Ink, this.Px(2));
            canvas.DrawPath(ring, path);
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        pressed = Row(IndexFromPoint(e.Location))?.Option?.Id;
        if (pressed is not null) Pressed?.Invoke(pressed, PointToScreen(e.Location));
    }

    protected override void WndProc(ref Message message)
    {
        // While a piece is held, the list must not move its choice along with the pointer.
        if (message.Msg == MouseMoved && pressed is not null)
        {
            Moved?.Invoke(Cursor.Position);
            return;
        }
        base.WndProc(ref message);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        int index = IndexFromPoint(e.Location);
        var row = Row(index);
        Cursor = row?.Option is not null ? Cursors.Hand : Cursors.Default;
        if (index == hot) return;
        Repaint(hot);
        Repaint(hot = index);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        Repaint(hot);
        hot = -1;
    }

    private void Repaint(int index)
    {
        if (index >= 0 && index < Items.Count) Invalidate(GetItemRectangle(index));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        bool held = pressed is not null && e.Button == MouseButtons.Left;
        if (held) pressed = null;
        base.OnMouseUp(e);
        if (held) Released?.Invoke(PointToScreen(e.Location));
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        // Windows also takes the capture at the end of a normal click, before the release is seen.
        if (pressed is not null && IsHandleCreated)
            BeginInvoke(() =>
            {
                if (pressed is null || Capture) return;
                pressed = null;
                Lost?.Invoke();
            });
    }

    protected override void OnMouseDoubleClick(MouseEventArgs e)
    {
        base.OnMouseDoubleClick(e);
        if (e.Button == MouseButtons.Left && Row(IndexFromPoint(e.Location))?.Option is { } option) Chosen?.Invoke(option.Id);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (Current is not { } id) return;
        if (e.KeyCode == Keys.Enter) Chosen?.Invoke(id);
        else if (e.KeyCode == Keys.Delete) Dropped?.Invoke(id);
        else return;
        e.SuppressKeyPress = true;
    }

    // The arrows pass over the names of the groups.
    private int before = -1;

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        int index = SelectedIndex;
        if (Row(index) is { Option: null })
        {
            int next = index >= before ? index + 1 : index - 1;
            if (next < 0 || next >= Items.Count) next = index + 1;
            if (next < Items.Count)
            {
                before = index;
                SelectedIndex = next;
                return;
            }
        }
        before = index;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        // The height of a line follows its width, and Windows only asks when a line is added.
        if (IsHandleCreated && Items.Count > 0) Fill([.. Items.Cast<PieceRow>()]);
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        BackColor = Palette.Shell;
        ForeColor = Palette.Ink;
    }
}
