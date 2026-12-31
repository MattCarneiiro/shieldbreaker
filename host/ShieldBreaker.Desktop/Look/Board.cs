using System.Drawing.Drawing2D;

namespace ShieldBreaker.Desktop.Look;

/// <summary>
/// The broken plate of the main window: four pieces that can be clicked around a quiet one that only tells how the
/// tablet is connected. Each piece is a real button or check box, so the keyboard and screen readers know them.
/// </summary>
internal sealed class Board : Panel
{
    private const float Wide = 352, High = 364;
    private static readonly PointF Strike = new(176, 184);
    private static readonly PointF[] Middle = [new(112, 104), new(232, 96), new(278, 182), new(228, 268), new(124, 274), new(74, 190)];
    private static readonly PointF[][] Corners =
    [
        [new(26, 0), new(176, 0), new(168, 100), new(112, 104), new(74, 190), new(0, 182), new(0, 26)],
        [new(176, 0), new(326, 0), new(352, 26), new(352, 176), new(278, 182), new(232, 96), new(168, 100)],
        [new(0, 182), new(74, 190), new(124, 274), new(176, 271), new(180, 364), new(26, 364), new(0, 338)],
        [new(278, 182), new(352, 176), new(352, 338), new(326, 364), new(180, 364), new(176, 271), new(228, 268)]
    ];

    private readonly IPiece[] pieces;
    private readonly Glass middle;
    private readonly Font name = Typeface.Facet(12.5f), state = Typeface.Body(9);
    private string glyph = "link", title = "", text = "";
    private Color tint = Palette.InkSoft;

    internal Board(IPiece upperLeft, IPiece upperRight, IPiece lowerLeft, IPiece lowerRight)
    {
        pieces = [upperLeft, upperRight, lowerLeft, lowerRight];
        middle = new Glass(this, Material.Shell);
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint |
            ControlStyles.SupportsTransparentBackColor, true);
        BackColor = Color.Transparent;
        for (int i = 0; i < pieces.Length; i++)
        {
            var control = (Control)pieces[i];
            control.TabIndex = i;
            Controls.Add(control);
        }
        Disposed += (_, _) =>
        {
            middle.Dispose();
            name.Dispose();
            state.Dispose();
        };
    }

    /// <summary>The label next to the board says the same to a screen reader.</summary>
    internal void Tell(string glyph, string title, string text, Color tint)
    {
        if (this.glyph == glyph && this.title == title && this.text == text && this.tint == tint) return;
        (this.glyph, this.title, this.text, this.tint) = (glyph, title, text, tint);
        Invalidate(invalidateChildren: true);
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 60 || Height < 60) return;
        float sx = (Width - 1) / Wide, sy = (Height - 1) / High, dp = DeviceDpi / 96f;
        PointF At(PointF p) => new(p.X * sx, p.Y * sy);
        var strike = At(Strike);
        Shard Piece(PointF[] corners) => Shard.Melted([.. corners.Select(At)], strike, 172 * sx, 5 * dp, 40 * dp * Math.Min(1, sy));
        middle.Shape(Piece(Middle), strike);
        for (int i = 0; i < pieces.Length; i++)
        {
            var control = (Control)pieces[i];
            var shard = Piece(Corners[i]);
            var box = Rectangle.Ceiling(shard.Box);
            control.Bounds = Rectangle.FromLTRB((int)shard.Box.Left, (int)shard.Box.Top, box.Right + 1, box.Bottom + 1);
            var own = Piece(Corners[i]).Moved(-control.Left, -control.Top);
            pieces[i].Glass.Shape(own, new(strike.X - control.Left, strike.Y - control.Top));
            using var path = own.Path();
            var before = control.Region;
            control.Region = new Region(path);
            before?.Dispose();
        }
        Invalidate(invalidateChildren: true);
    }

    /// <summary>
    /// Every piece at its place. A piece also draws its neighbors, so that the edge of its window region, which has no
    /// smooth pixels, never shows.
    /// </summary>
    internal void DrawPieces(Graphics canvas)
    {
        DrawMiddle(canvas);
        foreach (var piece in pieces)
        {
            var control = (Control)piece;
            var before = canvas.Save();
            canvas.TranslateTransform(control.Left, control.Top);
            piece.Glass.Draw(canvas);
            canvas.Restore(before);
        }
    }

    protected override void OnPaint(PaintEventArgs e) => DrawPieces(e.Graphics);

    private void DrawMiddle(Graphics canvas)
    {
        middle.Draw(canvas);
        var strike = new PointF(Strike.X * Width / Wide, Strike.Y * Height / High);
        // In a low window the piece has no room for the icon. The words say the same.
        bool low = Height < this.Px(300);
        float size = this.Px(26);
        if (low) strike.Y -= this.Px(14);
        else Glyph.Draw(canvas, glyph, new(strike.X - size / 2, strike.Y - this.Px(44), size, size), tint);
        // Text does not follow the canvas of a piece without this.
        const TextFormatFlags flags = Touch.Line | TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPrefix |
            TextFormatFlags.PreserveGraphicsTranslateTransform | TextFormatFlags.PreserveGraphicsClipping;
        int half = this.Px(74);
        TextRenderer.DrawText(canvas, title, name, new Rectangle((int)strike.X - half, (int)strike.Y - this.Px(12), half * 2,
            this.Px(24)), Palette.Ink, flags);
        TextRenderer.DrawText(canvas, text, state, new Rectangle((int)strike.X - half, (int)strike.Y + this.Px(12), half * 2,
            this.Px(20)), Palette.InkSoft, flags);
        // The only light on this piece: a short seam in the color of the state.
        using var line = new Pen(tint, this.Px(3)) { StartCap = LineCap.Flat, EndCap = LineCap.Flat };
        canvas.DrawLine(line, strike.X - this.Px(16), strike.Y + this.Px(42), strike.X + this.Px(16), strike.Y + this.Px(40));
    }
}

/// <summary>One piece of the board.</summary>
internal interface IPiece
{
    Glass Glass { get; }
}

/// <summary>What the pieces that act and the pieces that switch have in common.</summary>
internal sealed class PieceFace(ButtonBase owner, string glyph, bool right, bool lower) : IDisposable
{
    private readonly Font name = Typeface.Facet(11.5f), state = Typeface.Body(9.25f);

    internal void Draw(Graphics canvas, Glass glass, string text, bool lit, bool cues)
    {
        if (owner.Parent is not Board board) return;
        var before = canvas.Save();
        canvas.TranslateTransform(-owner.Left, -owner.Top);
        board.DrawPieces(canvas);
        canvas.Restore(before);
        var ink = owner.Enabled ? Palette.Ink : Palette.InkFaint;
        int side = owner.Px(20), size = owner.Px(24), high = owner.Px(24 + 8 + 21 + 18);
        int top = lower ? owner.Height - high - owner.Px(18) : owner.Px(20);
        // The labels of both columns start at the same distance from the outer edge.
        int width = owner.Px(108), left = right ? owner.Width - side - width : side;
        var flags = Touch.Line | (cues ? 0 : TextFormatFlags.HidePrefix) | (right ? TextFormatFlags.Right : 0);
        Glyph.Draw(canvas, glyph, new(right ? owner.Width - side - size : left, top, size, size), ink);
        TextRenderer.DrawText(canvas, owner.Text, name, new Rectangle(left, top + owner.Px(32), width, owner.Px(21)), ink, flags);
        TextRenderer.DrawText(canvas, text, state, new Rectangle(left, top + owner.Px(53), width, owner.Px(18)),
            lit && !Palette.Contrast ? Palette.Light : owner.Enabled ? Palette.InkSoft : Palette.InkFaint, flags);
        if (owner.Focused && cues) glass.DrawFocus(canvas);
    }

    public void Dispose()
    {
        name.Dispose();
        state.Dispose();
    }
}

internal sealed class PieceButton : Button, IPiece
{
    private readonly PieceFace face;
    private readonly string state;

    internal PieceButton(string text, string state, string name, string glyph, bool right, Tone tone = Tone.Live)
    {
        this.state = state;
        Glass = new Glass(this, tone: tone, energy: .5f);
        FlatStyle = FlatStyle.Flat;
        face = new PieceFace(this, glyph, right, lower: true);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        BackColor = Color.Transparent;
        Text = text;
        AccessibleName = name;
        Touch.Bind(this, Glass);
        Disposed += (_, _) => face.Dispose();
    }

    public Glass Glass { get; }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Glass.Material = Enabled ? Material.Glass : Material.Shell;
        Parent?.Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e) => face.Draw(e.Graphics, Glass, state, lit: false, ShowFocusCues);
}

internal sealed class PieceCheck : CheckBox, IPiece
{
    private readonly PieceFace face;

    internal PieceCheck(string text, string name, string glyph, bool right)
    {
        Glass = new Glass(this, energy: .12f);
        face = new PieceFace(this, glyph, right, lower: false);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.SupportsTransparentBackColor, true);
        SetStyle(ControlStyles.Opaque, false);
        BackColor = Color.Transparent;
        Text = text;
        AccessibleName = name;
        Touch.Bind(this, Glass);
        Disposed += (_, _) => face.Dispose();
    }

    public Glass Glass { get; }

    protected override void OnCheckedChanged(EventArgs e)
    {
        // Light means on. Without it the piece stays dark, but it is still glass, because it can be clicked.
        Glass.Energy = Checked ? .62f : .12f;
        Parent?.Invalidate();
        base.OnCheckedChanged(e);
    }

    protected override void OnPaint(PaintEventArgs e) =>
        face.Draw(e.Graphics, Glass, Checked ? "On" : "Off", Checked, ShowFocusCues);
}
