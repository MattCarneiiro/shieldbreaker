using System.Drawing.Drawing2D;
using System.Windows.Forms.Automation;
using ShieldBreaker.Desktop.Look;
using ShieldBreaker.Host;
using ShieldBreaker.Host.Desktop;

namespace ShieldBreaker.Desktop;

/// <summary>A piece as the tablet shows it.</summary>
internal sealed record PieceView(string Id, string Name, string Glyph, bool Blocked);

/// <summary>Everything that the drawn tablet shows. Reason is why it takes no change, and then it is dimmed.</summary>
internal sealed record TabletContent(IReadOnlyList<PieceView> Pieces, IReadOnlyList<string> Pages, int Page,
    bool Available, bool Connected, bool Landscape, string Reason, IReadOnlyList<ScreenStart> Starts)
{
    internal static TabletContent None { get; } = new([], [ScreenEdits.FirstPage], 0, false, false, false, "", []);
}

/// <summary>
/// The SHIELD Tablet with its 1200 by 1920 screen, and the page as the tablet arranges it. Pieces are held and moved
/// here, and the other ones make room.
/// </summary>
internal sealed class TabletView : Control
{
    // The screen in dp, and the body around it.
    private const float Short = 600, Long = 960, Side = 24, End = 58, Gap = 4, Margin_ = 6;
    private const int Slide = 150;

    private sealed class Held(Glass glass) : IDisposable
    {
        internal readonly Glass Glass = glass;
        internal RectangleF From, To, Now;
        internal (Size, float, float, bool, bool) Shaped;
        internal float Lean;

        public void Dispose() => Glass.Dispose();
    }

    private readonly Dictionary<string, Held> tiles = new(StringComparer.Ordinal);
    private readonly Font[] names = [Typeface.Facet(8.25f), Typeface.Facet(10f), Typeface.Facet(14f)];
    private readonly Font small = Typeface.Body(8.75f), say = Typeface.Facet(12f);
    private readonly ShardButton[] starts;
    private TabletContent content = TabletContent.None;
    private Rectangle device, screen, area;
    private Bitmap? body;
    private IDisposable? sliding;
    private string? dragged, selected, hovered, pressed, under;
    private int? target;
    private bool fromTablet;
    private Point pressedAt;

    internal event Action<string, Point>? Pressed;
    internal event Action<Point>? Moved;
    internal event Action<Point>? Released;
    internal event Action? Lost;
    internal event Action<string>? Remove;
    internal event Action<string, int>? Step;
    internal event Action<string>? Rename;
    internal event Action<string>? Allow;
    internal event Action<ScreenStart>? Start;

    internal TabletView()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
        BackColor = Color.Transparent;
        TabStop = true;
        AccessibleName = "Tablet";
        starts = [.. new[] { "Code", "Music", "This PC" }.Select((name, i) =>
        {
            var button = new ShardButton(name, $"Start with {name}", new[] { "code", "volume", "pc" }[i])
            {
                Visible = false, AutoSize = false, TabIndex = i
            };
            button.Click += (_, _) =>
            {
                if (content.Starts.FirstOrDefault(start => start.Name == name) is { } start) Start?.Invoke(start);
            };
            return button;
        })];
        Controls.AddRange(starts);
        Disposed += (_, _) =>
        {
            sliding?.Dispose();
            body?.Dispose();
            foreach (var tile in tiles.Values) tile.Dispose();
            foreach (var font in names) font.Dispose();
            small.Dispose();
            say.Dispose();
        };
    }

    internal string? Selected => selected;

    internal void Select(string? id)
    {
        if (selected == id) return;
        selected = id;
        Invalidate();
        int child = Index(id);
        if (child >= 0 && Focused) AccessibilityNotifyClients(AccessibleEvents.Focus, child);
    }

    internal void Show(TabletContent next)
    {
        bool turned = next.Landscape != content.Landscape, page = next.Page != content.Page;
        content = next;
        if (selected is not null && Index(selected) < 0) selected = null;
        // Another page or a turn is a new picture, not a move.
        Arrange(animate: !turned && !page);
    }

    private int Index(string? id)
    {
        for (int i = 0; i < content.Pieces.Count; i++)
            if (content.Pieces[i].Id == id) return i;
        return -1;
    }

    // ---- Dragging

    /// <summary>
    /// The held piece is at this point. Returns the index that it would take, or null outside the tablet. A piece from
    /// the tablet that leaves it makes the others close up.
    /// </summary>
    internal int? Hover(string id, Point at, bool ownPiece)
    {
        int? next = null;
        if (content.Available && RectangleF.Inflate(device, this.Px(12), this.Px(12)).Contains(at))
        {
            string[] others = [.. content.Pieces.Select(piece => piece.Id).Where(piece => piece != id)];
            next = ScreenTiles.Place(others, id, dragged == id ? target : null, (at.X - area.X) / Unit,
                (at.Y - area.Y) / Unit, area.Width / Unit, area.Height / Unit, content.Landscape, Tabs, Gap);
        }
        if (dragged == id && target == next && fromTablet == ownPiece) return next;
        (dragged, target, fromTablet) = (id, next, ownPiece);
        Arrange(animate: true);
        return next;
    }

    /// <summary>Ends a drag. The dropped piece slides to its place from where it was let go.</summary>
    internal void EndDrag(Rectangle? from)
    {
        if (dragged is null) return;
        if (from is { } box && tiles.TryGetValue(dragged, out var held)) held.Now = box;
        dragged = null;
        target = null;
        Arrange(animate: true);
    }

    // ---- Geometry

    /// <summary>Pixels for one dp of the drawn tablet.</summary>
    private float Unit { get; set; } = 1;

    private void Measure()
    {
        float wide = content.Landscape ? Long + End * 2 : Short + Side * 2;
        float high = content.Landscape ? Short + Side * 2 : Long + End * 2;
        int margin = this.Px(Margin_);
        Unit = Math.Max(.05f, Math.Min((Width - margin * 2) / wide, (Height - margin * 2) / high));
        var size = new Size((int)(wide * Unit), (int)(high * Unit));
        device = new(new((Width - size.Width) / 2, (Height - size.Height) / 2), size);
        screen = Rectangle.Inflate(device, -(int)((content.Landscape ? End : Side) * Unit),
            -(int)((content.Landscape ? Side : End) * Unit));
        int top = screen.Top + TopLine + (Tabs ? PageLine : 0), pad = Math.Max(2, (int)(8 * Unit));
        area = Rectangle.FromLTRB(screen.Left + pad, top + pad / 2, screen.Right - pad, screen.Bottom - pad);
    }

    /// <summary>Several pages take a row of names from the pieces.</summary>
    private bool Tabs => content.Pages.Count > 1;

    private int TopLine => Math.Max(this.Px(24), (int)(48 * Unit));
    private int PageLine => Math.Max(this.Px(22), (int)(44 * Unit));

    /// <summary>The pieces in the order that shows now. The held one stands where it would go.</summary>
    private List<PieceView> Order()
    {
        var order = content.Pieces.ToList();
        if (dragged is null || target is null && !fromTablet) return order;
        int old = order.FindIndex(piece => piece.Id == dragged);
        var held = old >= 0 ? order[old] : new PieceView(dragged, "", "plus", false);
        if (old >= 0) order.RemoveAt(old);
        if (target is { } at && order.Count < ScreenLayout.MostPieces) order.Insert(Math.Min(at, order.Count), held);
        return order;
    }

    private void Arrange(bool animate)
    {
        if (Width < 40 || Height < 40) return;
        sliding?.Dispose();
        var was = device;
        Measure();
        animate &= was == device && Visible && IsHandleCreated && Motion.Allowed;
        var order = Order();
        var page = ScreenTiles.Arrange([.. order.Select(piece => piece.Id)], area.Width / Unit, area.Height / Unit,
            content.Landscape, Tabs, Gap);
        var keep = new HashSet<string>(order.Select(piece => piece.Id), StringComparer.Ordinal);
        foreach (string gone in tiles.Keys.Where(id => !keep.Contains(id) && id != dragged).ToArray())
        {
            tiles[gone].Dispose();
            tiles.Remove(gone);
        }
        for (int i = 0; i < order.Count; i++)
        {
            var piece = order[i];
            var tile = page[i];
            var to = new RectangleF(area.X + tile.X * Unit, area.Y + tile.Y * Unit, tile.Width * Unit, tile.Height * Unit);
            if (!tiles.TryGetValue(piece.Id, out var held))
                tiles[piece.Id] = held = new(new Glass(this, energy: .3f)) { Now = to };
            (held.From, held.To) = (animate ? held.Now : to, to);
            held.Now = held.From;
            Shape(piece, held);
        }
        Place();
        Invalidate();
        if (!animate || tiles.Values.All(tile => tile.From == tile.To)) return;
        sliding = Motion.Run(Slide, t =>
        {
            var dirty = RectangleF.Empty;
            foreach (var tile in tiles.Values)
            {
                if (tile.From == tile.To) continue;
                var before = tile.Now;
                tile.Now = new(Between(tile.From.X, tile.To.X, t), Between(tile.From.Y, tile.To.Y, t),
                    Between(tile.From.Width, tile.To.Width, t), Between(tile.From.Height, tile.To.Height, t));
                var both = RectangleF.Union(before, tile.Now);
                dirty = dirty.IsEmpty ? both : RectangleF.Union(dirty, both);
            }
            if (!dirty.IsEmpty) Invalidate(Rectangle.Ceiling(RectangleF.Inflate(dirty, this.Px(16), this.Px(8))));
        });
    }

    private static float Between(float from, float to, float t) => from + (to - from) * t;

    /// <summary>The same slanted seams as the grid of the app: they lean away from the middle.</summary>
    private float Lean(float x, float height)
    {
        if (x <= area.Left + 1 || x >= area.Right - 1) return 0;
        float slope = Math.Clamp((x - (area.Left + area.Width / 2f)) / (260 * Unit) * .6f, -.17f, .17f);
        return slope * height;
    }

    // The glass keeps its picture while the size stays, so a drag only draws pictures again.
    private void Shape(PieceView piece, Held held)
    {
        var box = held.To;
        float left = Lean(box.Left, box.Height), right = Lean(box.Right, box.Height);
        var key = (Size.Round(box.Size), left, right, piece.Blocked, Palette.Contrast);
        held.Lean = (Math.Abs(left) - Math.Abs(right)) / 4;
        if (held.Shaped == key) return;
        held.Shaped = key;
        held.Glass.Material = piece.Blocked || !content.Available ? Material.Shell : Material.Glass;
        float a = Math.Abs(left) / 2, b = Math.Abs(right) / 2;
        float radius = this.Px(content.Pieces.Count > 8 ? 4 : 6);
        held.Glass.Shape(Shard.Slanted(new(0, 0, box.Width + a + b - 1, box.Height - 1), left, -right, radius),
            new(box.Width * .7f, -this.Px(40)));
    }

    private void Place()
    {
        bool empty = content.Available && content.Pieces.Count == 0 && dragged is null;
        var offered = starts.Where((_, i) => empty && content.Starts.Any(start => start.Name == starts[i].Text)).ToArray();
        int high = this.Px(36), gap = this.Px(8);
        int[] widths = [.. offered.Select(button => button.GetPreferredSize(Size.Empty).Width)];
        bool row = widths.Sum() + gap * widths.Length <= screen.Width - gap * 2;
        int x = screen.Left + (screen.Width - widths.Sum() - gap * Math.Max(0, widths.Length - 1)) / 2;
        int y = screen.Top + screen.Height / 2 + this.Px(row ? 28 : 16);
        int stacked = Math.Min(screen.Width - this.Px(24), widths.DefaultIfEmpty(0).Max() + this.Px(24));
        for (int i = 0; i < offered.Length; i++)
        {
            if (row) offered[i].SetBounds(x, y, widths[i], high);
            else offered[i].SetBounds(screen.Left + (screen.Width - stacked) / 2, y + i * (high + gap / 2), stacked, high);
            x += widths[i] + gap;
        }
        foreach (var button in starts) button.Visible = offered.Contains(button);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        Arrange(animate: false);
    }

    protected override void OnSystemColorsChanged(EventArgs e)
    {
        base.OnSystemColorsChanged(e);
        body?.Dispose();
        body = null;
        Arrange(animate: false);
    }

    // ---- Drawing

    private const TextFormatFlags Flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding |
        TextFormatFlags.EndEllipsis | TextFormatFlags.PreserveGraphicsClipping;
    // With WordBreak, one line shows only the words that fit and no ellipsis.
    private static TextFormatFlags Wrap(bool wrap) => wrap ? TextFormatFlags.WordBreak : TextFormatFlags.SingleLine;

    private const TextFormatFlags Centered = Flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter |
        TextFormatFlags.HorizontalCenter;

    protected override void OnPaint(PaintEventArgs e)
    {
        if (screen.Width < 10 || screen.Height < 10) return;
        var canvas = e.Graphics;
        if (body is null || body.Size != Size || bodyOf != device)
        {
            body?.Dispose();
            body = Body();
        }
        canvas.DrawImage(body, 0, 0, body.Width, body.Height);
        DrawLines(canvas);
        var held = dragged;
        foreach (var piece in Order())
        {
            if (!tiles.TryGetValue(piece.Id, out var tile)) continue;
            if (!e.ClipRectangle.IntersectsWith(Rectangle.Ceiling(RectangleF.Inflate(tile.Now, this.Px(16), 2)))) continue;
            if (piece.Id == held) DrawPlace(canvas, tile.Now);
            else DrawPiece(canvas, piece, tile);
        }
        if (content.Pieces.Count == 0 && dragged is null || !content.Available) DrawNotice(canvas);
    }

    private Rectangle bodyOf;

    /// <summary>The body with the two speakers at the short sides. It only changes with the size.</summary>
    private Bitmap Body()
    {
        bodyOf = device;
        var picture = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
        using var canvas = Graphics.FromImage(picture);
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        float u = Unit;
        using (var path = Shard.Of(26 * u, new(device.Left, device.Top), new(device.Right, device.Top),
            new(device.Right, device.Bottom), new(device.Left, device.Bottom)).Path())
        {
            using var fill = new SolidBrush(Palette.Contrast ? SystemColors.Window : Color.FromArgb(5, 7, 6));
            canvas.FillPath(fill, path);
            using var edge = new Pen(Palette.Contrast ? Palette.Ink : Palette.Edge, Math.Max(1, 2.5f * u));
            canvas.DrawPath(edge, path);
        }
        using (var glass = new SolidBrush(Palette.Canvas)) canvas.FillRectangle(glass, screen);
        using (var rim = new Pen(Palette.Contrast ? Palette.Edge : Color.FromArgb(70, Palette.Edge)))
            canvas.DrawRectangle(rim, screen.Left - 1, screen.Top - 1, screen.Width + 1, screen.Height + 1);
        using var slot = new SolidBrush(Palette.Contrast ? Palette.Edge : Color.FromArgb(52, 60, 56));
        for (int end = 0; end < 2; end++)
            for (int i = -5; i <= 5; i++)
            {
                float across = i * 17 * u, along = End * u / 2;
                if (content.Landscape)
                    canvas.FillRectangle(slot, (end == 0 ? device.Left + along : device.Right - along) - 9 * u,
                        device.Top + device.Height / 2f + across, 18 * u, Math.Max(1, 5 * u));
                else
                    canvas.FillRectangle(slot, device.Left + device.Width / 2f + across,
                        (end == 0 ? device.Top + along : device.Bottom - along) - 9 * u, Math.Max(1, 5 * u), 18 * u);
            }
        return picture;
    }

    private void DrawLines(Graphics canvas)
    {
        int pad = Math.Max(this.Px(8), (int)(16 * Unit)), dot = this.Px(7);
        var line = new Rectangle(screen.Left + pad, screen.Top, screen.Width - pad * 2, TopLine);
        using (var brush = new SolidBrush(content.Connected ? Palette.Light : Palette.InkFaint))
            canvas.FillRectangle(brush, line.Left, line.Top + (line.Height - dot) / 2, dot, dot);
        TextRenderer.DrawText(canvas, content.Connected ? "Connected" : "Disconnected", small,
            Rectangle.FromLTRB(line.Left + dot + this.Px(6), line.Top, line.Right, line.Bottom), Palette.InkSoft,
            Flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        if (line.Width > this.Px(190))
            TextRenderer.DrawText(canvas, "Settings", small, line, Palette.InkFaint,
                Flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter | TextFormatFlags.Right);
        if (content.Pages.Count < 2) return;
        int wide = (screen.Width - pad * 2) / content.Pages.Count;
        for (int i = 0; i < content.Pages.Count; i++)
        {
            var room = new Rectangle(screen.Left + pad + i * wide, screen.Top + TopLine, wide, PageLine);
            TextRenderer.DrawText(canvas, content.Pages[i], small, room,
                i == content.Page ? Palette.Ink : Palette.InkFaint, Centered);
            if (i != content.Page) continue;
            using var mark = new SolidBrush(Palette.Light);
            canvas.FillRectangle(mark, room.Left + room.Width / 4f, room.Bottom - this.Px(3), room.Width / 2f, this.Px(2));
        }
    }

    /// <summary>Where the held piece would go.</summary>
    private void DrawPlace(Graphics canvas, RectangleF box)
    {
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Shard.Slanted(RectangleF.Inflate(box, -this.Px(3), -this.Px(3)), 0, 0, this.Px(6)).Path();
        using (var fill = new SolidBrush(Palette.Contrast ? Palette.Shell : Palette.Fade(Palette.Light, .1f)))
            canvas.FillPath(fill, path);
        using var edge = new Pen(Palette.Light, this.Px(2)) { DashPattern = [4, 3] };
        canvas.DrawPath(edge, path);
    }

    private Rectangle LockOf(RectangleF tile)
    {
        int size = (int)Math.Min(this.Px(28), Math.Min(tile.Height - this.Px(6), tile.Width / 3));
        return new((int)tile.Right - size - this.Px(7), (int)tile.Top + this.Px(4), size, size);
    }

    private void DrawPiece(Graphics canvas, PieceView piece, Held held)
    {
        var box = held.Now;
        var state = canvas.Save();
        // While it moves, the picture of the new size is stretched.
        float left = box.Left - Math.Abs(Lean(held.To.Left, held.To.Height)) / 2;
        canvas.TranslateTransform(left, box.Top);
        canvas.ScaleTransform(box.Width / Math.Max(1, held.To.Width), box.Height / Math.Max(1, held.To.Height));
        held.Glass.Draw(canvas);
        canvas.Restore(state);

        var ink = !content.Available || piece.Blocked ? Palette.InkFaint : Palette.Ink;
        var tint = ink == Palette.Ink && !Palette.Contrast ? Palette.Light : ink;
        float cx = box.Left + box.Width / 2 + held.Lean;
        bool large = box.Height >= this.Px(150) && box.Width >= this.Px(130);
        var font = names[large ? 2 : box.Height >= this.Px(64) && box.Width >= this.Px(84) ? 1 : 0];
        int line = font.Height, side = (int)box.Width - this.Px(14);
        if (box.Height < this.Px(40) && box.Width < this.Px(96))
        {
            // Too small for both: the name matters more than the icon.
            var room = Rectangle.FromLTRB((int)box.Left + this.Px(4), (int)box.Top, (int)box.Right - this.Px(4), (int)box.Bottom);
            if (piece.Blocked) room.Width -= this.Px(16);
            int wanted = TextRenderer.MeasureText(canvas, piece.Name, font, new Size(room.Width, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Height;
            int high = Math.Min(wanted, Math.Max(1, Math.Min(2, room.Height / line)) * line);
            room.Inflate(0, -(room.Height - high) / 2);
            TextRenderer.DrawText(canvas, piece.Name, font, room, ink,
                Flags | TextFormatFlags.HorizontalCenter | Wrap(high > line));
        }
        else if (box.Height < this.Px(40))
        {
            // Very low: the icon stands beside the name.
            int icon = (int)Math.Min(this.Px(16), box.Height - this.Px(6));
            Glyph.Draw(canvas, piece.Glyph, new(box.Left + this.Px(8), box.Top + (box.Height - icon) / 2, icon, icon), tint);
            TextRenderer.DrawText(canvas, piece.Name, font, Rectangle.FromLTRB((int)box.Left + icon + this.Px(13),
                (int)box.Top, (int)box.Right - this.Px(piece.Blocked ? 24 : 6), (int)box.Bottom), ink,
                Flags | TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter);
        }
        else
        {
            float size = Math.Clamp(Math.Min(box.Width, box.Height) * .3f, this.Px(16), this.Px(72));
            int lines = box.Height >= size + line * 2 + this.Px(12) && TextRenderer.MeasureText(canvas, piece.Name, font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width > side ? 2 : 1;
            int gap = large ? this.Px(12) : this.Px(3);
            float top = box.Top + (box.Height - size - gap - line * lines) / 2;
            Glyph.Draw(canvas, piece.Glyph, new(cx - size / 2, top, size, size), tint);
            TextRenderer.DrawText(canvas, piece.Name, font,
                new Rectangle((int)cx - side / 2, (int)(top + size + gap), side, line * lines + 1), ink,
                Flags | TextFormatFlags.HorizontalCenter | Wrap(lines > 1));
        }
        if (piece.Blocked)
        {
            var at = LockOf(box);
            using (var back = new SolidBrush(under == piece.Id ? Palette.ShellHigh : Palette.Canvas))
                canvas.FillEllipse(back, at);
            using (var ring = new Pen(Palette.Heat, under == piece.Id ? this.Px(2) : 1)) canvas.DrawEllipse(ring, at);
            Glyph.Draw(canvas, "lock", RectangleF.Inflate(at, -at.Width * .2f, -at.Height * .2f), Palette.Heat);
        }
        bool chosen = piece.Id == selected && Focused, over = piece.Id == hovered && dragged is null;
        if (!chosen && !over) return;
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Shard.Slanted(RectangleF.Inflate(box, -this.Px(2), -this.Px(2)),
            Lean(held.To.Left, box.Height) / 2, -Lean(held.To.Right, box.Height) / 2, this.Px(6)).Path();
        using var pen = new Pen(chosen ? Palette.Ink : Palette.Fade(Palette.Light, .8f), this.Px(chosen ? 2 : 1.5f));
        canvas.DrawPath(pen, path);
    }

    private void DrawNotice(Graphics canvas)
    {
        var room = Rectangle.Inflate(screen, -this.Px(12), 0);
        int middle = screen.Top + screen.Height / 2, icon = this.Px(32);
        const TextFormatFlags wrap = Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak;
        if (!content.Available)
        {
            // Over the last pieces, so the reason stays readable.
            using (var veil = new SolidBrush(Palette.Contrast ? Palette.Shell : Color.FromArgb(200, Palette.Canvas)))
                canvas.FillRectangle(veil, Rectangle.FromLTRB(screen.Left, screen.Top + TopLine, screen.Right, screen.Bottom));
            Glyph.Draw(canvas, "warn", new(screen.Left + (screen.Width - icon) / 2f, middle - this.Px(56), icon, icon), Palette.Heat);
            TextRenderer.DrawText(canvas, content.Reason, say,
                Rectangle.FromLTRB(room.Left, middle - this.Px(10), room.Right, screen.Bottom), Palette.Ink, wrap);
            return;
        }
        canvas.SmoothingMode = SmoothingMode.AntiAlias;
        using (var path = Shard.Slanted(RectangleF.Inflate(area, -this.Px(2), -this.Px(2)), 0, 0, this.Px(10)).Path())
        using (var edge = new Pen(Palette.Edge, this.Px(1.5f)) { DashPattern = [5, 4] })
            canvas.DrawPath(edge, path);
        Glyph.Draw(canvas, "touch", new(screen.Left + (screen.Width - icon) / 2f, middle - this.Px(68), icon, icon), Palette.Light);
        TextRenderer.DrawText(canvas, "Drag something here", say,
            new Rectangle(room.Left, middle - this.Px(30), room.Width, this.Px(24)), Palette.Ink, Centered);
        if (content.Starts.Count > 0)
            TextRenderer.DrawText(canvas, "or start with", small,
                new Rectangle(room.Left, middle - this.Px(2), room.Width, this.Px(20)), Palette.InkSoft, Centered);
    }

    // ---- Mouse and keyboard

    private string? At(Point point) =>
        content.Pieces.FirstOrDefault(piece => tiles.TryGetValue(piece.Id, out var tile) && tile.To.Contains(point))?.Id;

    private string? LockAt(Point point) => content.Pieces.FirstOrDefault(piece =>
        piece.Blocked && tiles.TryGetValue(piece.Id, out var tile) && LockOf(tile.To).Contains(point))?.Id;

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        if (!content.Available) return;
        var id = At(e.Location);
        Select(id);
        if (e.Button != MouseButtons.Left || id is null) return;
        if (LockAt(e.Location) is { } locked)
        {
            Allow?.Invoke(locked);
            return;
        }
        pressed = id;
        pressedAt = e.Location;
        Capture = true;
        Pressed?.Invoke(id, PointToScreen(e.Location));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (pressed is not null)
        {
            Moved?.Invoke(PointToScreen(e.Location));
            return;
        }
        var (over, locked) = content.Available ? (At(e.Location), LockAt(e.Location)) : (null, null);
        Cursor = over is null ? Cursors.Default : locked is null ? Cursors.SizeAll : Cursors.Hand;
        if (over == hovered && locked == under) return;
        (hovered, under) = (over, locked);
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        hovered = under = null;
        Invalidate();
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        var id = e.Button == MouseButtons.Left ? pressed : null;
        if (e.Button == MouseButtons.Left) pressed = null;
        base.OnMouseUp(e);
        if (e.Button == MouseButtons.Left && id is not null) Released?.Invoke(PointToScreen(e.Location));
        // A right click names the piece.
        else if (e.Button == MouseButtons.Right && pressed is null && content.Available && At(e.Location) is { } named)
            Rename?.Invoke(named);
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (pressed is not null && IsHandleCreated)
            BeginInvoke(() =>
            {
                if (pressed is null || Capture) return;
                pressed = null;
                Lost?.Invoke();
            });
    }

    /// <summary>Forgets a held piece after Escape.</summary>
    internal void LetGo()
    {
        pressed = null;
        Capture = false;
    }

    protected override bool IsInputKey(Keys keyData) =>
        (keyData & Keys.KeyCode) is Keys.Left or Keys.Right or Keys.Up or Keys.Down &&
        content.Pieces.Count > 0 || base.IsInputKey(keyData);

    protected override void OnGotFocus(EventArgs e)
    {
        base.OnGotFocus(e);
        if (selected is null && content.Pieces.Count > 0) Select(content.Pieces[0].Id);
        else if (Index(selected) >= 0) AccessibilityNotifyClients(AccessibleEvents.Focus, Index(selected));
        Invalidate();
    }

    protected override void OnLostFocus(EventArgs e)
    {
        base.OnLostFocus(e);
        Invalidate();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        int count = content.Pieces.Count;
        if (count == 0 || !content.Available) return;
        int at = Math.Max(0, Index(selected));
        string id = content.Pieces[at].Id;
        int step = e.KeyCode switch
        {
            Keys.Left => -1,
            Keys.Right => 1,
            Keys.Up => Beside(at, down: false) - at,
            Keys.Down => Beside(at, down: true) - at,
            _ => 0
        };
        if (step != 0 && e.Control) Step?.Invoke(id, step);
        else if (step != 0) Select(content.Pieces[Math.Clamp(at + step, 0, count - 1)].Id);
        else if (e.KeyCode is Keys.Delete or Keys.Back)
        {
            // The choice stays at the same place for the next key.
            if (count > 1) selected = content.Pieces[at == count - 1 ? at - 1 : at + 1].Id;
            Remove?.Invoke(id);
        }
        else if (e.KeyCode == Keys.F2 || e.KeyCode == Keys.Apps || e.KeyCode == Keys.F10 && e.Shift) Rename?.Invoke(id);
        else if (e.KeyCode is Keys.Enter or Keys.Space && content.Pieces[at].Blocked) Allow?.Invoke(id);
        else return;
        e.SuppressKeyPress = true;
    }

    private int Beside(int at, bool down) => ScreenTiles.Beside(ScreenTiles.Arrange(
        [.. content.Pieces.Select(piece => piece.Id)], Short, Short, content.Landscape, Tabs, 0), at, down);

    /// <summary>Lets a screen reader say what a change did.</summary>
    internal void Announce(string text) => AccessibilityObject.RaiseAutomationNotification(
        AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, text);

    // ---- For screen readers

    protected override AccessibleObject CreateAccessibilityInstance() => new Reader(this);

    private sealed class Reader(TabletView view) : ControlAccessibleObject(view)
    {
        public override AccessibleRole Role => AccessibleRole.List;

        public override string Description => view.content.Available
            ? view.content.Pieces.Count == 0 ? "No pieces yet." : $"{view.content.Pieces.Count} pieces."
            : view.content.Reason;

        // Without pieces, the buttons of the starts are the children.
        public override int GetChildCount() =>
            view.content.Pieces.Count > 0 ? view.content.Pieces.Count : base.GetChildCount();

        public override AccessibleObject? GetChild(int index) => view.content.Pieces.Count == 0 ? base.GetChild(index)
            : index >= 0 && index < view.content.Pieces.Count ? new Item(view, this, index) : null;

        public override AccessibleObject? GetFocused() =>
            view.Focused && view.Index(view.selected) is var at and >= 0 ? GetChild(at) : base.GetFocused();

        public override AccessibleObject? HitTest(int x, int y) =>
            view.Index(view.At(view.PointToClient(new(x, y)))) is var at and >= 0 ? GetChild(at) : base.HitTest(x, y);
    }

    private sealed class Item(TabletView view, AccessibleObject parent, int index) : AccessibleObject
    {
        private PieceView Piece => view.content.Pieces[Math.Min(index, view.content.Pieces.Count - 1)];

        public override string Name => $"{Piece.Name}, {index + 1} of {view.content.Pieces.Count}" +
            (Piece.Blocked ? ", blocked" : "");

        public override string Description => Piece.Blocked
            ? "Blocked. Press Enter to allow it. Delete removes it, Ctrl with an arrow moves it."
            : "Delete removes it, Ctrl with an arrow moves it, F2 names it.";

        public override AccessibleRole Role => AccessibleRole.ListItem;

        public override AccessibleObject Parent => parent;

        public override AccessibleStates State => AccessibleStates.Focusable | AccessibleStates.Selectable |
            (view.selected == Piece.Id
                ? AccessibleStates.Selected | (view.Focused ? AccessibleStates.Focused : 0) : 0);

        public override Rectangle Bounds => view.tiles.TryGetValue(Piece.Id, out var tile)
            ? view.RectangleToScreen(Rectangle.Round(tile.To)) : Rectangle.Empty;

        public override void Select(AccessibleSelection flags)
        {
            view.Focus();
            view.Select(Piece.Id);
        }
    }
}
