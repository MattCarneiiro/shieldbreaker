using System.Drawing.Drawing2D;

namespace ShieldBreaker.Desktop.Look;

/// <summary>What every piece of glass does with the mouse, a key and the focus.</summary>
internal static class Touch
{
    internal const TextFormatFlags Line = TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding;

    internal static int Px(this Control control, float length) => (int)MathF.Round(length * control.DeviceDpi / 96f);

    internal static void Bind(Control control, Glass glass, Func<Point, bool>? hits = null)
    {
        bool mouse = false;
        control.MouseEnter += (_, _) => glass.Hover(true);
        control.MouseLeave += (_, _) => glass.Hover(false);
        control.MouseDown += (_, e) =>
        {
            if (e.Button != MouseButtons.Left || hits?.Invoke(e.Location) == false) return;
            mouse = true;
            glass.Hold(e.Location);
        };
        control.MouseUp += (_, _) =>
        {
            mouse = false;
            glass.Release();
        };
        control.Click += (_, _) =>
        {
            // A click can open a dialog, and the mouse event would only follow when it closes.
            if (mouse) glass.Release();
            else glass.Tap();
        };
        control.GotFocus += (_, _) => control.Invalidate();
        control.LostFocus += (_, _) => control.Invalidate();
        control.Disposed += (_, _) => glass.Dispose();
    }
}

/// <summary>A button made of glass. While it can't be used it is shell.</summary>
internal sealed class ShardButton : Button
{
    private readonly Glass glass;
    private readonly string? glyph;

    /// <summary>The glyph is the name of an icon in design/shapes.json, or nothing.</summary>
    internal ShardButton(string text, string name, string? glyph = null, Tone tone = Tone.Live)
    {
        this.glyph = glyph;
        glass = new Glass(this, tone: tone, energy: .55f);
        // In the dark color mode, Windows itself draws a button of the standard style.
        FlatStyle = FlatStyle.Flat;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        BackColor = Color.Transparent;
        Font = Typeface.Facet(9.75f);
        AutoSize = true;
        Margin = new(3, 4, 3, 4);
        Text = text;
        AccessibleName = name;
        Touch.Bind(this, glass);
    }

    public override Size GetPreferredSize(Size proposed)
    {
        var text = TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        return new(Math.Max(this.Px(84), text.Width + this.Px(glyph is null ? 40 : 64)), this.Px(38));
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Shape();
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Shape();
    }

    private void Shape()
    {
        float lean = Height * .16f;
        glass.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), -lean, -lean, this.Px(5)), new(Width * .94f, -Height * .05f));
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        glass.Material = Enabled ? Material.Glass : Material.Shell;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        glass.Draw(e.Graphics);
        var ink = Enabled ? Palette.Ink : Palette.InkFaint;
        var flags = Touch.Line | (ShowKeyboardCues ? 0 : TextFormatFlags.HidePrefix);
        var room = new Rectangle(this.Px(12), 0, Width - this.Px(24), Height);
        if (glyph is not null)
        {
            int size = this.Px(18), text = TextRenderer.MeasureText(Text, Font, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding).Width;
            int start = Math.Max(room.Left, (Width - size - this.Px(8) - text) / 2);
            Glyph.Draw(e.Graphics, glyph, new(start, (Height - size) / 2f, size, size), ink);
            room = Rectangle.FromLTRB(start + size + this.Px(8), 0, room.Right, Height);
        }
        else flags |= TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(e.Graphics, Text, Font, room, ink, flags);
        if (Focused && ShowFocusCues) glass.DrawFocus(e.Graphics);
    }
}

/// <summary>One of several places in a window. The arrow keys move between them.</summary>
internal sealed class ShardTab : RadioButton
{
    private readonly Glass glass;
    private readonly string glyph;

    internal ShardTab(string text, string glyph)
    {
        this.glyph = glyph;
        glass = new Glass(this, energy: .2f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        BackColor = Color.Transparent;
        Text = AccessibleName = text;
        AccessibleRole = AccessibleRole.PageTab;
        Font = Typeface.Facet(9.75f);
        Dock = DockStyle.Top;
        Height = 46;
        Touch.Bind(this, glass);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        glass.Shape(Shard.Slanted(new(0, 1, Width - 1, Height - 3), 0, Height * .16f, this.Px(5)), new(Width, 0));
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        glass.Energy = Checked ? .7f : .2f;
        base.OnCheckedChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        glass.Draw(e.Graphics);
        int size = this.Px(20), left = this.Px(14);
        var ink = Checked ? Palette.Ink : Palette.InkSoft;
        if (Checked && Palette.Contrast)
        {
            using var fill = new SolidBrush(Rows.Selected);
            using var path = Shard.Slanted(new(0, 1, Width - 1, Height - 3), 0, Height * .16f, this.Px(5)).Path();
            e.Graphics.FillPath(fill, path);
            ink = Rows.SelectedInk;
        }
        Glyph.Draw(e.Graphics, glyph, new(left, (Height - size) / 2f, size, size), Checked && !Palette.Contrast ? Palette.Light : ink);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(left + size + this.Px(10), 0,
            Width - left - size - this.Px(20), Height), ink, Touch.Line | TextFormatFlags.NoPrefix);
        // A line as well as the brightness says which one is open.
        if (Checked)
            using (var line = new SolidBrush(Palette.Light))
                e.Graphics.FillRectangle(line, 0, Height * .25f, this.Px(3), Height * .5f);
        if (Focused && ShowFocusCues) glass.DrawFocus(e.Graphics);
    }
}

/// <summary>
/// One permission with its switch. Only the switch and the space bar change it, so that a click on the text can't
/// allow something by accident.
/// </summary>
internal sealed class ShardSwitch : CheckBox
{
    private readonly Glass on;
    private readonly Glass off;
    private readonly string note;
    private readonly string id;
    private readonly Font body = Typeface.Body(10.25f), small = Typeface.Body(9f), code = Typeface.Mono(8.75f);
    private IDisposable? sliding;
    private float knob;

    internal ShardSwitch(string text, string note, string id)
    {
        this.note = note;
        this.id = id;
        on = new Glass(this, energy: .85f);
        off = new Glass(this, Material.Sunken);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        BackColor = Color.Transparent;
        AutoSize = false;
        UseMnemonic = false;
        Text = text;
        AccessibleName = text;
        AccessibleDescription = $"{note} {id}".Trim();
        Touch.Bind(this, on, OnSwitch);
        Disposed += (_, _) =>
        {
            sliding?.Dispose();
            off.Dispose();
            body.Dispose();
            small.Dispose();
            code.Dispose();
        };
    }

    private const TextFormatFlags Wrapped = TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;

    /// <summary>The height for this width. A permission is never cut, so a long text takes more lines.</summary>
    internal int RowFor(int width) => Measure(width).Text + (note.Length > 0 ? Measure(width).Note + this.Px(1) : 0) + this.Px(22);

    // The ID is what the documentation and the log use. It gives way to the text.
    private (int Room, int Id, int Text, int Note) Measure(int width)
    {
        int room = width - this.Px(16 + 66 + 14);
        int code = TextRenderer.MeasureText(id, this.code, Size.Empty, TextFormatFlags.NoPadding).Width + 2;
        int text = TextRenderer.MeasureText(Text, body, Size.Empty, Wrapped & ~TextFormatFlags.WordBreak).Width;
        if (text + code + this.Px(14) > room) code = 0;
        else room -= code + this.Px(14);
        int High(string value, Font font) =>
            TextRenderer.MeasureText(value, font, new Size(Math.Max(this.Px(60), room), int.MaxValue), Wrapped).Height;
        return (room, code, High(Text, body), note.Length > 0 ? High(note, small) : 0);
    }

    private RectangleF Track => new(Width - this.Px(66), (Height - this.Px(24)) / 2f, this.Px(50), this.Px(24));

    private bool OnSwitch(Point at) => RectangleF.Inflate(Track, this.Px(8), this.Px(10)).Contains(at);

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        var track = Track;
        var shape = Shard.Slanted(track, -this.Px(5), -this.Px(5), this.Px(6));
        on.Shape(shape, new(track.Right, track.Top));
        off.Shape(shape, new(track.Right, track.Top));
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || OnSwitch(e.Location)) base.OnMouseDown(e);
        else Focus();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = OnSwitch(e.Location) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        sliding?.Dispose();
        float from = knob, to = Checked ? 1 : 0;
        if (Visible && IsHandleCreated && Motion.Allowed)
            sliding = Motion.Run(180, t => { knob = from + (to - from) * t; Invalidate(); });
        else knob = to;
        base.OnCheckedChanged(e);
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var canvas = e.Graphics;
        var (room, code, high, below) = Measure(Width);
        int left = this.Px(16), gap = below > 0 ? this.Px(1) : 0, top = (Height - high - gap - below) / 2;
        if (code > 0)
            TextRenderer.DrawText(canvas, id, this.code, new Rectangle(left + room + this.Px(14), 0, code, Height), Palette.InkSoft, Touch.Line);
        TextRenderer.DrawText(canvas, Text, body, new Rectangle(left, top, room, high), Enabled ? Palette.Ink : Palette.InkFaint, Wrapped);
        if (below > 0)
            TextRenderer.DrawText(canvas, note, small, new Rectangle(left, top + high + gap, room, below), Palette.Heat, Wrapped);
        (Checked && Enabled ? on : off).Draw(canvas);
        var track = Track;
        float size = this.Px(20), at = track.Left + this.Px(4) + (track.Width - size - this.Px(8)) * knob;
        using var path = Shard.Slanted(new(at, track.Top + this.Px(4), size, track.Height - this.Px(8)),
            -this.Px(4), -this.Px(4), this.Px(3)).Path();
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        if (Checked && Enabled && !Palette.Contrast)
        {
            using var lit = new LinearGradientBrush(new PointF(at - 1, track.Top), new PointF(at + size, track.Bottom), Palette.Core, Palette.Light);
            canvas.FillPath(lit, path);
        }
        else
        {
            using var plain = new SolidBrush(Checked ? Palette.Light : Palette.InkFaint);
            canvas.FillPath(plain, path);
        }
        if (Focused && ShowFocusCues)
        {
            using var pen = new Pen(Palette.Ink, this.Px(2));
            using var ring = Shard.Slanted(RectangleF.Inflate(track, this.Px(5), this.Px(5)), -this.Px(6), -this.Px(6), this.Px(8)).Path();
            canvas.DrawPath(pen, ring);
        }
    }
}

/// <summary>A sunken frame around a field of Windows. Its edge lights up with the focus.</summary>
internal sealed class FieldFrame : Panel
{
    private readonly Glass sunken;
    private readonly Control input;

    internal FieldFrame(Control input, bool fills = false)
    {
        this.input = input;
        sunken = new Glass(this, Material.Sunken);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw |
            ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        Dock = DockStyle.Fill;
        Margin = new(3, 4, 3, 4);
        Padding = new(10, 8, 10, 8);
        input.BackColor = Palette.Canvas;
        input.ForeColor = Palette.Ink;
        if (input is TextBoxBase text) text.BorderStyle = BorderStyle.None;
        input.Dock = fills ? DockStyle.Fill : DockStyle.Top;
        input.GotFocus += (_, _) => Invalidate();
        input.LostFocus += (_, _) => Invalidate();
        Controls.Add(input);
        Disposed += (_, _) => sunken.Dispose();
    }

    public override Size GetPreferredSize(Size proposed) => new(this.Px(60), input.Height + Padding.Vertical);

    protected override void OnFontChanged(EventArgs e)
    {
        base.OnFontChanged(e);
        MinimumSize = new(0, input.Height + Padding.Vertical);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        if (input.Dock == DockStyle.Top) Height = input.Height + Padding.Vertical;
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        input.BackColor = Palette.Canvas;
        input.ForeColor = Palette.Ink;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        sunken.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), 0, 0, this.Px(5)), new(Width, 0));
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        sunken.Draw(e.Graphics);
        if (!input.Focused) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Shard.Slanted(new(2, 2, Width - 5, Height - 5), 0, 0, this.Px(4)).Path();
        using var pen = new Pen(Palette.Light, this.Px(2));
        e.Graphics.DrawPath(pen, path);
    }
}

/// <summary>A choice from a short list.</summary>
internal sealed class ShardChoice : ComboBox
{
    private readonly Glass glass;

    internal ShardChoice()
    {
        glass = new Glass(this, energy: .35f);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        DropDownStyle = ComboBoxStyle.DropDownList;
        DrawMode = DrawMode.OwnerDrawFixed;
        FlatStyle = FlatStyle.Flat;
        BackColor = Palette.Shell;
        ForeColor = Palette.Ink;
        Margin = new(3, 4, 3, 4);
        Touch.Bind(this, glass);
    }

    // As high as a text field. Windows does not scale this height itself.
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        ItemHeight = this.Px(28);
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        ItemHeight = this.Px(28);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        glass.Shape(Shard.Slanted(new(0, 0, Width - 1, Height - 1), 0, 0, this.Px(5)), new(Width * .95f, 0));
        Invalidate();
    }

    protected override void OnSelectedIndexChanged(EventArgs e)
    {
        base.OnSelectedIndexChanged(e);
        Invalidate();
    }

    protected override void OnPaintBackground(PaintEventArgs e)
    {
        // This control can't be transparent, so it borrows what is behind it.
        if (Parent is null) return;
        var state = e.Graphics.Save();
        e.Graphics.TranslateTransform(-Left, -Top);
        using (var behind = new PaintEventArgs(e.Graphics, Bounds)) InvokePaintBackground(Parent, behind);
        e.Graphics.Restore(state);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        glass.Draw(e.Graphics);
        int size = this.Px(14);
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(this.Px(12), 0, Width - this.Px(44), Height), Palette.Ink,
            Touch.Line | TextFormatFlags.NoPrefix);
        Glyph.Draw(e.Graphics, "down", new(Width - size - this.Px(12), (Height - size) / 2f, size, size), Palette.InkSoft);
        if (Focused) glass.DrawFocus(e.Graphics);
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using (var back = new SolidBrush(selected ? Rows.Selected : Palette.Shell)) e.Graphics.FillRectangle(back, e.Bounds);
        var room = Rectangle.FromLTRB(e.Bounds.Left + this.Px(12), e.Bounds.Top, e.Bounds.Right - this.Px(6), e.Bounds.Bottom);
        TextRenderer.DrawText(e.Graphics, GetItemText(Items[e.Index]), Font, room, selected ? Rows.SelectedInk : Palette.Ink,
            Touch.Line | TextFormatFlags.NoPrefix);
    }
}

internal static class Rows
{
    internal static Color Selected => Palette.Contrast ? SystemColors.Highlight : Palette.Blend(Palette.Shell, Palette.Light, .2f);
    internal static Color SelectedInk => Palette.Contrast ? SystemColors.HighlightText : Palette.Ink;
}

/// <summary>A list with columns whose widths share the space of the list.</summary>
internal sealed class ShardList : ListView
{
    private readonly int[] shares;
    private readonly int state;
    private readonly Font strong = Typeface.Facet(9.75f), head = Typeface.Body(9f);
    private readonly ImageList height = new();
    private bool sizing;
    private int sized;

    /// <summary>The state column holds what is wrong with an entry, so its text is in the color of a warning.</summary>
    internal ShardList((string Title, int Share)[] columns)
    {
        shares = [.. columns.Select(column => column.Share)];
        state = Array.FindIndex(columns, column => column.Title == "State");
        DoubleBuffered = true;
        OwnerDraw = true;
        View = View.Details;
        FullRowSelect = true;
        MultiSelect = false;
        HideSelection = false;
        ShowItemToolTips = true;
        HeaderStyle = ColumnHeaderStyle.Nonclickable;
        BorderStyle = BorderStyle.None;
        BackColor = Palette.Canvas;
        ForeColor = Palette.Ink;
        foreach (var (title, _) in columns) Columns.Add(title);
        Disposed += (_, _) =>
        {
            height.Dispose();
            strong.Dispose();
            head.Dispose();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        SizeRows();
        SizeColumns();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        SizeRows();
        SizeColumns();
    }

    // Windows takes the height of the rows from the pictures of a list.
    private void SizeRows()
    {
        SmallImageList = null;
        height.ImageSize = new(1, this.Px(34));
        SmallImageList = height;
    }

    protected override void WndProc(ref Message message)
    {
        const int paint = 0x000F, print = 0x0318;
        base.WndProc(ref message);
        if (message.Msg is not (paint or print)) return;
        // Windows draws the borders of the columns down to the end of the list. The entries have none.
        int end = Items.Count > 0 ? GetItemRect(Items.Count - 1).Bottom : HeadHeight();
        if (end >= ClientSize.Height) return;
        using var canvas = message.Msg == print ? Graphics.FromHdc(message.WParam) : Graphics.FromHwnd(Handle);
        using var back = new SolidBrush(Palette.Canvas);
        var free = new Rectangle(0, end, ClientSize.Width, ClientSize.Height - end);
        canvas.FillRectangle(back, free);
        if (Items.Count == 0)
            TextRenderer.DrawText(canvas, "Nothing here yet.", Font, free, Palette.InkSoft, Touch.Line | TextFormatFlags.HorizontalCenter);
    }

    private int HeadHeight()
    {
        const int getHeader = 0x101F;
        return GetWindowRect(SendMessage(Handle, getHeader, 0, 0), out var box) ? box.Bottom - box.Top : 0;
    }

    private readonly record struct Edges(int Left, int Top, int Right, int Bottom);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr window, int message, IntPtr first, IntPtr second);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Edges box);

    // A list that was hidden gets its size without the event of the client area.
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        SizeColumns();
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        SizeColumns();
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) SizeColumns();
    }

    private void SizeColumns()
    {
        if (sizing || !IsHandleCreated || Columns.Count == 0 || ClientSize.Width == sized) return;
        sizing = true;
        sized = ClientSize.Width;
        int room = ClientSize.Width, total = shares.Sum(), used = 0;
        for (int i = 0; i < shares.Length; i++)
        {
            int width = i == shares.Length - 1 ? room - used : room * shares[i] / total;
            Columns[i].Width = Math.Max(1, width);
            used += width;
        }
        sizing = false;
        Invalidate();
    }

    protected override void OnColumnWidthChanging(ColumnWidthChangingEventArgs e)
    {
        base.OnColumnWidthChanging(e);
        if (sizing) return;
        e.Cancel = true;
        e.NewWidth = Columns[e.ColumnIndex].Width;
    }

    protected override void OnDrawColumnHeader(DrawListViewColumnHeaderEventArgs e)
    {
        using (var back = new SolidBrush(Palette.Shell)) e.Graphics.FillRectangle(back, e.Bounds);
        TextRenderer.DrawText(e.Graphics, e.Header?.Text, head, Room(e.Bounds), Palette.InkSoft, Touch.Line);
        using var line = new Pen(Palette.Edge);
        e.Graphics.DrawLine(line, e.Bounds.Left, e.Bounds.Bottom - 1, e.Bounds.Right, e.Bounds.Bottom - 1);
    }

    protected override void OnDrawItem(DrawListViewItemEventArgs e) => e.DrawDefault = false;

    protected override void OnDrawSubItem(DrawListViewSubItemEventArgs e)
    {
        if (e.Item is null) return;
        bool selected = e.Item.Selected;
        using (var back = new SolidBrush(selected ? Rows.Selected : Palette.Canvas)) e.Graphics.FillRectangle(back, e.Bounds);
        bool first = e.ColumnIndex == 0;
        string text = e.SubItem?.Text ?? "";
        var color = selected ? Rows.SelectedInk
            : e.ColumnIndex == state && text is not ("" or "Empty") ? Palette.Heat
            : first ? Palette.Ink : Palette.InkSoft;
        TextRenderer.DrawText(e.Graphics, text, first ? strong : Font, Room(e.Bounds), color, Touch.Line | TextFormatFlags.NoPrefix);
        if (first && selected)
            using (var mark = new SolidBrush(Palette.Light))
                e.Graphics.FillRectangle(mark, e.Bounds.Left, e.Bounds.Top + this.Px(6), this.Px(3), e.Bounds.Height - this.Px(12));
        if (first && e.Item.Focused && Focused && ShowFocusCues)
        {
            var row = Rectangle.FromLTRB(0, e.Bounds.Top, ClientSize.Width, e.Bounds.Bottom);
            using var ring = new Pen(Palette.Ink);
            e.Graphics.DrawRectangle(ring, row.Left, row.Top, row.Width - 1, row.Height - 1);
        }
    }

    private Rectangle Room(Rectangle cell) =>
        Rectangle.FromLTRB(cell.Left + this.Px(12), cell.Top, cell.Right - this.Px(4), cell.Bottom);
}
